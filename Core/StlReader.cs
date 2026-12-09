using System.Globalization;
using System.Numerics;
using System.Text;

namespace LithophaneGUI.Core;

/// <summary>
/// Robust binary/ASCII STL reader (Prompt 4). Never throws on malformed input:
/// failures are returned as <see cref="Result.Success"/> = false with a reason.
/// Vertices are welded, degenerate triangles dropped, normals recomputed and
/// orientation fixed consistently (signed-volume sign), and a manifold report
/// (watertight? volume, non-manifold edges) is produced.
/// </summary>
public static class StlReader
{
    public sealed class Result
    {
        public bool Success { get; init; }
        public string? ErrorMessage { get; init; }
        public bool IsBinary { get; init; }
        /// <summary>Raw soup triangles (before welding).</summary>
        public List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> Triangles { get; init; } = new();
        /// <summary>Welded, repaired mesh (empty on failure).</summary>
        public Mesh Mesh { get; init; } = new();
        public (double MinX, double MaxX, double MinY, double MaxY, double MinZ, double MaxZ) Bounds { get; init; }
        public int DegenerateTriangles { get; init; }
        public int WeldedDuplicates { get; init; }
        public int FlippedTrianglesFixed { get; init; }
        public bool Watertight { get; init; }
        public int NonManifoldEdges { get; init; }
        public double Volume { get; init; }
        public List<string> Warnings { get; init; } = new();
    }

    public static bool LooksBinary(ReadOnlySpan<byte> data)
    {
        if (data.Length < 84) return false;
        uint count = BitConverter.ToUInt32(data[80..84]);
        long expected = 84L + 50L * count;
        // Exact size match is decisive; otherwise require a plausible count.
        if (data.Length == expected) return true;
        return count > 0 && count <= 5_000_000 && data.Length >= 84 && expected <= data.Length + 50L * 1024;
            // (truncated binaries are still recognised as binary so they can be reported as such)
    }

    public static Result Read(byte[] data, double scale = 1, CancellationToken ct = default, IProgress<double>? progress = null)
    {
        try
        {
            if (data.Length == 0) return Fail("STL file is empty.", binary: false);
            bool binary = LooksBinary(data);
            // ASCII files start (after whitespace/BOM) with "solid".
            if (!binary)
            {
                string head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
                if (!head.StartsWith("solid", StringComparison.OrdinalIgnoreCase) && data.Length >= 84)
                    binary = true; // binary header that doesn't start with solid
            }
            var raw = binary ? ReadBinary(data, ct, progress) : ReadAscii(data, ct, progress);
            if (raw.ErrorMessage != null && raw.Triangles.Count == 0)
                return Fail(raw.ErrorMessage, binary);
            return Build(raw.Triangles, binary, scale, raw.ErrorMessage);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Fail(ex.Message, binary: false); }
    }

    /// <summary>Legacy-shaped overload kept for call-site compatibility.</summary>
    public static Result Read(byte[] data, bool isBinary)
        => Read(data, 1);

    public static Result ReadFile(string path, double scale = 1, CancellationToken ct = default, IProgress<double>? progress = null)
        => Read(File.ReadAllBytes(path), scale, ct, progress);

    private static Result Fail(string msg, bool binary) => new()
    {
        Success = false, ErrorMessage = msg, IsBinary = binary,
        Bounds = (0, 0, 0, 0, 0, 0),
    };

    private sealed record Raw(List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> Triangles, string? ErrorMessage);

    private static Raw ReadBinary(byte[] data, CancellationToken ct, IProgress<double>? progress)
    {
        var tris = new List<(Vector3, Vector3, Vector3, Vector3)>();
        if (data.Length < 84) return new Raw(tris, $"Binary STL too short ({data.Length} bytes; expected an 80-byte header + triangle count).");
        uint count = BitConverter.ToUInt32(data, 80);
        long expected = 84L + 50L * count;
        if (count == 0) return new Raw(tris, "Binary STL declares 0 triangles.");
        if (data.Length < expected)
            return new Raw(tris, $"Binary STL truncated: header declares {count:N0} triangles ({expected:N0} bytes) but file has {data.Length:N0} bytes.");
        tris.Capacity = (int)Math.Min(count, int.MaxValue);
        for (int i = 0; i < count; i++)
        {
            if ((i & 8191) == 0) { ct.ThrowIfCancellationRequested(); progress?.Report((double)i / count); }
            int o = 84 + i * 50;
            Vector3 F(int off) => new(BitConverter.ToSingle(data, off), BitConverter.ToSingle(data, off + 4), BitConverter.ToSingle(data, off + 8));
            var n = F(o); var a = F(o + 12); var b = F(o + 24); var c = F(o + 36);
            tris.Add((a, b, c, n));
        }
        progress?.Report(1);
        return new Raw(tris, null);
    }

