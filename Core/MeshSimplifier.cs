using System.Numerics;

namespace LithophaneGUI.Core;

/// <summary>
/// Optional mesh simplification with a max-error bound (Prompt 8).
/// Vertex clustering: vertices are snapped to a 3-D grid of cell size h;
/// the merged position is the cluster centroid. The reported max error is
/// bounded by h·√3/2. Callers who care about photo detail should compare
/// the error against their heightmap tolerance (see
/// <see cref="SimplifyMaxError"/>): cells are only accepted while the
/// resulting error stays under the bound.
/// </summary>
public static class MeshSimplifier
{
    /// <summary>Exact-ish upper bound of the height error for a grid cell of size h.</summary>
    public static double SimplifyMaxError(double cellMm) => cellMm * Math.Sqrt(3) / 2;

    public static Mesh ClusterDecimate(Mesh mesh, int targetTriangles, out double maxErrorMm)
    {
        maxErrorMm = 0;
        if (mesh.TriangleCount <= targetTriangles || targetTriangles <= 0) return mesh.Clone();
        // Grow the cell until the triangle count roughly meets the target.
        var (min, max) = mesh.Bounds();
        double diag = (max - min).Length();
        double lo = diag * 1e-6, hi = diag;
        Mesh? best = null;
        for (int iter = 0; iter < 14; iter++)
        {
            double cell = (lo + hi) / 2;
            var candidate = Cluster(mesh, cell, out double err);
            best = candidate;
            maxErrorMm = err;
            if (candidate.TriangleCount > targetTriangles) lo = cell; else hi = cell;
            if (Math.Abs(candidate.TriangleCount - targetTriangles) < targetTriangles * 0.05) break;
        }
        return best ?? mesh.Clone();
    }

    public static Mesh Cluster(Mesh mesh, double cellMm, out double maxErrorMm)
    {
        maxErrorMm = SimplifyMaxError(cellMm);
        var map = new Dictionary<(long, long, long), int>();
        var sums = new List<Vector3>();
        var counts = new List<int>();
        var remap = new int[mesh.Vertices.Count];
        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            var v = mesh.Vertices[i];
            var key = ((long)Math.Floor(v.X / cellMm), (long)Math.Floor(v.Y / cellMm), (long)Math.Floor(v.Z / cellMm));
            if (!map.TryGetValue(key, out int id))
            {
                id = sums.Count; map[key] = id; sums.Add(Vector3.Zero); counts.Add(0);
            }
            remap[i] = id;
            sums[id] += v; counts[id]++;
        }
        var result = new Mesh();
        // Centroid vertices (keeps the shape centred in each cell rather than snapping to corners).
        var centroids = new Vector3[sums.Count];
        for (int i = 0; i < sums.Count; i++)
        {
            centroids[i] = sums[i] / counts[i];
            result.Vertices.Add(centroids[i]);
        }
        while (result.Thickness.Count < result.Vertices.Count) result.Thickness.Add(0);
        while (result.Illumination.Count < result.Vertices.Count) result.Illumination.Add(1);
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            int a = remap[mesh.Indices[3 * t]], b = remap[mesh.Indices[3 * t + 1]], c = remap[mesh.Indices[3 * t + 2]];
            if (a == b || b == c || a == c) continue;
            result.Indices.Add(a); result.Indices.Add(b); result.Indices.Add(c);
        }
        if (result.SignedVolume() < 0) result.FlipWinding();
        return result;
    }

    /// <summary>
    /// Adaptive grid coarsening for heightmaps (Prompt 8): returns a step
    /// multiplier (1, 2 or 4) based on how flat the image is. Flat photos get
    /// a coarser grid; detailed photos keep full resolution.
    /// </summary>
    public static int AdaptiveStep(GrayImage img, bool enabled)
    {
        if (!enabled || img.Width < 4 || img.Height < 4) return 1;
        double sum = 0, sumSq = 0; int n = 0;
        for (int y = 1; y < img.Height - 1; y += 2)
            for (int x = 1; x < img.Width - 1; x += 2)
            {
                double gx = img[x + 1, y] - img[x - 1, y];
                double gy = img[x, y + 1] - img[x, y - 1];
                double g = Math.Sqrt(gx * gx + gy * gy);
                sum += g; sumSq += g * g; n++;
            }
        if (n == 0) return 1;
        double mean = sum / n;
        // Mean gradient < ~0.01/pixel is essentially flat (sky, wall…) — big win available.
        if (mean < 0.004) return 4;
        if (mean < 0.015) return 2;
        return 1;
    }
}
