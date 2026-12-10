using System.Numerics;

namespace LithophaneGUI.Core;

/// <summary>Orthonormal face frame (normal, u=photo-right, v=photo-up) with U×V=N,
/// so a photo placed with u→right / v→up reads correctly when viewed from outside.</summary>
public readonly record struct FaceAxes(Vector3 Normal, Vector3 U, Vector3 V)
{
    public static FaceAxes For(FaceDirection d) => d switch
    {
        FaceDirection.PosZ => new(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY),
        FaceDirection.NegZ => new(new Vector3(0, 0, -1), new Vector3(-1, 0, 0), Vector3.UnitY),
        FaceDirection.PosX => new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
        FaceDirection.NegX => new(new Vector3(-1, 0, 0), new Vector3(0, -1, 0), Vector3.UnitZ),
        FaceDirection.PosY => new(Vector3.UnitY, new Vector3(-1, 0, 0), Vector3.UnitZ),
        _ => new(new Vector3(0, -1, 0), Vector3.UnitX, Vector3.UnitZ),
    };

    public Vector3 Point(double u, double v, double t) => U * (float)u + V * (float)v + Normal * (float)t;
    public double CoordU(Vector3 p) => Vector3.Dot(p, U);
    public double CoordV(Vector3 p) => Vector3.Dot(p, V);
    public double CoordN(Vector3 p) => Vector3.Dot(p, Normal);
}

/// <summary>Maps face-plane millimetres (relative to the photo rectangle centre) to image UV (Prompt 2).</summary>
public sealed class PhotoMapping
{
    private readonly double _rectW, _rectH, _imgW, _imgH;
    private readonly LithophaneSettings _s;
    private readonly bool _effectiveMirror;

    public PhotoMapping(GrayImage img, double rectW, double rectH, LithophaneSettings s, bool effectiveMirror)
    {
        _imgW = Math.Max(1, img.Width); _imgH = Math.Max(1, img.Height);
        _rectW = Math.Max(1e-9, rectW); _rectH = Math.Max(1e-9, rectH);
        _s = s; _effectiveMirror = effectiveMirror;
    }

    /// <param name="relU">mm along photo-right from rectangle centre (before rotation/offset).</param>
    /// <param name="relV">mm along photo-up from rectangle centre.</param>
    /// <returns>(pu, pvTop) in image space; pu 0=left, pvTop 0=top. May fall outside [0,1] when outside the photo.</returns>
    public (double Pu, double PvTop) Map(double relU, double relV)
    {
        double rad = -_s.CustomStlRotation * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double x = (relU * cos - relV * sin - _s.CustomStlOffsetX) * 100.0 / Math.Max(1e-9, _s.CustomStlScalePercent);
        double y = (relU * sin + relV * cos - _s.CustomStlOffsetY) * 100.0 / Math.Max(1e-9, _s.CustomStlScalePercent);

        double photoWmm, photoHmm, centreU = 0.5, centreVTop = 0.5;
        switch (_s.CustomStlPhotoPlacement)
        {
            case PhotoPlacement.Stretch:
                photoWmm = _rectW; photoHmm = _rectH; break;
            case PhotoPlacement.Fill:
            {
                double scale = Math.Max(_rectW / _imgW, _rectH / _imgH);
                photoWmm = _imgW * scale; photoHmm = _imgH * scale;
                double fracU = Math.Clamp(_rectW / photoWmm, 0, 1);
                double fracV = Math.Clamp(_rectH / photoHmm, 0, 1);
                centreU = Math.Clamp(Math.Clamp(_s.FocalX, 0, 1), fracU / 2, 1 - fracU / 2);
                centreVTop = Math.Clamp(Math.Clamp(_s.FocalY, 0, 1), fracV / 2, 1 - fracV / 2);
                break;
            }
            default: // Fit
            {
                double scale = Math.Min(_rectW / _imgW, _rectH / _imgH);
                photoWmm = _imgW * scale; photoHmm = _imgH * scale;
                break;
            }
        }
        double pu = centreU + x / photoWmm;
        double pvTop = centreVTop - y / photoHmm;
        if (_effectiveMirror) pu = 1 - pu;
        if (_s.MirrorX) pu = 1 - pu;
        if (_s.FlipY) pvTop = 1 - pvTop;
        return (pu, pvTop);
    }

    public bool Inside(double pu, double pvTop) => pu >= 0 && pu <= 1 && pvTop >= 0 && pvTop <= 1;
}

/// <summary>Generators for FaceRelief (Prompt 2) and WrapDisplacement (Prompt 3).</summary>
public static class CustomStlModes
{
    /// <summary>
    /// Honours "Scale to fit MaxSize" for face-relief and wrap modes (silhouette handles
    /// it in its own sizing). Previously the checkbox only worked for silhouette, so
    /// objects exported at source size instead of the requested MaxSize. The imported
    /// mesh already carries CustomStlScale; this applies the additional fit factor.
    /// </summary>
    private static Mesh ApplyScaleToFit(Mesh mesh, LithophaneSettings s, ref ImportReport report)
    {
        if (!s.CustomStlScaleToFit || s.MaxSize <= 0 || mesh.Vertices.Count == 0) return mesh;
        var (min, max) = mesh.Bounds();
        var size = max - min;
        double longest = Math.Max(size.X, Math.Max(size.Y, size.Z));
        if (longest < 1e-9) return mesh;
        double f = s.MaxSize / longest;
        if (Math.Abs(f - 1) < 1e-9) return mesh;
        for (int i = 0; i < mesh.Vertices.Count; i++)
            mesh.Vertices[i] *= (float)f;
        for (int i = 0; i < mesh.Thickness.Count; i++)
            mesh.Thickness[i] *= (float)f;
        report = report with
        {
            Bounds = (min.X * f, max.X * f, min.Y * f, max.Y * f, min.Z * f, max.Z * f),
            SizeMm = (size.X * f, size.Y * f, size.Z * f),
            EffectiveScale = report.EffectiveScale * f,
        };
        return mesh;
    }