    private static Raw ReadAscii(byte[] data, CancellationToken ct, IProgress<double>? progress)
    {
        var tris = new List<(Vector3, Vector3, Vector3, Vector3)>();
        string text;
        try { text = Encoding.UTF8.GetString(data); }
        catch (Exception ex) { return new Raw(tris, "Could not decode ASCII STL as UTF-8: " + ex.Message); }
        var lines = text.Split('\n');
        Vector3 normal = default; var verts = new List<Vector3>(3); bool inFacet = false;
        for (int li = 0; li < lines.Length; li++)
        {
            if ((li & 16383) == 0) { ct.ThrowIfCancellationRequested(); progress?.Report((double)li / Math.Max(1, lines.Length)); }
            var line = lines[li].Trim();
            if (line.Length == 0 || line.StartsWith(';')) continue;
            if (line.StartsWith("facet", StringComparison.OrdinalIgnoreCase))
            {
                var p = ParseVec3(line);
                if (p != null) { normal = p.Value; verts.Clear(); inFacet = true; }
            }
            else if (inFacet && line.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                var p = ParseVec3(line);
                if (p != null) verts.Add(p.Value);
                if (verts.Count == 3) { tris.Add((verts[0], verts[1], verts[2], normal)); verts.Clear(); }
            }
            else if (line.StartsWith("endfacet", StringComparison.OrdinalIgnoreCase)) { inFacet = false; verts.Clear(); }
        }
        progress?.Report(1);
        if (tris.Count == 0) return new Raw(tris, "No facets parsed from ASCII STL (expected 'facet normal … / vertex …' lines). File may be truncated or not an STL.");
        return new Raw(tris, null);
    }

    private static Vector3? ParseVec3(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // "facet normal x y z" -> last 3; "vertex x y z" -> last 3
        if (parts.Length < 3) return null;
        var fmt = NumberStyles.Float;
        if (float.TryParse(parts[^3], fmt, CultureInfo.InvariantCulture, out var x) &&
            float.TryParse(parts[^2], fmt, CultureInfo.InvariantCulture, out var y) &&
            float.TryParse(parts[^1], fmt, CultureInfo.InvariantCulture, out var z))
            return new Vector3(x, y, z);
        return null;
    }

    private static Result Build(List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)> raw, bool binary, double scale, string? partialError)
    {
        var warnings = new List<string>();
        if (partialError != null) warnings.Add(partialError);
        if (scale <= 0 || !double.IsFinite(scale)) { scale = 1; warnings.Add("Invalid scale ignored; using 1.0 (mm)."); }

        // Weld vertices (quantised to 1e-4 mm) and drop degenerates.
        var map = new Dictionary<(long, long, long), int>();
        var mesh = new Mesh();
        int degenerate = 0, welded = 0, flipped = 0;
        (long, long, long) Key(Vector3 v) => ((long)Math.Round(v.X * scale * 10000.0), (long)Math.Round(v.Y * scale * 10000.0), (long)Math.Round(v.Z * scale * 10000.0));
        int Idx(Vector3 v)
        {
            var k = Key(v);
            if (map.TryGetValue(k, out int id)) { welded++; return id; }
            id = mesh.Vertices.Count;
            map[k] = id;
            mesh.Vertices.Add(new Vector3((float)(v.X * scale), (float)(v.Y * scale), (float)(v.Z * scale)));
            return id;
        }

        foreach (var (a, b, c, stored) in raw)
        {
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c)) { degenerate++; continue; }
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.LengthSquared() < 1e-18) { degenerate++; continue; }
            // Local flip fix: face normal opposing a stored non-zero normal.
            bool flip = false;
            if (stored.LengthSquared() > 1e-12 && Vector3.Dot(cross, stored) < 0) flip = true;
            int ia = Idx(a), ib = Idx(flip ? c : b), ic = Idx(flip ? b : c);
            if (ia == ib || ib == ic || ia == ic) { degenerate++; continue; }
            if (flip) flipped++;
            mesh.Indices.Add(ia); mesh.Indices.Add(ib); mesh.Indices.Add(ic);
        }
        while (mesh.Thickness.Count < mesh.Vertices.Count) mesh.Thickness.Add(0);
        while (mesh.Illumination.Count < mesh.Vertices.Count) mesh.Illumination.Add(1);
        if (mesh.TriangleCount == 0)
            return new Result { Success = false, ErrorMessage = "STL contains no usable (non-degenerate) triangles.", IsBinary = binary, Triangles = raw, Warnings = warnings };

        // Global orientation: positive signed volume.
        double vol = mesh.SignedVolume();
        if (vol < 0) { mesh.FlipWinding(); vol = -vol; flipped += mesh.TriangleCount; }

        var analysis = MeshAnalysis.Analyse(mesh);

        var (min, max) = mesh.Bounds();
        return new Result
        {
            Success = true, ErrorMessage = partialError, IsBinary = binary, Triangles = raw, Mesh = mesh,
            Bounds = (min.X, max.X, min.Y, max.Y, min.Z, max.Z),
            DegenerateTriangles = degenerate, WeldedDuplicates = welded,
            FlippedTrianglesFixed = flipped, Watertight = analysis.Watertight,
            NonManifoldEdges = analysis.NonManifoldEdges, Volume = Math.Abs(vol), Warnings = warnings,
        };
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
