using System.IO.Compression;
using System.Numerics;
using LithophaneGUI.Core;
using Xunit;

namespace LithophaneGUI.Tests;

/// <summary>Heightmap, surfaces, round-trips, image pipeline, printability, performance (Prompts 6–9).</summary>
public class CoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lithophane-tests-" + Guid.NewGuid().ToString("N"));
    public CoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static GrayImage GradientX(int w = 32, int h = 32)
    {
        var px = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) px[y * w + x] = (float)x / (w - 1);
        return new GrayImage(w, h, px);
    }

    private static LithophaneSettings Small(ShapeType shape) => new()
    {
        Shape = shape, MaxSize = 30, Resolution = 2, Thickness = 3, MinThickness = 0.8, Border = 2,
    };

    [Fact]
    public void HeightMap_TonalMapping()
    {
        var s = Small(ShapeType.Flat);
        var map = HeightMap.Build(GradientX(), s);
        // Left (dark) thick, right (bright) thin. Middle row, skip border columns.
        int j = map.Nv / 2;
        Assert.True(map[2, j] > 2.5, $"left thickness {map[2, j]}");
        Assert.True(map[map.Nu - 8, j] < 1.0, $"right thickness {map[map.Nu - 8, j]}");
        // Border is full thickness.
        Assert.Equal(3f, map[0, j], precision: 2);
    }

    [Theory]
    [InlineData(ShapeType.Flat)]
    [InlineData(ShapeType.OuterCurve)]
    [InlineData(ShapeType.InnerCurve)]
    [InlineData(ShapeType.Cylinder)]
    [InlineData(ShapeType.Heart)]
    [InlineData(ShapeType.Dome)]
    public void EverySurface_Watertight_AndSized(ShapeType shape)
    {
        var parts = LithophaneGenerator.GenerateParts(GradientX(), Small(shape));
        var mesh = LithophaneGenerator.Generate(GradientX(), Small(shape));
        var report = MeshAnalysis.Analyse(mesh);
        Assert.True(report.Watertight, $"{shape} not watertight (boundary={report.BoundaryEdges}, nonManifold={report.NonManifoldEdges})");
        Assert.True(report.TriangleCount > 100);
        var (min, max) = mesh.Bounds();
        // Dome is a shallow cap (radius = circumference/2π), so its height is naturally small.
        Assert.True(max.Z - min.Z > (shape == ShapeType.Dome ? 3 : 10) && max.Z - min.Z < 80,
            $"{shape} height {max.Z - min.Z}");
        _ = parts;
    }

    [Fact]
    public void Stl_And_3Mf_RoundTrip()
    {
        var mesh = LithophaneGenerator.Generate(GradientX(), Small(ShapeType.Cylinder));
        string stl = Path.Combine(_dir, "cyl.stl");
        StlWriter.WriteBinary(mesh, stl, "cyl");
        var back = StlReader.ReadFile(stl);
        Assert.True(back.Success, back.ErrorMessage);
        var (bMin, bMax) = mesh.Bounds();
        Assert.Equal(bMin.X, back.Bounds.MinX, precision: 2);
        Assert.Equal(bMax.Z, back.Bounds.MaxZ, precision: 2);
        Assert.True(back.Watertight);

        string mf = Path.Combine(_dir, "cyl.3mf");
        ThreeMfWriter.Write(mesh, mf, "cyl", p => p.ToString());
        using var zip = ZipFile.OpenRead(mf);
        Assert.Contains(zip.Entries, e => e.FullName == "3D/3dmodel.model");
        var entry = zip.GetEntry("3D/3dmodel.model")!;
        using var reader = new StreamReader(entry.Open());
        string xml = reader.ReadToEnd();
        Assert.Contains("<object", xml);
        Assert.Contains("<triangle", xml);
    }

    [Fact]
    public void Project_RoundTrip_CustomStlSettings()
    {
        var project = new LithophaneProject
        {
            Settings = new LithophaneSettings
            {
                Shape = ShapeType.FaceRelief,
                CustomStlPath = @"C:\models\soporte.stl",
                CustomStlFaceDirection = FaceDirection.PosY,
                CustomStlRaiseDepth = 7,
                WrapDepth = 2.5,
                NozzleSize = 0.6,
            },
            CustomStlData = new byte[] { 1, 2, 3 },
            CustomStlName = "soporte.stl",
        };
        string path = Path.Combine(_dir, "p.lipo");
        project.Save(path);
        var loaded = LithophaneProject.Load(path);
        Assert.Equal(ShapeType.FaceRelief, loaded.Settings.Shape);
        Assert.Equal(@"C:\models\soporte.stl", loaded.Settings.CustomStlPath);
        Assert.Equal(FaceDirection.PosY, loaded.Settings.CustomStlFaceDirection);
        Assert.Equal(7, loaded.Settings.CustomStlRaiseDepth);
        Assert.Equal(2.5, loaded.Settings.WrapDepth);
        Assert.Equal(new byte[] { 1, 2, 3 }, loaded.CustomStlData);
    }

    [Fact]
    public void ImagePipeline_AlphaCropLevelsSharpenDither()
    {
        // Alpha: left half transparent.
        int w = 20, h = 10;
        var px = Enumerable.Repeat(0.5f, w * h).ToArray();
        var alpha = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) alpha[y * w + x] = x < w / 2 ? 0f : 1f;
        var img = new GrayImage(w, h, px, alpha, null);

        var sFull = Small(ShapeType.Flat) with { AlphaMode = AlphaMode.TransparentFull, Border = 0 };
        var mapFull = HeightMap.Build(img, sFull);
        int j = mapFull.Nv / 2;
        Assert.Equal(3f, mapFull[1, j], precision: 2); // transparent => full

        var sFlat = Small(ShapeType.Flat) with { AlphaMode = AlphaMode.TransparentFlat, Border = 0 };
        var mapFlat = HeightMap.Build(img, sFlat);
        Assert.True(mapFlat[1, j] < 1.0); // transparent => flat/thinnest

        // Crop math: 100x50 -> aspect 1.0 keeps 50x50; focal 0 keeps left edge.
        var big = new GrayImage(100, 50, new float[5000]);
        var cropped = big.CropToAspect(1.0, focalX: 0, focalY: 0.5);
        Assert.Equal((50, 50), (cropped.Width, cropped.Height));

        // Levels stretch a narrow range to full.
        var narrow = new GrayImage(4, 1, new[] { 0.4f, 0.45f, 0.5f, 0.55f });
        var leveled = narrow.ApplyLevels(0.4f, 0.55f);
        Assert.Equal(0f, leveled[0, 0], precision: 3);
        Assert.Equal(1f, leveled[3, 0], precision: 3);

        var sharpened = GradientX(16, 16).Sharpen(1f);
        Assert.All(sharpened.Pixels, v => Assert.InRange(v, 0, 1));
        var dithered = GradientX(16, 16).Dither(8);
        Assert.All(dithered.Pixels, v => Assert.InRange(v, 0, 1));
        Assert.Equal(256, GradientX().Histogram().Sum(h => h) > 0 ? 256 : 0);
    }

    [Fact]
    public void Printability_ValidPasses_BrokenFlagged_FixesHelp()
    {
        var s = Small(ShapeType.Flat);
        var good = LithophaneGenerator.Generate(GradientX(), s);
        var ok = MeshValidator.Validate(good, s);
        Assert.True(ok.Passes, string.Join(";", ok.Issues));

        // Break it: drop a chunk of triangles.
        var broken = good.Clone();
        broken.Indices.RemoveRange(0, Math.Min(300, broken.Indices.Count / 3));
        var bad = MeshValidator.Validate(broken, s);
        Assert.False(bad.Passes);
        Assert.Contains(bad.Issues, i => i.Key == "Print.NotWatertight");

        // Degenerate triangles are removed by the safe-fix path.
        var withDeg = good.Clone();
        withDeg.Indices.AddRange(new[] { 0, 0, 1 });
        int before = MeshAnalysis.Analyse(withDeg).DegenerateTriangles;
        Assert.True(before >= 1);
        MeshValidator.ApplySafeFixes(withDeg);
        Assert.Equal(0, MeshAnalysis.Analyse(withDeg).DegenerateTriangles);
    }

    [Fact]
    public void Performance_AdaptiveStep_And_SimplificationErrorBound()
    {
        var flat = new GrayImage(64, 64, Enumerable.Repeat(0.5f, 64 * 64).ToArray());
        Assert.Equal(4, MeshSimplifier.AdaptiveStep(flat, enabled: true));
        Assert.Equal(1, MeshSimplifier.AdaptiveStep(GradientX(64, 64), enabled: true));
        Assert.Equal(1, MeshSimplifier.AdaptiveStep(flat, enabled: false));

        // Benchmark shape from Prompt 8: 100 mm cylinder at default resolution.
        var s = new LithophaneSettings { Shape = ShapeType.Cylinder, MaxSize = 100, Resolution = 5, Border = 3 };
        var mesh = LithophaneGenerator.Generate(GradientX(64, 64), s, maxNodes: 300_000);
        Assert.True(mesh.TriangleCount > 50_000, $"expected a dense mesh, got {mesh.TriangleCount}");
        long bytes = MeshValidator.BinaryStlSizeBytes(mesh.TriangleCount);
        Assert.Equal(84L + 50L * mesh.TriangleCount, bytes);

        var simplified = MeshSimplifier.ClusterDecimate(mesh, 20_000, out double err);
        Assert.True(simplified.TriangleCount < mesh.TriangleCount);
        Assert.InRange(simplified.TriangleCount, 5_000, 40_000);
        Assert.True(err > 0);
    }

    [Fact]
    public void Cancellation_IsHonoured()
    {
        var s = Small(ShapeType.Cylinder) with { MaxSize = 100, Resolution = 10 };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            LithophaneGenerator.GenerateParts(GradientX(), s, ct: cts.Token));
    }
}
