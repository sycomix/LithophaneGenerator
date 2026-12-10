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

    /// <summary>Effective STL part list for settings (multi-path wins over single path).</summary>
    public static IReadOnlyList<string> EffectivePaths(LithophaneSettings s)
    {
        if (s.CustomStlPaths is { Count: > 0 }) return s.CustomStlPaths;
        return string.IsNullOrWhiteSpace(s.CustomStlPath) ? Array.Empty<string>() : new[] { s.CustomStlPath };
    }

    /// <summary>
    /// Imports several STL parts as one combined body, preserving their relative
    /// positions (multi-part prints such as a soporte assembly). Scale-to-fit and
    /// relief/wrap then operate on the combined object with one shared factor.
    /// </summary>
    public static (Mesh Mesh, ImportReport Report) ImportMultiple(IReadOnlyList<string> paths, double scale = 1,
        CancellationToken ct = default, IProgress<double>? progress = null)
    {
        var combined = new Mesh();
        var warnings = new List<string>();
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
        int tris = 0, nonManifold = 0, boundary = 0, degenerate = 0;
        bool allOk = true, allWatertight = paths.Count > 0;
        string? firstError = null;
        double volume = 0;
        for (int idx = 0; idx < paths.Count; idx++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(paths.Count == 0 ? 1 : (double)idx / paths.Count);
            var (mesh, rep) = Import(paths[idx], scale, ct, progress);
            warnings.AddRange(rep.Warnings);
            if (!rep.Success || mesh.TriangleCount == 0)
            {
                allOk = false; allWatertight = false;
                firstError ??= rep.Error ?? $"Could not import {paths[idx]}";
                continue;
            }
            int offset = combined.Vertices.Count;
            combined.Vertices.AddRange(mesh.Vertices);
            combined.Thickness.AddRange(mesh.Thickness);
            combined.Illumination.AddRange(mesh.Illumination);
            while (combined.Thickness.Count < combined.Vertices.Count) combined.Thickness.Add(0);
            while (combined.Illumination.Count < combined.Vertices.Count) combined.Illumination.Add(1);
            foreach (int vi in mesh.Indices) combined.Indices.Add(vi + offset);
            tris += mesh.TriangleCount;
            degenerate += rep.DegenerateTriangles;
            nonManifold += rep.NonManifoldEdges;
            boundary += rep.BoundaryEdges;
            allWatertight &= rep.Watertight;
            volume += Math.Abs(mesh.SignedVolume());
            var b = rep.Bounds;
            minX = Math.Min(minX, b.MinX); maxX = Math.Max(maxX, b.MaxX);
            minY = Math.Min(minY, b.MinY); maxY = Math.Max(maxY, b.MaxY);
            minZ = Math.Min(minZ, b.MinZ); maxZ = Math.Max(maxZ, b.MaxZ);
        }
        progress?.Report(1);
        string joined = string.Join(";", paths);
        if (!allOk || combined.TriangleCount == 0)
        {
            var fail = new ImportReport(joined, false, firstError ?? "No STL parts could be imported.",
                false, tris, tris > 0 ? (minX, maxX, minY, maxY, minZ, maxZ) : (0, 0, 0, 0, 0, 0),
                tris > 0 ? (maxX - minX, maxY - minY, maxZ - minZ) : (0, 0, 0),
                false, nonManifold, boundary, degenerate, volume, scale, warnings);
            return (combined, fail);
        }
        var report = new ImportReport(joined, true, null, paths.Count > 0, tris,
            (minX, maxX, minY, maxY, minZ, maxZ), (maxX - minX, maxY - minY, maxZ - minZ),
            allWatertight, nonManifold, boundary, degenerate, volume, scale, warnings);
        return (combined, report);
    }

    /// <summary>Imports the STL part(s) referenced by settings (single or multi).</summary>
    public static (Mesh Mesh, ImportReport Report) ImportForSettings(LithophaneSettings s,
        CancellationToken ct = default, IProgress<double>? progress = null)
    {
        var paths = EffectivePaths(s);
        if (paths.Count == 0)
        {
            var rep = new ImportReport("", false, "No STL file chosen.", false, 0, (0, 0, 0, 0, 0, 0), (0, 0, 0), false, 0, 0, 0, 0, s.CustomStlScale, new());
            return (new Mesh(), rep);
        }
        return paths.Count == 1
            ? Import(paths[0], s.CustomStlScale, ct, progress)
            : ImportMultiple(paths, s.CustomStlScale, ct, progress);
    }

    public static ImportReport TryImportForSettings(LithophaneSettings s)
    {
        try { return ImportForSettings(s).Report; }
        catch (Exception ex)
        {
            return new ImportReport(string.Join(";", EffectivePaths(s)), false, ex.Message, false, 0, (0, 0, 0, 0, 0, 0), (0, 0, 0), false, 0, 0, 0, 0, s.CustomStlScale, new());
        }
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
