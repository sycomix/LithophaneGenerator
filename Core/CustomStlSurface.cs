using System.Numerics;

namespace LithophaneGUI.Core;

/// <summary>
/// Radius-vs-height profile extracted from a mesh revolved about an axis
/// through its bounding-box centre (Prompt 1, silhouette mode).
/// Heights are normalised to [0,1]; radii are in the source units × scale.
/// </summary>
public sealed class SilhouetteProfile
{
    public double[] ZNorm { get; }
    public double[] Radius { get; }
    public double HeightMm { get; }
    public double MaxRadius { get; }
    public double MeanRadius { get; }
    public CustomStlAxis Axis { get; }
    public (Vector3 Min, Vector3 Max) SourceBounds { get; }

    private SilhouetteProfile(double[] z, double[] r, double height, CustomStlAxis axis, (Vector3, Vector3) bounds)
    {
        ZNorm = z; Radius = r; HeightMm = height; Axis = axis; SourceBounds = bounds;
        MaxRadius = r.Length > 0 ? r.Max() : 0;
        MeanRadius = r.Length > 0 ? r.Average() : 0;
    }

    public double RadiusAt(double norm)
    {
        norm = Math.Clamp(norm, 0, 1);
        if (Radius.Length == 0) return 0;
        double f = norm * (Radius.Length - 1);
        int i = Math.Min((int)f, Radius.Length - 2);
        double t = f - i;
        return Radius[i] + (Radius[i + 1] - Radius[i]) * t;
    }

    public double MeanCircumferenceMm(double scale) => 2 * Math.PI * MeanRadius * scale;

    public static SilhouetteProfile Extract(Mesh mesh, CustomStlAxis axis, double scale, int slices = 256)
    {
        if (mesh.Vertices.Count == 0)
            throw new InvalidOperationException("Custom STL has no vertices (degenerate profile).");
        var (min, max) = mesh.Bounds();
        // Axis components
        double centre1, centre2;
        Func<Vector3, double> hgt, r1, r2;
        switch (axis)
        {
            case CustomStlAxis.X: centre1 = (min.Y + max.Y) / 2; centre2 = (min.Z + max.Z) / 2;
                hgt = v => v.X; r1 = v => v.Y - centre1; r2 = v => v.Z - centre2; break;
            case CustomStlAxis.Y: centre1 = (min.X + max.X) / 2; centre2 = (min.Z + max.Z) / 2;
                hgt = v => v.X * 0 + v.Y; r1 = v => v.X - centre1; r2 = v => v.Z - centre2; break;
            default: centre1 = (min.X + max.X) / 2; centre2 = (min.Y + max.Y) / 2;
                hgt = v => v.Z; r1 = v => v.X - centre1; r2 = v => v.Y - centre2; break;
        }
        double minH = hgt(min) < hgt(max) ? hgt(min) : double.MaxValue;
        // true min/max over vertices
        minH = mesh.Vertices.Min(hgt);
        double maxH = mesh.Vertices.Max(hgt);
        double height = (maxH - minH) * scale;
        if (height < 1e-6)
            throw new InvalidOperationException(
                $"Degenerate silhouette profile: the mesh is flat along the {axis} axis (height range {height:0.###} mm). Choose another axis or a different STL.");

        var radii = new double[slices + 1];
        double Rad(Vector3 v) => Math.Sqrt(r1(v) * r1(v) + r2(v) * r2(v)) * scale;
        void Visit(Vector3 v)
        {
            double norm = (hgt(v) - minH) / (maxH - minH)
                ;
            int idx = (int)Math.Round(Math.Clamp(norm, 0, 1) * slices);
            double r = Rad(v);
            if (r > radii[idx]) radii[idx] = r;
        }
        foreach (var v in mesh.Vertices) Visit(v);
        // Sample triangle edges so sparse meshes still fill slices.
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            var a = mesh.Vertices[mesh.Indices[3 * t]];
            var b = mesh.Vertices[mesh.Indices[3 * t + 1]];
            var c = mesh.Vertices[mesh.Indices[3 * t + 2]];
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                int steps = Math.Max(1, (int)Math.Ceiling(Vector3.Distance(p, q) / Math.Max(0.01, height / slices)));
                steps = Math.Min(steps, 64);
                for (int k = 1; k < steps; k++) Visit(p + (q - p) * ((float)k / steps));
            }
        }
        // Fill empty slices by interpolation, then a light smoothing pass.
        FillGaps(radii);
        Smooth(radii, 0.15);
        if (radii.Max() < 1e-6)
            throw new InvalidOperationException("Degenerate silhouette profile: maximum radius is zero (mesh lies on the revolution axis).");
        var z = new double[slices + 1];
        for (int i = 0; i <= slices; i++) z[i] = (double)i / slices;
        return new SilhouetteProfile(z, radii, height, axis, (min, max));
    }

    private static void FillGaps(double[] r)
    {
        int n = r.Length;
        // forward/backward fill from nearest known
        int firstKnown = Array.FindIndex(r, v => v > 0);
        if (firstKnown < 0) return;
        for (int i = 0; i < firstKnown; i++) r[i] = r[firstKnown];
        int last = firstKnown;
        for (int i = firstKnown + 1; i < n; i++)
        {
            if (r[i] > 0)
            {
                if (i > last + 1)
                    for (int k = last + 1; k < i; k++)
                        r[k] = r[last] + (r[i] - r[last]) * (k - last) / (double)(i - last);
                last = i;
            }
        }
        for (int i = last + 1; i < n; i++) r[i] = r[last];
    }

    private static void Smooth(double[] r, double w)
    {
        int n = r.Length;
        var copy = (double[])r.Clone();
        for (int i = 1; i < n - 1; i++)
            r[i] = copy[i] * (1 - w) + (copy[i - 1] + copy[i + 1]) * (w / 2);
    }
}

