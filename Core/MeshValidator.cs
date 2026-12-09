namespace LithophaneGUI.Core;

/// <summary>One pre-export printability finding (Prompt 7).</summary>
public sealed record ValidationIssue(string Key, double Value, bool IsWarning)
{
    public override string ToString() => $"{Key} ({Value:0.#})";
}

/// <summary>
/// Pre-export validation panel logic (Prompt 7): watertight/manifold,
/// min wall vs nozzle, overhang, triangle count, rough filament/time estimate.
/// Settings min-thickness is the authoritative wall for slab lithophanes;
/// imported meshes fall back to the sampled estimate in MeshAnalysis.
/// </summary>
public static class MeshValidator
{
    public sealed record Result(
        List<ValidationIssue> Issues,
        MeshAnalysis.Report Analysis,
        double EstimatedFilamentGrams,
        double EstimatedMinutes,
        long BinaryStlBytes)
    {
        public bool Passes => !Issues.Any(i => !i.IsWarning);
    }

    public static Result Validate(Mesh mesh, LithophaneSettings s)
    {
        var analysis = MeshAnalysis.Analyse(mesh);
        var issues = new List<ValidationIssue>();

        if (!analysis.Watertight && analysis.BoundaryEdges > 0)
            issues.Add(new("Print.NotWatertight", analysis.BoundaryEdges, IsWarning: false));
        if (analysis.NonManifoldEdges > 0)
            issues.Add(new("Print.NonManifold", analysis.NonManifoldEdges, IsWarning: false));
        if (analysis.DegenerateTriangles > 0)
            issues.Add(new("Print.Degenerate", analysis.DegenerateTriangles, IsWarning: true));

        double minWall = s.Shape is ShapeType.CustomStl or ShapeType.FaceRelief or ShapeType.WrapDisplacement
            ? analysis.MinWallEstimateMm
            : Math.Clamp(s.MinThickness, 0.05, Math.Max(0.1, s.Thickness));
        double nozzle = Math.Max(0.1, s.NozzleSize);
        if (minWall > 0 && minWall < 2 * nozzle)
            issues.Add(new("Print.MinWallVsNozzle", minWall, IsWarning: true));

        if (analysis.MaxOverhangDegrees > 60)
            issues.Add(new("Print.Overhang", analysis.MaxOverhangDegrees, IsWarning: true));

        // Self-intersection check on relief meshes is approximated by a
        // degenerate/duplicate-triangle scan (exact triangle intersection is
        // out of scope for the preview budget); duplicates are reported.
        int duplicateTris = CountDuplicateTriangles(mesh);
        if (duplicateTris > 0)
            issues.Add(new("Print.DuplicateTriangles", duplicateTris, IsWarning: true));

        double volumeCm3 = Math.Max(0, analysis.Volume) / 1000.0;
        // Rough solid estimate: 100% infill PLA at 1.24 g/cm³, ~10 mm³/s volumetric rate.
        double grams = volumeCm3 * 1.24;
        double minutes = volumeCm3 * 1000 / 10 / 60;
        long bytes = 84L + 50L * mesh.TriangleCount;
        return new Result(issues, analysis, grams, minutes, bytes);
    }

    /// <summary>Safe one-click fixes: drop degenerates, fill holes, fix winding. Returns fix keys applied.</summary>
    public static List<string> ApplySafeFixes(Mesh mesh)
    {
        var fixes = new List<string>();
        if (MeshAnalysis.RemoveDegenerate(mesh) > 0) fixes.Add("Print.FixDegenerate");
        if (MeshAnalysis.FillHoles(mesh) > 0) fixes.Add("Print.FixHoles");
        if (mesh.SignedVolume() < 0) { mesh.FlipWinding(); fixes.Add("Print.FixWinding"); }
        return fixes;
    }

    private static int CountDuplicateTriangles(Mesh mesh)
    {
        var seen = new HashSet<(int, int, int)>();
        int dup = 0;
        for (int t = 0; t < mesh.TriangleCount; t++)
        {
            var tri = new[] { mesh.Indices[3 * t], mesh.Indices[3 * t + 1], mesh.Indices[3 * t + 2] };
            Array.Sort(tri);
            var key = (tri[0], tri[1], tri[2]);
            if (!seen.Add(key)) dup++;
        }
        return dup;
    }

    /// <summary>Estimated binary STL size in bytes (Prompt 8).</summary>
    public static long BinaryStlSizeBytes(int triangles) => 84L + 50L * Math.Max(0, triangles);
}

/// <summary>Export presets per printer/nozzle (Prompt 7).</summary>
public static class PrinterPresets
{
    public sealed record Preset(string Name, double NozzleMm, double ResolutionPerMm);

    public static readonly Preset[] All =
    {
        new("0.4 mm nozzle (recommended)", 0.4, 5),
        new("0.25 mm nozzle (fine detail)", 0.25, 8),
        new("0.6 mm nozzle (fast)", 0.6, 3.33),
        new("0.8 mm nozzle (vases)", 0.8, 2.5),
    };

    /// <summary>Applies a preset by name/index: nozzle size + a sensible resolution.</summary>
    public static LithophaneSettings Apply(LithophaneSettings s, int presetIndex)
    {
        if (presetIndex < 0 || presetIndex >= All.Length) return s;
        var p = All[presetIndex];
        double minT = Math.Max(s.MinThickness, 2 * p.NozzleMm);
        return s with { PrinterPreset = p.Name, NozzleSize = p.NozzleMm, Resolution = p.ResolutionPerMm, MinThickness = minT };
    }

    public static int IndexOf(string name) => Array.FindIndex(All, p => p.Name == name);
}
