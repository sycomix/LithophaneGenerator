using System.Numerics;

namespace LithophaneGUI.Core;

/// <summary>Manifold / watertight analysis and small repairs (Prompts 4 &amp; 7).</summary>
public static class MeshAnalysis
{
    public sealed record Report(
        bool Watertight,
        int NonManifoldEdges,
        int BoundaryEdges,
        int DegenerateTriangles,
        double Volume,
        (Vector3 Min, Vector3 Max) Bounds,
        double MinWallEstimateMm,
        int TriangleCount,
        int VertexCount,
        double MaxOverhangDegrees);

    public static Report Analyse(Mesh mesh)
    {
        var edges = new Dictionary<(int, int), int>();
        int degenerate = 0;
        void Edge(int a, int b) { var k = a < b ? (a, b) : (b, a); edges[k] = edges.GetValueOrDefault(k) + 1; }
        double maxOverhang = 0;
        var preBounds = mesh.Vertices.Count > 0 ? mesh.Bounds() : (Vector3.Zero, Vector3.Zero);
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            if (a == b || b == c || a == c) { degenerate++; continue; }
            var n = Vector3.Cross(mesh.Vertices[b] - mesh.Vertices[a], mesh.Vertices[c] - mesh.Vertices[a]);
            if (n.LengthSquared() < 1e-18) { degenerate++; continue; }
            Edge(a, b); Edge(b, c); Edge(c, a);
            n = Vector3.Normalize(n);
            // Overhang severity for downward faces: 0° = vertical wall, 90° = flat
            // ceiling. Faces resting on the print bed (bottom cap) are excluded.
            if (n.Z < -0.01)
            {
                var centroid = (mesh.Vertices[a] + mesh.Vertices[b] + mesh.Vertices[c]) / 3f;
                bool onBed = centroid.Z <= preBounds.Item1.Z + 0.05f;
                if (!onBed)
                {
                    double overhang = 90 - Math.Acos(Math.Clamp(Math.Abs(n.Z), 0, 1)) * 180 / Math.PI;
                    maxOverhang = Math.Max(maxOverhang, overhang);
                }
            }
        }
        int nonManifold = edges.Values.Count(v => v > 2);
        int boundary = edges.Values.Count(v => v == 1);
        var bounds = mesh.Vertices.Count > 0 ? mesh.Bounds() : (Vector3.Zero, Vector3.Zero);
        return new Report(
            Watertight: nonManifold == 0 && boundary == 0 && mesh.TriangleCount > 0,
            NonManifoldEdges: nonManifold, BoundaryEdges: boundary, DegenerateTriangles: degenerate,
            Volume: Math.Abs(mesh.SignedVolume()), Bounds: bounds,
            MinWallEstimateMm: EstimateMinWall(mesh), TriangleCount: mesh.TriangleCount,
            VertexCount: mesh.Vertices.Count, MaxOverhangDegrees: maxOverhang);
    }

    /// <summary>
    /// Rough minimum wall estimate: minimum distance from any front-ish vertex to
    /// the closest other vertex in the same connected component, capped by the
    /// overall size. For slab meshes the caller can supply exact thickness via
    /// <see cref="Mesh.Thickness"/>; this is a fallback heuristic for imports.
    /// </summary>
    public static double EstimateMinWall(Mesh mesh)
    {
        if (mesh.Thickness.Count == mesh.Vertices.Count && mesh.Thickness.Count > 0)
        {
            var positive = mesh.Thickness.Where(t => t > 0).ToList();
            if (positive.Count > 0) return positive.Min();
        }
        // Nearest-neighbour (sampled) — an upper bound on local feature size.
        int n = mesh.Vertices.Count;
        if (n < 2) return 0;
        int step = Math.Max(1, n / 2000);
        double best = double.MaxValue;
        for (int i = 0; i < n; i += step)
            for (int j = 0; j < n; j += step)
            {
                if (i == j) continue;
                double d = Vector3.Distance(mesh.Vertices[i], mesh.Vertices[j]);
                if (d > 0) best = Math.Min(best, d);
            }
        return double.IsFinite(best) ? best : 0;
    }

    /// <summary>Removes degenerate triangles from a mesh in place; returns how many were removed.</summary>
    public static int RemoveDegenerate(Mesh mesh)
    {
        var keep = new List<int>(mesh.Indices.Count);
        int removed = 0;
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            var area2 = Vector3.Cross(mesh.Vertices[b] - mesh.Vertices[a], mesh.Vertices[c] - mesh.Vertices[a]).LengthSquared();
            if (a == b || b == c || a == c || area2 < 1e-18) { removed++; continue; }
            keep.Add(a); keep.Add(b); keep.Add(c);
        }
        mesh.Indices.Clear(); mesh.Indices.AddRange(keep);
        return removed;
    }

    /// <summary>
    /// Fills boundary holes with a centroid fan (one fan per boundary loop).
    /// Loops are chained from singly-used directed edges; unchained holes are
    /// left alone. Returns number of triangles added.
    /// </summary>
    public static int FillHoles(Mesh mesh)
    {
        var edgeCount = new Dictionary<(int, int), int>();
        void Count(int a, int b) { var k = a < b ? (a, b) : (b, a); edgeCount[k] = edgeCount.GetValueOrDefault(k) + 1; }
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            Count(a, b); Count(b, c); Count(c, a);
        }
        // Directed boundary edges (edges used once, in triangle winding order).
        var next = new Dictionary<int, List<int>>();
        var boundary = new HashSet<int>();
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
            {
                var k = u < v ? (u, v) : (v, u);
                if (edgeCount[k] == 1)
                {
                    // Hole loop runs opposite to this winding.
                    if (!next.TryGetValue(v, out var l)) next[v] = l = new List<int>();
                    l.Add(u);
                    boundary.Add(u); boundary.Add(v);
                }
            }
        }
        if (boundary.Count == 0) return 0;
        var visited = new HashSet<int>();
        int added = 0;
        foreach (int start in boundary)
        {
            if (visited.Contains(start)) continue;
            // Walk the loop.
            var loop = new List<int>();
            int cur = start;
            bool ok = true;
            for (int guard = 0; guard < boundary.Count + 2; guard++)
            {
                loop.Add(cur); visited.Add(cur);
                if (!next.TryGetValue(cur, out var cands) || cands.Count == 0) { ok = false; break; }
                int nxt = cands[0];
                cands.RemoveAt(0);
                if (nxt == start) break;
                cur = nxt;
                if (guard == boundary.Count + 1) ok = false;
            }
            if (!ok || loop.Count < 3) continue;
            var centroid = Vector3.Zero;
            foreach (int idx in loop) centroid += mesh.Vertices[idx];
            centroid /= loop.Count;
            int ci = mesh.Vertices.Count;
            mesh.Vertices.Add(centroid);
            mesh.Thickness.Add(0); mesh.Illumination.Add(1);
            for (int i = 0; i < loop.Count; i++)
            {
                int a = loop[i], b = loop[(i + 1) % loop.Count];
                mesh.Indices.Add(a); mesh.Indices.Add(ci); mesh.Indices.Add(b);
                added++;
            }
        }
        if (mesh.SignedVolume() < 0 && mesh.TriangleCount > 0) { /* leave winding; caller decides */ }
        return added;
    }

    /// <summary>Per-vertex normals (area-weighted), honouring sharp edges only approximately.</summary>
    public static Vector3[] VertexNormals(Mesh mesh)
    {
        var normals = new Vector3[mesh.Vertices.Count];
        var tris = new int[mesh.TriangleCount];
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = mesh.Indices[3 * t], b = mesh.Indices[3 * t + 1], c = mesh.Indices[3 * t + 2];
            var n = Vector3.Cross(mesh.Vertices[b] - mesh.Vertices[a], mesh.Vertices[c] - mesh.Vertices[a]);
            normals[a] += n; normals[b] += n; normals[c] += n;
            tris[t] = 0;
        }
        for (int i = 0; i < normals.Length; i++)
            normals[i] = normals[i].LengthSquared() > 1e-18 ? Vector3.Normalize(normals[i]) : Vector3.UnitZ;
        return normals;
    }
}