    // ------------------------------------------------------------------ Prompt 2

    public static (Mesh Mesh, ImportReport Report) GenerateFaceRelief(
        GrayImage img, LithophaneSettings s, int maxNodes = int.MaxValue, CancellationToken ct = default)
    {
        var (body, report) = MeshImporter.ImportForSettings(s, ct);
        body = ApplyScaleToFit(body, s, ref report);
        if (!report.Success) throw new InvalidOperationException($"Could not import custom STL '{s.CustomStlPath}': {report.Error}");
        var axes = FaceAxes.For(s.CustomStlFaceDirection);
        var (bMin, bMax) = body.Bounds();

        double uMin = body.Vertices.Min(v => axes.CoordU(v)) + Math.Max(0, s.CustomStlInset);
        double uMax = body.Vertices.Max(v => axes.CoordU(v)) - Math.Max(0, s.CustomStlInset);
        double vMin = body.Vertices.Min(v => axes.CoordV(v)) + Math.Max(0, s.CustomStlInset);
        double vMax = body.Vertices.Max(v => axes.CoordV(v)) - Math.Max(0, s.CustomStlInset);
        if (uMax - uMin < 0.1 || vMax - vMin < 0.1)
            throw new InvalidOperationException("Face rectangle is degenerate after inset (inset larger than the face?).");

        double res = Math.Max(0.05, s.Resolution) / MeshSimplifier.AdaptiveStep(img, s.AdaptiveResolution);
        int nu = Math.Max(2, (int)Math.Round((uMax - uMin) * res) + 1);
        int nv = Math.Max(2, (int)Math.Round((vMax - vMin) * res) + 1);
        if ((long)nu * nv > maxNodes && maxNodes > 0)
        {
            double f = Math.Sqrt((double)maxNodes / ((double)nu * nv));
            nu = Math.Max(2, (int)(nu * f)); nv = Math.Max(2, (int)(nv * f));
        }

        var query = new SurfaceHeightQuery(body, axes, uMin, uMax, vMin, vMax, nu, nv);
        var mapping = new PhotoMapping(img, uMax - uMin, vMax - vMin, s, effectiveMirror: false);
        double gamma = Math.Clamp(s.Gamma, 0.1, 10);
        double centreU = (uMin + uMax) / 2, centreV = (vMin + vMax) / 2;
        double depth = Math.Max(0, s.CustomStlRaiseDepth);
        double embed = Math.Max(0, s.CustomStlEmbedDepth);

        var relief = new float[nu * nv];
        var basePos = new Vector3[nu * nv];
        var valid = new bool[nu * nv];
        ct.ThrowIfCancellationRequested();
        for (int j = 0; j < nv; j++)
        {
            double v = vMin + (vMax - vMin) * j / (nv - 1);
            for (int i = 0; i < nu; i++)
            {
                double u = uMin + (uMax - uMin) * i / (nu - 1);
                // Exact ray hit only: grid points over gaps between parts, outside the
                // silhouette, or over cutout holes stay invalid and get no shell.
                bool hit = query.TryHeightAt(u, v, out double tSurf);
                var (pu, pvTop) = mapping.Map(u - centreU, v - centreV);
                double lum01 = 0;
                if (mapping.Inside(pu, pvTop))
                {
                    double px = pu * img.Width, py = pvTop * img.Height;
                    if (s.AlphaMode != AlphaMode.BlendWhite && img.SampleAlpha(px, py) < 0.999)
                        lum01 = s.AlphaMode == AlphaMode.TransparentFull ? 1 : 0;
                    else
                    {
                        lum01 = img.Sample(px, py);
                        if (gamma != 1) lum01 = Math.Pow(Math.Clamp(lum01, 0, 1), gamma);
                        if (s.Negative) lum01 = 1 - lum01;
                    }
                }
                double relief01 = s.CustomStlReliefInversion == ReliefInversion.Inverted ? 1 - lum01 : lum01;
                // Feather the relief at the photo edge so it tapers into the body
                // instead of ending in a vertical cliff (a thick rectangular frame).
                if (mapping.Inside(pu, pvTop))
                {
                    double edgeDist = Math.Min(Math.Min(pu, 1 - pu), Math.Min(pvTop, 1 - pvTop));
                    double ft = Math.Clamp(edgeDist / 0.10, 0, 1);
                    relief01 *= ft * ft * (3 - 2 * ft);
                }
                int k = j * nu + i;
                valid[k] = hit;
                relief[k] = (float)(depth * relief01);
                basePos[k] = hit ? axes.Point(u, v, tSurf - embed) : axes.Point(u, v, -embed);
            }
        }
        ct.ThrowIfCancellationRequested();

        // Feather relief near the valid-region boundary (silhouette edge / holes /
        // gaps between parts) over ~2 mm so the shell tapers into the body instead
        // of ending in a thick perimeter wall.
        {
            double avgCellMm = ((uMax - uMin) / Math.Max(1, nu - 1) + (vMax - vMin) / Math.Max(1, nv - 1)) / 2;
            var layer = new int[nu * nv];
            Array.Fill(layer, int.MaxValue);
            var queue = new Queue<int>();
            for (int k = 0; k < valid.Length; k++)
            {
                int ci = k % nu, cj = k / nu;
                if (!valid[k]) { layer[k] = 0; queue.Enqueue(k); }
                else if (ci == 0 || cj == 0 || ci == nu - 1 || cj == nv - 1)
                { layer[k] = 1; queue.Enqueue(k); } // grid edge counts as boundary
            }
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                int ci = cur % nu, cj = cur / nu;
                foreach (var (ni, nj) in new[] { (ci - 1, cj), (ci + 1, cj), (ci, cj - 1), (ci, cj + 1) })
                {
                    if (ni < 0 || nj < 0 || ni >= nu || nj >= nv) continue;
                    int nk = nj * nu + ni;
                    if (valid[nk] && layer[nk] > layer[cur] + 1) { layer[nk] = layer[cur] + 1; queue.Enqueue(nk); }
                }
            }
            for (int k = 0; k < valid.Length; k++)
            {
                if (!valid[k]) continue;
                double ft = Math.Clamp(layer[k] * avgCellMm / 3.0, 0, 1);
                relief[k] *= (float)(ft * ft * (3 - 2 * ft));
            }
        }