/// <summary>
/// Surface of revolution from a <see cref="SilhouetteProfile"/> (Prompt 1).
/// The output axis is Z (print-upright) regardless of the source axis.
/// Unrolled x maps to angle (middle of the image faces −Y, like Cylinder);
/// unrolled z maps linearly onto the profile height.
/// </summary>
public sealed class CustomStlSurface : Surface
{
    private readonly SilhouetteProfile _profile;
    private readonly double _totalW, _totalH;
    private readonly double _radiusScale; // profile radius -> output radius

    public SilhouetteProfile Profile => _profile;
    public double[] ProfileZ => _profile.ZNorm.Select(n => n * _totalH).ToArray();
    public double[] ProfileR => _profile.Radius.Select(r => r * _radiusScale).ToArray();
    public ImportReport? ImportReport { get; }

    public CustomStlSurface(LithophaneSettings s, double totalW, double totalH)
        : this(s, totalW, totalH, null) { }

    public CustomStlSurface(LithophaneSettings s, double totalW, double totalH, Mesh? importedMesh)
    {
        _totalW = totalW; _totalH = totalH;
        Mesh mesh;
        if (importedMesh != null) mesh = importedMesh;
        else
        {
            var (m, report) = MeshImporter.Import(s.CustomStlPath, s.CustomStlScale);
            ImportReport = report;
            if (!report.Success)
                throw new InvalidOperationException($"Could not import custom STL '{s.CustomStlPath}': {report.Error}");
            mesh = m;
        }
        _profile = SilhouetteProfile.Extract(mesh, s.CustomStlAxis, 1.0);
        // Radius scale: profile radii are already × CustomStlScale via the import.
        // totalH is the output height; radii scale so height/radius proportions are kept
        // unless the caller already scaled totalW/totalH consistently (HeightMap does).
        double srcH = Math.Max(1e-9, _profile.HeightMm);
        _radiusScale = totalH > 0 ? totalH / srcH : 1;
        if (totalW > 0)
        {
            // Keep proportions: if totalH was derived from the profile height, this is 1
            // relative to the already-scaled import; harmless either way.
        }
    }

    public override bool ClosedU => true;

    /// <summary>Overall output scale (height factor) used for this surface.</summary>
    public double OutputScale => _radiusScale;

    /// <summary>The output height in mm.</summary>
    public double OutputHeightMm => _totalH > 0 ? _totalH : _profile.HeightMm * _radiusScale;

    public override (Vector3 Pos, Vector3 Normal) Eval(double x, double z)
    {
        double totalH = OutputHeightMm;
        double norm = totalH > 0 ? Math.Clamp(z / totalH, 0, 1) : 0;
        double r = _profile.RadiusAt(norm) * _radiusScale;
        // dr/dz (per output mm)
        double eps = 0.001;
        double rAhead = _profile.RadiusAt(Math.Min(1, norm + eps)) * _radiusScale;
        double rBehind = _profile.RadiusAt(Math.Max(0, norm - eps)) * _radiusScale;
        double drdz = (rAhead - rBehind) / Math.Max(1e-9, (Math.Min(1, norm + eps) - Math.Max(0, norm - eps)) * totalH);
        double width = _totalW > 0 ? _totalW : 2 * Math.PI * Math.Max(1e-9, _profile.MeanRadius * _radiusScale);
        double angle = Math.PI / 2 + 2 * Math.PI * x / width;
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        var pos = new Vector3((float)(r * ca), (float)(r * sa), (float)Math.Clamp(z, 0, totalH));
        // Normal points INWARD (toward the axis): AddSlab grows the relief along the
        // normal, so the back surface stays exactly on the extracted profile and the
        // outer dimensions match the source STL. Dark/thick areas protrude inward,
        // toward the light — correct for a lampshade-style silhouette.
        var n = new Vector3((float)-ca, (float)-sa, (float)drdz);
        n = n.LengthSquared() > 1e-18 ? Vector3.Normalize(n) : Vector3.UnitX;
        return (pos, n);
    }
}
