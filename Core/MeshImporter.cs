using System.Numerics;

namespace LithophaneGUI.Core;

/// <summary>
/// Import report shown in the UI (Prompt 4): triangles, bounds, watertight?, volume.
/// </summary>
public sealed record ImportReport(
    string Path,
    bool Success,
    string? Error,
    bool IsBinary,
    int Triangles,
    (double MinX, double MaxX, double MinY, double MaxY, double MinZ, double MaxZ) Bounds,
    (double X, double Y, double Z) SizeMm,
    bool Watertight,
    int NonManifoldEdges,
    int BoundaryEdges,
    int DegenerateTriangles,
    double VolumeMm3,
    double EffectiveScale,
    List<string> Warnings)
{
    public string Describe() => Success
        ? $"Triangles: {Triangles:N0}  •  Size: {SizeMm.X:0.#} × {SizeMm.Y:0.#} × {SizeMm.Z:0.#} mm  •  " +
          $"Watertight: {(Watertight ? "yes" : "no")}  •  Volume: {VolumeMm3:0.#} mm³" +
          (NonManifoldEdges > 0 ? $"  •  ⚠ {NonManifoldEdges:N0} non-manifold edges" : "") +
          (DegenerateTriangles > 0 ? $"  •  {DegenerateTriangles:N0} degenerate removed" : "")
        : $"Import failed: {Error}";
}

/// <summary>
/// Cached, repaired STL import (Prompts 4–5). Preview meshes are decimated;
/// export always reloads at full resolution.
/// </summary>
public static class MeshImporter
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (long Mtime, double Scale, Mesh Mesh, ImportReport Report)> Cache = new();

    public static (Mesh Mesh, ImportReport Report) Import(string path, double scale = 1,
        CancellationToken ct = default, IProgress<double>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            var rep = new ImportReport(path ?? "", false, $"STL file not found: {path}", false, 0, (0, 0, 0, 0, 0, 0), (0, 0, 0), false, 0, 0, 0, 0, scale, new());
            return (new Mesh(), rep);
        }
        long mtime = File.GetLastWriteTimeUtc(path).Ticks;
        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var hit) && hit.Mtime == mtime && Math.Abs(hit.Scale - scale) < 1e-12)
                return (hit.Mesh.Clone(), hit.Report);
        }
        var result = StlReader.ReadFile(path, scale, ct, progress);
        var warnings = new List<string>(result.Warnings);
        Mesh mesh = result.Mesh;
        if (result.Success)
        {
            if (MeshAnalysis.RemoveDegenerate(mesh) > 0) warnings.Add("Degenerate triangles removed.");
            var analysis = MeshAnalysis.Analyse(mesh);
            if (!analysis.Watertight && analysis.BoundaryEdges > 0)
                warnings.Add($"{analysis.BoundaryEdges:N0} boundary edges (mesh is not watertight).");
            var b = result.Bounds;
            var report = new ImportReport(path, true, null, result.IsBinary, mesh.TriangleCount, b,
                (b.MaxX - b.MinX, b.MaxY - b.MinY, b.MaxZ - b.MinZ),
                analysis.Watertight, analysis.NonManifoldEdges, analysis.BoundaryEdges,
                result.DegenerateTriangles, Math.Abs(mesh.SignedVolume()), scale, warnings);
            lock (Gate) Cache[path] = (mtime, scale, mesh.Clone(), report);
            return (mesh, report);
        }
        var fail = new ImportReport(path, false, result.ErrorMessage, result.IsBinary, 0, (0, 0, 0, 0, 0, 0), (0, 0, 0), false, 0, 0, 0, 0, scale, warnings);
        return (new Mesh(), fail);
    }

    /// <summary>Short canonical failure message for dialogs (never throws).</summary>
    public static ImportReport TryImport(string path, double scale = 1)
    {
        try { return Import(path, scale).Report; }
        catch (Exception ex)
        {
            return new ImportReport(path, false, ex.Message, false, 0, (0, 0, 0, 0, 0, 0), (0, 0, 0), false, 0, 0, 0, 0, scale, new());
        }
    }

    /// <summary>Decimates a copy for preview when the source is huge (Prompt 4/8).</summary>
    public static Mesh DecimateForPreview(Mesh mesh, int maxTriangles = 200_000)
        => mesh.TriangleCount <= maxTriangles ? mesh : MeshSimplifier.ClusterDecimate(mesh, maxTriangles, out _);
}