        var reliefMesh = BuildReliefShell(axes, nu, nv, valid, basePos, relief, embed, depth, s);
        if (reliefMesh.TriangleCount > 0 && reliefMesh.SignedVolume() < 0) reliefMesh.FlipWinding();

        var combined = body.Clone();
        combined.SetInitialPart(MeshPart.CustomBody);
        // Imported body vertices carry Thickness=0, which blows out the backlit preview.
        // Give the body a solid wall thickness for shading; the relief shell keeps its
        // per-point embed+raise thickness from AddSlab.
        double bodyT = Math.Max(0.4, s.Thickness);
        for (int i = 0; i < Math.Min(body.Vertices.Count, combined.Thickness.Count); i++)
            combined.Thickness[i] = (float)bodyT;
        combined.Append(reliefMesh, MeshPart.CustomRelief);
        return (combined, report);
    }

    /// <summary>
    /// Builds the closed relief shell over valid grid points only: top surface at
    /// base+embed+relief, bottom at base (embedded in the body), side walls along the
    /// valid-region boundary. Gaps between parts and body holes get no shell membrane.
    /// Preview thickness (metadata only) maps raised=thin/glowing like built-in shapes.
    /// </summary>
    private static Mesh BuildReliefShell(FaceAxes axes, int nu, int nv, bool[] valid,
        Vector3[] basePos, float[] relief, double embed, double depth, LithophaneSettings s)
    {
        var mesh = new Mesh();
        double tMaxP = Math.Max(0.1, s.Thickness);
        double tMinP = Math.Clamp(s.MinThickness, 0.05, tMaxP);
        var top = new int[nu * nv];
        var bot = new int[nu * nv];
        Array.Fill(top, -1); Array.Fill(bot, -1);
        for (int k = 0; k < valid.Length; k++)
        {
            if (!valid[k]) continue;
            double relief01 = depth > 1e-9 ? Math.Clamp(relief[k] / depth, 0, 1) : 0;
            float pt = (float)(tMinP + (1 - relief01) * (tMaxP - tMinP));
            top[k] = mesh.Vertices.Count;
            mesh.Vertices.Add(basePos[k] + axes.Normal * (float)(embed + relief[k]));
            mesh.Thickness.Add(pt); mesh.Illumination.Add(1);
            bot[k] = mesh.Vertices.Count;
            mesh.Vertices.Add(basePos[k]);
            mesh.Thickness.Add(pt); mesh.Illumination.Add(1);
        }
        bool CellValid(int i, int j) => i >= 0 && j >= 0 && i < nu - 1 && j < nv - 1
            && valid[j * nu + i] && valid[j * nu + i + 1]
            && valid[(j + 1) * nu + i] && valid[(j + 1) * nu + i + 1];
        void Quad(int a, int b, int c, int d)
        {
            // (a,b,c),(a,c,d) with a=origin corner going +U then +V.
            mesh.Indices.Add(a); mesh.Indices.Add(b); mesh.Indices.Add(c);
            mesh.Indices.Add(a); mesh.Indices.Add(c); mesh.Indices.Add(d);
        }
        void Wall(int at, int bt, int ab, int bb, bool flip)
        {
            if (!flip) { mesh.Indices.Add(bt); mesh.Indices.Add(at); mesh.Indices.Add(ab); mesh.Indices.Add(bt); mesh.Indices.Add(ab); mesh.Indices.Add(bb); }
            else { mesh.Indices.Add(at); mesh.Indices.Add(bt); mesh.Indices.Add(bb); mesh.Indices.Add(at); mesh.Indices.Add(bb); mesh.Indices.Add(ab); }
        }
        for (int j = 0; j < nv - 1; j++)
            for (int i = 0; i < nu - 1; i++)
            {
                if (!CellValid(i, j)) continue;
                int k00 = j * nu + i, k10 = k00 + 1, k01 = k00 + nu, k11 = k01 + 1;
                Quad(top[k00], top[k10], top[k11], top[k01]);
                Quad(bot[k00], bot[k01], bot[k11], bot[k10]);
            }
        // Boundary walls along horizontal edges (i,j)-(i+1,j).
        for (int j = 0; j < nv; j++)
            for (int i = 0; i < nu - 1; i++)
            {
                int ka = j * nu + i, kb = ka + 1;
                if (!valid[ka] || !valid[kb]) continue;
                bool above = CellValid(i, j), below = CellValid(i, j - 1);
                if (above == below) continue;
                Wall(top[ka], top[kb], bot[ka], bot[kb], flip: below);
            }
        // Boundary walls along vertical edges (i,j)-(i,j+1).
        for (int j = 0; j < nv - 1; j++)
            for (int i = 0; i < nu; i++)
            {
                int ka = j * nu + i, kb = ka + nu;
                if (!valid[ka] || !valid[kb]) continue;
                bool right = CellValid(i, j), left = CellValid(i - 1, j);
                if (left == right) continue;
                Wall(top[ka], top[kb], bot[ka], bot[kb], flip: right);
            }
        return mesh;
    }

    /// <summary>Heightfield query: outermost body surface along −normal, bucketed by face-plane cell.</summary>
    private sealed class SurfaceHeightQuery
    {
        private readonly Mesh _mesh;
        private readonly FaceAxes _axes;
        private readonly double _uMin, _vMin, _cellU, _cellV;
        private readonly int _cols, _rows;
        private readonly Dictionary<(int, int), List<int>> _buckets = new();
        private readonly double _farT;

        public SurfaceHeightQuery(Mesh mesh, FaceAxes axes, double uMin, double uMax, double vMin, double vMax, int nu, int nv)
        {
            _mesh = mesh; _axes = axes; _uMin = uMin; _vMin = vMin;
            _cols = Math.Max(1, nu); _rows = Math.Max(1, nv);
            _cellU = Math.Max(1e-9, (uMax - uMin) / _cols);
            _cellV = Math.Max(1e-9, (vMax - vMin) / _rows);
            var (mn, mx) = mesh.Bounds();
            _farT = Math.Max(axes.CoordN(mn), axes.CoordN(mx)) + 5;
            for (int t = 0; t < mesh.TriangleCount; t++)
            {
                var a = mesh.Vertices[mesh.Indices[3 * t]];
                var b = mesh.Vertices[mesh.Indices[3 * t + 1]];
                var c = mesh.Vertices[mesh.Indices[3 * t + 2]];
                double u0 = Math.Min(axes.CoordU(a), Math.Min(axes.CoordU(b), axes.CoordU(c)));
                double u1 = Math.Max(axes.CoordU(a), Math.Max(axes.CoordU(b), axes.CoordU(c)));
                double v0 = Math.Min(axes.CoordV(a), Math.Min(axes.CoordV(b), axes.CoordV(c)));
                double v1 = Math.Max(axes.CoordV(a), Math.Max(axes.CoordV(b), axes.CoordV(c)));
                int i0 = ClampI((u0 - uMin) / _cellU, _cols), i1 = ClampI((u1 - uMin) / _cellU, _cols);
                int j0 = ClampI((v0 - vMin) / _cellV, _rows), j1 = ClampI((v1 - vMin) / _cellV, _rows);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        if (!_buckets.TryGetValue((i, j), out var l)) _buckets[(i, j)] = l = new List<int>();
                        l.Add(t);
                    }
            }
        }

        private int ClampI(double f, int n) => Math.Clamp((int)Math.Floor(f), 0, n - 1);

        /// <summary>Exact ray hit only (false over gaps/holes/outside the silhouette).</summary>
        public bool TryHeightAt(double u, double v, out double height)
        {
            int ci = ClampI((u - _uMin) / _cellU, _cols);
            int cj = ClampI((v - _vMin) / _cellV, _rows);
            double best = double.NegativeInfinity;
            var origin = _axes.Point(u, v, _farT);
            var dir = -_axes.Normal;
            if (_buckets.TryGetValue((ci, cj), out var tris))
                foreach (int t in tris)
                {
                    var a = _mesh.Vertices[_mesh.Indices[3 * t]];
                    var b = _mesh.Vertices[_mesh.Indices[3 * t + 1]];
                    var c = _mesh.Vertices[_mesh.Indices[3 * t + 2]];
                    if (RayTri(origin, dir, a, b, c, out double dist))
                    {
                        double tn = _farT - dist;
                        if (tn > best) best = tn;
                    }
                }
            height = best;
            return double.IsFinite(best);
        }

        public double HeightAt(double u, double v)
        {
            if (TryHeightAt(u, v, out double best)) return best;
            // Fallback: nearest vertex in the face plane.
            double bd = double.MaxValue; double bt = 0;
            foreach (var vert in _mesh.Vertices)
            {
                double du = axesU(vert) - u, dv = axesV(vert) - v;
                double d = du * du + dv * dv;
                if (d < bd) { bd = d; bt = _axes.CoordN(vert); }
            }
            return bt;
            double axesU(Vector3 p) => _axes.CoordU(p);
            double axesV(Vector3 p) => _axes.CoordV(p);
        }

        private static bool RayTri(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out double dist)
        {
            dist = 0;
            var e1 = b - a; var e2 = c - a;
            var p = Vector3.Cross(dir, e2);
            double det = Vector3.Dot(e1, p);
            if (Math.Abs(det) < 1e-12) return false;
            double inv = 1.0 / det;
            var tv = origin - a;
            double u = Vector3.Dot(tv, p) * (float)inv;
            if (u < -1e-6 || u > 1 + 1e-6) return false;
            var q = Vector3.Cross(tv, e1);
            double v = Vector3.Dot(dir, q) * (float)inv;
            if (v < -1e-6 || u + v > 1 + 1e-6) return false;
            dist = Vector3.Dot(e2, q) * inv;
            return dist >= 0;
        }
    }

    // ------------------------------------------------------------------ Prompt 3

    public static (Mesh Mesh, ImportReport Report, List<Note> Notes) GenerateWrap(
        GrayImage img, LithophaneSettings s, CancellationToken ct = default, int triangleBudget = 300_000)
    {
        var (mesh, report) = MeshImporter.ImportForSettings(s, ct);
        mesh = ApplyScaleToFit(mesh, s, ref report);
        if (!report.Success) throw new InvalidOperationException($"Could not import custom STL '{s.CustomStlPath}': {report.Error}");
        var notes = new List<Note>();

        double avgEdge = AverageEdgeLength(mesh);
        if (avgEdge > 2)
            notes.Add(new Note(NoteKeys.WrapCoarseMesh, avgEdge));

        if (s.WrapUv == WrapUvMapping.ExistingOrPlanar)
            notes.Add(new Note(NoteKeys.WrapNoUv, 0));
        var uvOf = MakeUvFunction(mesh, img, s, notes);
        mesh = SubdivideAdaptive(mesh, img, s, uvOf, ct, triangleBudget);

        // Solidify if open (fill holes; if still open, add an inner shell).
        if (!MeshAnalysis.Analyse(mesh).Watertight)
        {
            MeshAnalysis.FillHoles(mesh);
            if (!MeshAnalysis.Analyse(mesh).Watertight && s.WrapWallThickness > 0)
                Solidify(mesh, s.WrapWallThickness);
        }

        var normals = MeshAnalysis.VertexNormals(mesh);
        var sharp = SharpVertices(mesh, s.WrapCreaseAngle);
        double gamma = Math.Clamp(s.Gamma, 0.1, 10);
        double sign = s.WrapInvert ? -1 : 1;
        // Planar wrap is a one-sided projection: only vertices whose normal points along
        // the chosen face direction should move. Without this mask the photo is displaced
        // on every face it projects onto (top rim, back, side walls) — the "wrong side"
        // problem — so fade displacement in by normal alignment.
        bool planarSideMask = s.WrapUv is WrapUvMapping.Planar or WrapUvMapping.ExistingOrPlanar;
        var planarAxes = FaceAxes.For(s.CustomStlFaceDirection);
        double SideMask(Vector3 normal)
        {
            if (!planarSideMask) return 1;
            double a = Vector3.Dot(normal, planarAxes.Normal);
            double t = Math.Clamp((a - 0.35) / 0.4, 0, 1);
            return t * t * (3 - 2 * t);
        }
        double tMax = Math.Max(0.1, s.Thickness);
        double tMin = Math.Clamp(s.MinThickness, 0.05, tMax);
        while (mesh.Thickness.Count < mesh.Vertices.Count) mesh.Thickness.Add(0);
        while (mesh.Illumination.Count < mesh.Vertices.Count) mesh.Illumination.Add(1);

        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            var (pu, pvTop, insidePhoto) = uvOf(mesh.Vertices[i]);
            double px = pu * img.Width, py = pvTop * img.Height;
            double lum;
            if (planarSideMask && !insidePhoto)
                lum = 0.5; // outside the placed photo: no displacement (neutral)
            else if (s.AlphaMode != AlphaMode.BlendWhite && img.SampleAlpha(px, py) < 0.999)
                lum = s.AlphaMode == AlphaMode.TransparentFull ? 1 : 0;
            else
            {
                lum = s.WrapMirrorWrap && s.WrapUv is WrapUvMapping.Cylindrical or WrapUvMapping.Spherical
                    ? img.SampleMirror(px, py) : img.Sample(px, py);
                if (gamma != 1) lum = Math.Pow(Math.Clamp(lum, 0, 1), gamma);
                if (s.Negative) lum = 1 - lum;
            }
            double mask = SideMask(normals[i]);
            double disp = sign * s.WrapDepth * (lum - 0.5) * mask;
            // Planar mode displaces along the face axis, not the (averaged) vertex
            // normal: at panel edges the averaged normal points diagonally outward
            // and pushed vertices past the silhouette as spikes. Along the axis the
            // silhouette stays flush and only the chosen face moves.
            var dispDir = planarSideMask ? planarAxes.Normal : normals[i];
            // Feather at the photo edge (same as face relief) so displacement tapers
            // flush into the undisplaced surface instead of ending in a step.
            if (planarSideMask && insidePhoto)
            {
                double edgeDist = Math.Min(Math.Min(pu, 1 - pu), Math.Min(pvTop, 1 - pvTop));
                double ft = Math.Clamp(edgeDist / 0.10, 0, 1);
                disp *= ft * ft * (3 - 2 * ft);
            }
            mesh.Vertices[i] += dispDir * (float)disp;
            // Per-vertex thickness for the backlit preview: dark = thick, bright = thin
            // (same convention as HeightMap), inverted when the displacement is inverted.
            // Leaving this at 0 made the backlit view blow out to pure white.
            // Derive it from the actual (possibly masked) displacement so undisplaced
            // sides don't show a ghost image in backlit view.
            double effLum = s.WrapDepth > 1e-9
                ? Math.Clamp(0.5 + disp / (sign * s.WrapDepth), 0, 1)
                : lum;
            double tonal = s.WrapInvert ? effLum : 1 - effLum;
            mesh.Thickness[i] = (float)(tMin + Math.Clamp(tonal, 0, 1) * (tMax - tMin));
        }

        // Laplacian smoothing, skipping sharp (crease) vertices. Planar mode always
        // gets at least two gentle passes (including rim vertices): bisection on a
        // coarse source leaves long triangles crossing the feather band whose uneven
        // per-vertex displacement reads as spikes/not-even surface; smoothing settles
        // them without measurable loss at photo-feature scale.
        int smoothingPasses = Math.Max(Math.Max(0, s.WrapSmoothingPasses), planarSideMask ? 2 : 0);
        for (int pass = 0; pass < smoothingPasses; pass++)
        {
            var adj = Adjacency(mesh);
            var orig = mesh.Vertices.ToArray();
            float factor = planarSideMask ? 0.35f : 0.5f;
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                if (!planarSideMask && sharp.Contains(i)) continue;
                if (adj[i].Count == 0) continue;
                var avg = Vector3.Zero;
                foreach (int nb in adj[i]) avg += orig[nb];
                avg /= adj[i].Count;
                mesh.Vertices[i] = orig[i] + (avg - orig[i]) * factor;
            }
        }

        var result = mesh.Clone();
        result.SetInitialPart(MeshPart.CustomBody);
        if (result.SignedVolume() < 0) result.FlipWinding();
        while (result.Thickness.Count < result.Vertices.Count) result.Thickness.Add(0);
        while (result.Illumination.Count < result.Vertices.Count) result.Illumination.Add(1);
        return (result, report, notes);
    }

    private static double AverageEdgeLength(Mesh mesh)
    {
        if (mesh.TriangleCount == 0) return 0;
        double sum = 0;
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            var a = mesh.Vertices[mesh.Indices[3 * t]];
            var b = mesh.Vertices[mesh.Indices[3 * t + 1]];
            var c = mesh.Vertices[mesh.Indices[3 * t + 2]];
            sum += Vector3.Distance(a, b) + Vector3.Distance(b, c) + Vector3.Distance(c, a);
        }
        return sum / (3.0 * mesh.TriangleCount);
    }

    /// <summary>UV per point: returns (u, vTop, insidePhoto). Inside is false only for
    /// planar mapping outside the placed photo rectangle (e.g. Fit margins).</summary>
    private static Func<Vector3, (double, double, bool)> MakeUvFunction(Mesh mesh, GrayImage img, LithophaneSettings s, List<Note> notes)
    {
        var (mn, mx) = mesh.Bounds();
        var centre = (mn + mx) / 2;
        double rangeZ = Math.Max(1e-9, mx.Z - mn.Z);
        var axes = FaceAxes.For(s.CustomStlFaceDirection);
        double uMinP = mesh.Vertices.Min(v => axes.CoordU(v)), uMaxP = mesh.Vertices.Max(v => axes.CoordU(v));
        double vMinP = mesh.Vertices.Min(v => axes.CoordV(v)), vMaxP = mesh.Vertices.Max(v => axes.CoordV(v));

        // Planar mapping goes through the same photo placement as face relief
        // (Fit preserves aspect, Fill crops focal-aware, Stretch fills; scale %,
        // offsets, rotation and mirror apply). Previously it stretched the photo
        // over the whole bounding box, vertically squashing/squaring it — the
        // main reason planar wrap looked distorted.
        double inset = Math.Max(0, s.CustomStlInset);
        double rectU0 = uMinP + inset, rectU1 = uMaxP - inset;
        double rectV0 = vMinP + inset, rectV1 = vMaxP - inset;
        if (rectU1 - rectU0 < 0.1) { rectU0 = uMinP; rectU1 = uMaxP; }
        if (rectV1 - rectV0 < 0.1) { rectV0 = vMinP; rectV1 = vMaxP; }
        double centreU = (rectU0 + rectU1) / 2, centreV = (rectV0 + rectV1) / 2;
        var photoMapping = new PhotoMapping(img, rectU1 - rectU0, rectV1 - rectV0, s, effectiveMirror: false);

        return s.WrapUv switch
        {
            WrapUvMapping.Spherical => p =>
            {
                var d = p - centre;
                double r = Math.Max(1e-9, d.Length());
                double u = Math.Atan2(d.Y, d.X) / (2 * Math.PI) + 0.5;
                double vTop = Math.Acos(Math.Clamp(d.Z / r, -1, 1)) / Math.PI;
                return (u, vTop, true);
            },
            WrapUvMapping.Planar or WrapUvMapping.ExistingOrPlanar => p =>
            {
                var (pu, pvTop) = photoMapping.Map(axes.CoordU(p) - centreU, axes.CoordV(p) - centreV);
                return (pu, pvTop, photoMapping.Inside(pu, pvTop));
            },
            _ => p => // Cylindrical about Z through the bbox centre
            {
                double u = Math.Atan2(p.Y - centre.Y, p.X - centre.X) / (2 * Math.PI) + 0.5;
                double vTop = 1 - (p.Z - mn.Z) / rangeZ;
                return (u, vTop, true);
            },
        };
    }

    private static Mesh SubdivideAdaptive(Mesh mesh, GrayImage img, LithophaneSettings s,
        Func<Vector3, (double, double, bool)> uvOf, CancellationToken ct, int triangleBudget = 300_000)
    {
        // Conforming longest-edge bisection subdivision.
        //
        // The first version split individual triangles into 4 without touching their
        // neighbours, creating T-junction cracks (boundary/non-manifold edges, torn
        // rendering). Splitting all edges also preserves the source mesh's aspect
        // ratio forever — a 10:1 sliver stays 10:1 — wasting triangles on the short
        // direction and leaving the long direction under-sampled (vertical streaks).
        // Here:
        //  * Marked triangles are bisected along their LONGEST edge only (shared
        //    welded midpoints), which improves aspect ratio over passes and spends
        //    triangles where they are needed.
        //  * A closure pass fan-splits any neighbour that inherited a hanging midpoint,
        //    so the mesh stays watertight/conforming by construction.
        //  * A triangle is marked when its longest edge exceeds the physical target
        //    (1/Resolution mm, like the built-in grid spacing), when it covers many
        //    photo pixels (>12 px in UV), or when linearly interpolating the photo
        //    across it is inaccurate (centroid luminance vs. vertex average >0.015).
        //    Coarse meshes (e.g. a 276-triangle bracket) keep refining well past
        //    WrapSubdivisions (the minimum pass count) until resolved or budget-hit.
        int minPasses = Math.Clamp(s.WrapSubdivisions, 0, 4);
        if (minPasses == 0) return mesh;
        int maxPasses = Math.Max(minPasses, 24);

        var verts = new List<Vector3>(mesh.Vertices);
        var thick = new List<float>(mesh.Thickness);
        while (thick.Count < verts.Count) thick.Add(0);
        var illum = new List<float>(mesh.Illumination);
        while (illum.Count < verts.Count) illum.Add(1);
        var tris = new List<(int A, int B, int C)>(mesh.TriangleCount);
        for (int t = 0; t < mesh.TriangleCount; t++)
            tris.Add((mesh.Indices[3 * t], mesh.Indices[3 * t + 1], mesh.Indices[3 * t + 2]));

        var midCache = new Dictionary<(int, int), int>();
        int Mid(int x, int y)
        {
            var key = x < y ? (x, y) : (y, x);
            if (midCache.TryGetValue(key, out int id)) return id;
            id = verts.Count;
            midCache[key] = id;
            verts.Add((verts[key.Item1] + verts[key.Item2]) * 0.5f);
            thick.Add(0); illum.Add(1);
            return id;
        }
        int? MidOrNull(int x, int y)
        {
            var key = x < y ? (x, y) : (y, x);
            return midCache.TryGetValue(key, out int id) ? id : null;
        }

        double LumAt(Vector3 p)
        {
            var (pu, pv, _) = uvOf(p);
            double px = pu * img.Width, py = pv * img.Height;
            return s.WrapMirrorWrap && s.WrapUv is WrapUvMapping.Cylindrical or WrapUvMapping.Spherical
                ? img.SampleMirror(px, py) : img.Sample(px, py);
        }

        // Physical target edge length tied to Resolution (points/mm), like the built-in
        // shapes' grid spacing — subdivided meshes otherwise stop at a photo-pixel
        // spacing that looks noticeably softer than a built-in grid at the same size.
        double targetEdgeMm = Math.Clamp(1.0 / Math.Max(0.05, s.Resolution), 0.1, 1.0);

        bool NeedsSplit((int A, int B, int C) tri)
        {
            var pa = verts[tri.A]; var pb = verts[tri.B]; var pc = verts[tri.C];
            double physEdge = Math.Max(
                Vector3.Distance(pa, pb),
                Math.Max(Vector3.Distance(pb, pc), Vector3.Distance(pc, pa)));
            if (physEdge > targetEdgeMm) return true;
            var (ua, va, _) = uvOf(pa); var (ub, vb, _) = uvOf(pb); var (uc, vc, _) = uvOf(pc);
            double EdgePx(double du, double dv)
            {
                if (s.WrapUv is WrapUvMapping.Cylindrical or WrapUvMapping.Spherical)
                    du = Math.Min(du, 1 - du); // seam wrap distance, not a huge edge
                return Math.Max(du * img.Width, dv * img.Height);
            }
            double maxEdge = Math.Max(
                EdgePx(Math.Abs(ua - ub), Math.Abs(va - vb)),
                Math.Max(EdgePx(Math.Abs(ub - uc), Math.Abs(vb - vc)),
                         EdgePx(Math.Abs(uc - ua), Math.Abs(vc - va))));
            if (maxEdge > 12) return true;
            var centroid = (pa + pb + pc) / 3f;
            double err = Math.Abs(LumAt(centroid) - (LumAt(pa) + LumAt(pb) + LumAt(pc)) / 3.0);
            return err > 0.015;
        }

        for (int pass = 0; pass < maxPasses; pass++)
        {
            ct.ThrowIfCancellationRequested();
            var marked = new bool[tris.Count];
            int markedCount = 0;
            for (int i = 0; i < tris.Count; i++)
                if (NeedsSplit(tris[i])) { marked[i] = true; markedCount++; }
            if (markedCount == 0) break;
            long projected = (long)tris.Count + 3L * markedCount;
            if (pass >= minPasses && projected > triangleBudget) break;
            if (tris.Count > 2_000_000) break;

            var split = new List<(int A, int B, int C)>(tris.Count + 2 * markedCount);
            for (int i = 0; i < tris.Count; i++)
            {
                var (a, b, c) = tris[i];
                if (!marked[i]) { split.Add((a, b, c)); continue; }
                // Bisect along the longest physical edge (orientation-preserving).
                float dab = Vector3.DistanceSquared(verts[a], verts[b]);
                float dbc = Vector3.DistanceSquared(verts[b], verts[c]);
                float dca = Vector3.DistanceSquared(verts[c], verts[a]);
                if (dab >= dbc && dab >= dca)
                {
                    int m = Mid(a, b);
                    split.Add((a, m, c)); split.Add((m, b, c));
                }
                else if (dbc >= dca)
                {
                    int m = Mid(b, c);
                    split.Add((b, m, a)); split.Add((m, c, a));
                }
                else
                {
                    int m = Mid(c, a);
                    split.Add((c, m, b)); split.Add((m, a, b));
                }
            }

            // Closure: fan-split every triangle that inherited a hanging midpoint.
            // The fan must start at a MIDPOINT, not at a corner: fanning from corner a
            // would emit triangle (a, b, c) whose full edge a-b recreates the T-junction
            // against the neighbour's (a, mab, b). Fanning from the first midpoint uses
            // only half-edges on the boundary plus interior diagonals, so one pass over
            // the split list restores conformity everywhere.
            var closed = new List<(int A, int B, int C)>(split.Count);
            foreach (var (a, b, c) in split)
            {
                var poly = new List<int>(6) { a };
                var isMid = new List<bool>(6) { false };
                if (MidOrNull(a, b) is { } mab) { poly.Add(mab); isMid.Add(true); }
                poly.Add(b); isMid.Add(false);
                if (MidOrNull(b, c) is { } mbc) { poly.Add(mbc); isMid.Add(true); }
                poly.Add(c); isMid.Add(false);
                if (MidOrNull(c, a) is { } mca) { poly.Add(mca); isMid.Add(true); }
                if (poly.Count == 3) { closed.Add((a, b, c)); continue; }
                int startIdx = isMid.IndexOf(true);
                for (int k = 1; k < poly.Count - 1; k++)
                    closed.Add((poly[startIdx], poly[(startIdx + k) % poly.Count], poly[(startIdx + k + 1) % poly.Count]));
            }
            tris = closed;
        }

        var result = new Mesh();
        result.Vertices.AddRange(verts);
        result.Thickness.AddRange(thick);
        result.Illumination.AddRange(illum);
        foreach (var (a, b, c) in tris)
        {
            result.Indices.Add(a); result.Indices.Add(b); result.Indices.Add(c);
        }
        return result;
    }

    private static HashSet<int> SharpVertices(Mesh mesh, double creaseDeg)
    {
        double cosThresh = Math.Cos(Math.Clamp(creaseDeg, 0, 180) * Math.PI / 180);
        var faceNormals = new Vector3[mesh.TriangleCount];
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            var a = mesh.Vertices[mesh.Indices[3 * t]];
            var b = mesh.Vertices[mesh.Indices[3 * t + 1]];
            var c = mesh.Vertices[mesh.Indices[3 * t + 2]];
            var n = Vector3.Cross(b - a, c - a);
            faceNormals[t] = n.LengthSquared() > 1e-18 ? Vector3.Normalize(n) : Vector3.UnitZ;
        }
        var atVertex = new Dictionary<int, List<int>>();
        for (int t = 0; t < mesh.TriangleCount; t++)
            foreach (int idx in new[] { mesh.Indices[3 * t], mesh.Indices[3 * t + 1], mesh.Indices[3 * t + 2] })
            {
                if (!atVertex.TryGetValue(idx, out var l)) atVertex[idx] = l = new List<int>();
                l.Add(t);
            }
        var sharp = new HashSet<int>();
        foreach (var (v, tris) in atVertex)
            for (int i = 0; i < tris.Count; i++)
                for (int j = i + 1; j < tris.Count; j++)
                    if (Vector3.Dot(faceNormals[tris[i]], faceNormals[tris[j]]) < cosThresh) { sharp.Add(v); break; }
        return sharp;
    }

    private static List<int>[] Adjacency(Mesh mesh)
    {
        var sets = new HashSet<int>[mesh.Vertices.Count];
        for (int i = 0; i < sets.Length; i++) sets[i] = new HashSet<int>();
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            sets[a].Add(b); sets[a].Add(c); sets[b].Add(a); sets[b].Add(c); sets[c].Add(a); sets[c].Add(b);
        }
        var result = new List<int>[sets.Length];
        for (int i = 0; i < sets.Length; i++) result[i] = sets[i].ToList();
        return result;
    }

    /// <summary>Adds an inward-offset inner shell stitched along boundary edges (open-mesh solidify).</summary>
    private static void Solidify(Mesh mesh, double wallMm)
    {
        var normals = MeshAnalysis.VertexNormals(mesh);
        // Capture counts BEFORE mutating the lists: bounding the loops by the live
        // Vertices.Count / TriangleCount would never terminate (both grow per iteration).
        int vertexCount = mesh.Vertices.Count;
        int triCount = mesh.TriangleCount;
        int offset = vertexCount;
        for (int i = 0; i < vertexCount; i++)
        {
            mesh.Vertices.Add(mesh.Vertices[i] - normals[i] * (float)wallMm);
            mesh.Thickness.Add(0); mesh.Illumination.Add(1);
        }
        // Inner shell, reversed winding.
        for (int t = 0; t < triCount; t++)
        {
            int a = mesh.Indices[3 * t] + offset, b = mesh.Indices[3 * t + 1] + offset, c = mesh.Indices[3 * t + 2] + offset;
            mesh.Indices.Add(a); mesh.Indices.Add(c); mesh.Indices.Add(b);
        }
        // Stitch boundary edges.
        var edgeCount = new Dictionary<(int, int), int>();
        void Count(int a, int b) { var k = a < b ? (a, b) : (b, a); edgeCount[k] = edgeCount.GetValueOrDefault(k) + 1; }
        int outerTris = triCount;
        for (int t = 0; t < outerTris; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            Count(a, b); Count(b, c); Count(c, a);
        }
        for (int t = 0; t < outerTris; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
            {
                var k = u < v ? (u, v) : (v, u);
                if (edgeCount[k] != 1) continue;
                int ui = u + offset, vi = v + offset;
                mesh.Indices.Add(u); mesh.Indices.Add(v); mesh.Indices.Add(vi);
                mesh.Indices.Add(u); mesh.Indices.Add(vi); mesh.Indices.Add(ui);
            }
        }
    }
}
