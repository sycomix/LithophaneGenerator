using System.IO.Compression;
using System.Numerics;
using LithophaneGUI.Core;
using LithophaneGUI.Rendering;
using Xunit;

namespace LithophaneGUI.Tests;

/// <summary>Synthetic fixtures + Prompt 1/2/3/4 tests.</summary>
public class CustomStlModesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lithophane-tests-" + Guid.NewGuid().ToString("N"));
    public CustomStlModesTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ------------------------------------------------------------ fixtures

    internal static Mesh Frustum(double rBottom = 20, double rTop = 10, double height = 40, int seg = 24)
    {
        var m = new Mesh();
        var bot = new Vector3[seg]; var top = new Vector3[seg];
        for (int i = 0; i < seg; i++)
        {
            double a = 2 * Math.PI * i / seg;
            bot[i] = new Vector3((float)(rBottom * Math.Cos(a)), (float)(rBottom * Math.Sin(a)), 0);
            top[i] = new Vector3((float)(rTop * Math.Cos(a)), (float)(rTop * Math.Sin(a)), (float)height);
        }
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            int ia = Idx(m, a), ib = Idx(m, b), ic = Idx(m, c);
            m.Indices.Add(ia); m.Indices.Add(ib); m.Indices.Add(ic);
        }
        for (int i = 0; i < seg; i++)
        {
            int n = (i + 1) % seg;
            Tri(bot[i], bot[n], top[n]); Tri(bot[i], top[n], top[i]);
            var cb = new Vector3(0, 0, 0); var ct = new Vector3(0, 0, (float)height);
            Tri(cb, bot[n], bot[i]); Tri(ct, top[i], top[n]);
        }
        return Finish(m);
    }

    /// <summary>Elliptical cross-section (in XZ) extruded along Y — soporte-style fixture.</summary>
    internal static Mesh OvalExtrusion(double a = 25, double b = 8, double length = 30, int seg = 28)
    {
        var m = new Mesh();
        var ring = new (Vector3 Y0, Vector3 Y1)[seg];
        for (int i = 0; i < seg; i++)
        {
            double th = 2 * Math.PI * i / seg;
            var xz = new Vector3((float)(a * Math.Cos(th)), 0, (float)(b * Math.Sin(th)));
            ring[i] = (xz with { Y = 0 }, xz with { Y = (float)length });
        }
        void Tri(Vector3 p, Vector3 q, Vector3 r)
        {
            int ia = Idx(m, p), ib = Idx(m, q), ic = Idx(m, r);
            m.Indices.Add(ia); m.Indices.Add(ib); m.Indices.Add(ic);
        }
        for (int i = 0; i < seg; i++)
        {
            int n = (i + 1) % seg;
            Tri(ring[i].Y0, ring[n].Y0, ring[n].Y1); Tri(ring[i].Y0, ring[n].Y1, ring[i].Y1);
            Tri(new Vector3(0, 0, 0), ring[n].Y0, ring[i].Y0);
            Tri(new Vector3(0, (float)length, 0), ring[i].Y1, ring[n].Y1);
        }
        return Finish(m);
    }

    internal static Mesh CylinderSolid(double r = 20, double height = 40, int seg = 32, int rings = 4)
    {
        var m = new Mesh();
        var grid = new Vector3[rings + 1][];
        for (int j = 0; j <= rings; j++)
        {
            grid[j] = new Vector3[seg];
            for (int i = 0; i < seg; i++)
            {
                double a = 2 * Math.PI * i / seg;
                grid[j][i] = new Vector3((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), (float)(height * j / rings));
            }
        }
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            int ia = Idx(m, a), ib = Idx(m, b), ic = Idx(m, c);
            m.Indices.Add(ia); m.Indices.Add(ib); m.Indices.Add(ic);
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < seg; i++)
            {
                int n = (i + 1) % seg;
                Tri(grid[j][i], grid[j][n], grid[j + 1][n]);
                Tri(grid[j][i], grid[j + 1][n], grid[j + 1][i]);
            }
        var cb = new Vector3(0, 0, 0); var ct = new Vector3(0, 0, (float)height);
        for (int i = 0; i < seg; i++)
        {
            int n = (i + 1) % seg;
            Tri(cb, grid[0][n], grid[0][i]);
            Tri(ct, grid[rings][i], grid[rings][n]);
        }
        return Finish(m);
    }

    private static int Idx(Mesh m, Vector3 v)
    {
        for (int i = 0; i < m.Vertices.Count; i++)
            if (m.Vertices[i] == v) return i;
        int id = m.Vertices.Count;
        m.Vertices.Add(v); m.Thickness.Add(0); m.Illumination.Add(1);
        return id;
    }

    private static Mesh Finish(Mesh m)
    {
        if (m.SignedVolume() < 0) m.FlipWinding();
        return m;
    }

    private string WriteStl(Mesh mesh, string name)
    {
        string path = Path.Combine(_dir, name);
        StlWriter.WriteBinary(mesh, path, name);
        return path;
    }

    internal static GrayImage GradientX(int w = 40, int h = 30)
    {
        var px = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) px[y * w + x] = (float)x / (w - 1);
        return new GrayImage(w, h, px);
    }

    internal static GrayImage GradientYTopWhite(int w = 40, int h = 40)
    {
        var px = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) px[y * w + x] = 1f - (float)y / (h - 1); // top row (y=0) white
        return new GrayImage(w, h, px);
    }

    private static LithophaneSettings BaseSettings() => new()
    {
        MaxSize = 40, Resolution = 2, Thickness = 3, MinThickness = 0.8, Border = 2,
    };

    // ------------------------------------------------------------ Prompt 1

    [Fact]
    public void Silhouette_Frustum_Watertight_DimsMatch_ThicknessSpreadMatchesTones()
    {
        string path = WriteStl(Frustum(20, 10, 40), "frustum.stl");
        var s = BaseSettings() with
        {
            Shape = ShapeType.CustomStl,
            CustomStlPath = path,
            CustomStlAxis = CustomStlAxis.Z,
            CustomStlMarginTop = 1, CustomStlMarginBottom = 1,
        };
        var img = GradientYTopWhite();
        var parts = LithophaneGenerator.GenerateParts(img, s);
        var mesh = parts.Lithophane;
        var analysis = MeshAnalysis.Analyse(mesh);
        Assert.True(analysis.Watertight, "silhouette output must be watertight");
        var (min, max) = mesh.Bounds();
        double sizeZ = max.Z - min.Z, sizeX = max.X - min.X;
        Assert.InRange(sizeZ, 38, 42);          // source height 40
        Assert.InRange(sizeX, 38, 42);          // source max diameter 40
        Assert.InRange(mesh.Thickness.Min(), 0.7, 0.9);   // brightest => MinThickness
        Assert.InRange(mesh.Thickness.Max(), 2.9, 3.1);   // darkest/margin => Thickness
        Assert.True(mesh.SignedVolume() > 0);
    }

    [Fact]
    public void Silhouette_DegenerateProfile_ThrowsClearly()
    {
        // Flat plate: all vertices at z=0.
        var flat = new Mesh();
        void T(Vector3 a, Vector3 b, Vector3 c)
        {
            int ia = Idx(flat, a), ib = Idx(flat, b), ic = Idx(flat, c);
            flat.Indices.Add(ia); flat.Indices.Add(ib); flat.Indices.Add(ic);
        }
        T(new Vector3(0, 0, 0), new Vector3(20, 0, 0), new Vector3(20, 20, 0));
        T(new Vector3(0, 0, 0), new Vector3(20, 20, 0), new Vector3(0, 20, 0));
        string path = WriteStl(flat, "flat.stl");
        Assert.Throws<InvalidOperationException>(() =>
            SilhouetteProfile.Extract(MeshImporter.Import(path).Mesh, CustomStlAxis.Z, 1));
    }

    // ------------------------------------------------------------ Prompt 2

    [Fact]
    public void FaceRelief_OvalExtrusion_ReliefOnlyOnChosenFace_BoundsPlusRaise()
    {
        var body = OvalExtrusion();
        string path = WriteStl(body, "oval.stl");
        var white = new GrayImage(20, 20, Enumerable.Repeat(1f, 400).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.FaceRelief,
            CustomStlPath = path,
            CustomStlFaceDirection = FaceDirection.PosZ,
            CustomStlRaiseDepth = 5,
            CustomStlEmbedDepth = 0.2,
            CustomStlInset = 1,
        };
        var (mesh, _) = CustomStlModes.GenerateFaceRelief(white, s);
        var (min, max) = mesh.Bounds();
        var (bMin, bMax) = body.Bounds();
        // Top grows by exactly the raise depth (white = raised 5 mm).
        Assert.InRange(max.Z - bMax.Z, 4.4, 5.6);
        // No growth in X/Y beyond the body.
        Assert.True(max.X <= bMax.X + 0.01 && min.X >= bMin.X - 0.01);
        Assert.True(max.Y <= bMax.Y + 0.01 && min.Y >= bMin.Y - 0.01);
        // Relief exists as its own part.
        var ranges = mesh.PartRanges();
        Assert.Contains(ranges, r => r.Kind == MeshPart.CustomRelief);
        Assert.Contains(ranges, r => r.Kind == MeshPart.CustomBody);
        // Preview thickness parity with built-ins: white (raised) => MinThickness (glows).
        var reliefRange = ranges.Single(r => r.Kind == MeshPart.CustomRelief);
        float minReliefT = mesh.Thickness.Skip(reliefRange.VertexStart).Take(reliefRange.VertexCount).Min();
        Assert.True(Math.Abs(minReliefT - 0.8f) < 0.05, $"relief preview thickness min {minReliefT}");
    }

    [Fact]
    public void FaceRelief_PhotoNotMirrored_AsymmetricFromBothFaces()
    {
        string path = WriteStl(OvalExtrusion(), "oval2.stl");
        var img = GradientX(40, 30); // left black -> right white

        double ReliefAtSide(FaceDirection dir, bool positiveXSide)
        {
            var s = BaseSettings() with
            {
                Shape = ShapeType.FaceRelief, CustomStlPath = path,
                CustomStlFaceDirection = dir, CustomStlRaiseDepth = 5, CustomStlEmbedDepth = 0.2, CustomStlInset = 1,
            };
            var (mesh, _) = CustomStlModes.GenerateFaceRelief(img, s);
            var relief = mesh.PartRanges().Single(r => r.Kind == MeshPart.CustomRelief);
            double best = double.MinValue;
            for (int i = relief.VertexStart; i < relief.VertexStart + relief.VertexCount; i++)
            {
                var v = mesh.Vertices[i];
                bool side = positiveXSide ? v.X > 10 : v.X < -10;
                if (!side) continue;
                double height = dir == FaceDirection.PosZ ? v.Z : -v.Z;
                best = Math.Max(best, height);
            }
            return best;
        }

        // +Z face viewed from above (+Z looking down, +X right): image right (white) is at +X.
        Assert.True(ReliefAtSide(FaceDirection.PosZ, true) > ReliefAtSide(FaceDirection.PosZ, false) + 1,
            "+Z: white side should be at +X");
        // −Z face viewed from below: viewer's right is −X, so the white side appears at −X — still not mirrored.
        Assert.True(ReliefAtSide(FaceDirection.NegZ, false) > ReliefAtSide(FaceDirection.NegZ, true) + 1,
            "−Z: white side should be at −X when viewed from outside");
    }

    // ------------------------------------------------------------ Prompt 3

    [Fact]
    public void Wrap_Cylinder_RadiusMonotonicWithLuminance_SeamMirror()
    {
        string path = WriteStl(CylinderSolid(20, 40, 48), "cyl.stl");
        var img = GradientX(96, 32);
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Cylindrical, WrapDepth = 4, WrapSubdivisions = 1, WrapMirrorWrap = true,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(img, s);
        double RadiusAt(double puTarget)
        {
            double best = 0;
            foreach (var v in mesh.Vertices)
            {
                if (v.Z < 15 || v.Z > 25) continue;
                double pu = Math.Atan2(v.Y, v.X) / (2 * Math.PI) + 0.5;
                if (Math.Abs(pu - puTarget) < 0.06)
                    best = Math.Max(best, Math.Sqrt(v.X * v.X + v.Y * v.Y));
            }
            return best;
        }
        double rDark = RadiusAt(0.05), rMid = RadiusAt(0.5), rBright = RadiusAt(0.95);
        Assert.True(rDark > 0 && rBright > rDark + 1, $"bright radius {rBright} should exceed dark {rDark}");
        Assert.True(rMid > rDark && rBright > rMid, "radius must vary monotonically with luminance");

        // Mirror-wrap seam: sampling just past the right edge mirrors back inside.
        float inside = img.SampleMirror(img.Width + 3.5, 10);
        float mirrored = img.Sample(img.Width - 3.5, 10);
        Assert.Equal(mirrored, inside, precision: 3);
    }

    // ------------------------------------------- wrap regression (real soporte-style mesh)

    /// <summary>Open tube: side surface only — not watertight, must be solidified.</summary>
    internal static Mesh OpenTube(int seg = 24, int rings = 6, double r = 20, double height = 40)
    {
        var m = new Mesh();
        var grid = new Vector3[rings + 1][];
        for (int j = 0; j <= rings; j++)
        {
            grid[j] = new Vector3[seg];
            for (int i = 0; i < seg; i++)
            {
                double a = 2 * Math.PI * i / seg;
                grid[j][i] = new Vector3((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a)), (float)(height * j / rings));
            }
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < seg; i++)
            {
                int n = (i + 1) % seg;
                void T(Vector3 a, Vector3 b, Vector3 c)
                {
                    int ia = Idx(m, a), ib = Idx(m, b), ic = Idx(m, c);
                    m.Indices.Add(ia); m.Indices.Add(ib); m.Indices.Add(ic);
                }
                T(grid[j][i], grid[j][n], grid[j + 1][n]);
                T(grid[j][i], grid[j + 1][n], grid[j + 1][i]);
            }
        return Finish(m);
    }

    [Fact]
    public void Wrap_OpenMesh_SolidifiesWatertight_ThicknessSet()
    {
        // Regression: Solidify looped over the live Vertices.Count/TriangleCount while
        // appending — never terminating. An open tube must come out solid and finite.
        string path = WriteStl(OpenTube(), "opentube.stl");
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Cylindrical, WrapDepth = 2, WrapSubdivisions = 1,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(GradientX(64, 64), s);
        Assert.True(MeshAnalysis.Analyse(mesh).Watertight);
        Assert.All(mesh.Thickness, t => Assert.True(t > 0.1f, "backlit thickness must be set"));
        Assert.True(mesh.Vertices.All(v => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
    }

    [Fact]
    public void Wrap_CoarseMesh_SubdividesBeyondMinimumPasses()
    {
        // Regression (276-triangle soporte): 8 segments x 1 ring, subdivisions=1 selected.
        // Extra target-driven passes must refine far beyond one level so mid-height
        // vertices exist and the gradient is resolved there, not smeared.
        string path = WriteStl(CylinderSolid(20, 40, seg: 8, rings: 1), "coarse.stl");
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Cylindrical, WrapDepth = 4, WrapSubdivisions = 1,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(GradientX(96, 48), s, triangleBudget: 100_000);
        // 32 -> ~1.8k triangles for this small synthetic image (stops when UV coverage
        // and interpolation error are acceptable); a real 2000px photo refines far more.
        Assert.True(mesh.TriangleCount > 500, $"expected heavy subdivision, got {mesh.TriangleCount}");
        Assert.True(MeshAnalysis.Analyse(mesh).Watertight, "subdivision must stay conforming/watertight");
        // Mid-height vertices must exist and show luminance-driven radius variation.
        double RadiusAt(double puTarget)
        {
            double best = 0;
            foreach (var v in mesh.Vertices)
            {
                if (Math.Abs(v.Z - 20) > 3) continue;
                double pu = Math.Atan2(v.Y, v.X) / (2 * Math.PI) + 0.5;
                if (Math.Abs(pu - puTarget) < 0.08)
                    best = Math.Max(best, Math.Sqrt(v.X * v.X + v.Y * v.Y));
            }
            return best;
        }
        Assert.True(RadiusAt(0.95) > RadiusAt(0.05) + 1,
            $"mid-height bright {RadiusAt(0.95)} vs dark {RadiusAt(0.05)}");
    }

    [Fact]
    public void Wrap_Planar_OnlyChosenSideDisplaced()
    {
        // Regression: planar wrap displaced every vertex the projection touched
        // (top rim, back, side walls) — the photo landed on the wrong side.
        // With face = +Y, the +Y side of a cylinder must move out and the -Y side
        // must stay exactly on the original radius.
        string path = WriteStl(CylinderSolid(20, 40, seg: 32, rings: 4), "side.stl");
        var white = new GrayImage(16, 16, Enumerable.Repeat(1f, 256).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Planar, CustomStlFaceDirection = FaceDirection.PosY,
            WrapDepth = 4, WrapSubdivisions = 1,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(white, s);
        double MaxRadiusNear(double angleDeg)
        {
            double target = angleDeg * Math.PI / 180;
            double best = 0;
            foreach (var v in mesh.Vertices)
            {
                if (v.Z < 15 || v.Z > 25) continue;
                double ang = Math.Atan2(v.Y, v.X);
                double d = Math.Abs(((ang - target + Math.PI * 3) % (2 * Math.PI)) - Math.PI);
                if (d < 0.2) best = Math.Max(best, Math.Sqrt(v.X * v.X + v.Y * v.Y));
            }
            return best;
        }
        Assert.True(MaxRadiusNear(90) > 21.5, $"+Y side should be displaced out, got {MaxRadiusNear(90)}");
        Assert.InRange(MaxRadiusNear(270), 19.9, 20.1);
        Assert.InRange(MaxRadiusNear(0), 19.9, 20.1);
        Assert.True(MeshAnalysis.Analyse(mesh).Watertight);
    }

    [Fact]
    public void Wrap_Planar_FitPlacement_PreservesAspect_OutsidePhotoNeutral()
    {
        // Planar wrap previously stretched the photo over the whole bbox (aspect
        // distortion) and displaced everywhere. With Fit placement on a wide photo,
        // only the centred band should be displaced; outside it must be neutral.
        string path = WriteStl(CylinderSolid(20, 40, seg: 32, rings: 4), "fit.stl");
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Planar, CustomStlFaceDirection = FaceDirection.PosY,
            CustomStlPhotoPlacement = PhotoPlacement.Fit,
            WrapDepth = 4, WrapSubdivisions = 1,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(GradientX(64, 16), s);
        double MaxRadiusNear(double angleDeg, double zTarget, double tol = 2)
        {
            double target = angleDeg * Math.PI / 180;
            double best = 0;
            foreach (var v in mesh.Vertices)
            {
                if (Math.Abs(v.Z - zTarget) > tol) continue;
                double ang = Math.Atan2(v.Y, v.X);
                double d = Math.Abs(((ang - target + Math.PI * 3) % (2 * Math.PI)) - Math.PI);
                if (d < 0.15) best = Math.Max(best, Math.Sqrt(v.X * v.X + v.Y * v.Y));
            }
            return best;
        }
        // Inside the fitted photo band (z=20), bright side (pu~0.87) pushed out.
        Assert.True(MaxRadiusNear(135, 20) > 21, $"inside band radius {MaxRadiusNear(135, 20)}");
        // Outside the band (base ring z=0): neutral, original radius.
        Assert.InRange(MaxRadiusNear(135, 0), 19.9, 20.1);
        // At the band edge (z=15, just outside/inside the fitted photo): feathered
        // flush — radius must stay well below the fully-displaced centre value.
        Assert.True(MaxRadiusNear(135, 15, 0.6) < 20.5,
            $"band-edge radius should taper flush, got {MaxRadiusNear(135, 15, 0.6)}");
    }

    [Fact]
    public void BacklitPreview_CustomReliefPartsRenderBright()
    {
        // Regression: CustomBody/CustomRelief had no backlit vertex colour (rendered
        // black), unlike built-in Lithophane/Stand parts.
        string path = WriteStl(OvalExtrusion(), "ovalbacklit.stl");
        var white = new GrayImage(20, 20, Enumerable.Repeat(1f, 400).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.FaceRelief, CustomStlPath = path,
            CustomStlFaceDirection = FaceDirection.NegY,
            CustomStlRaiseDepth = 5, CustomStlEmbedDepth = 0.2, CustomStlInset = 1,
        };
        var (mesh, _) = CustomStlModes.GenerateFaceRelief(white, s);
        var cam = new OrbitCamera();
        cam.Frame(mesh);
        cam.Yaw = 0; cam.Pitch = 0.05f;
        var pixels = new int[300 * 300];
        new SoftwareRenderer().Render(mesh, cam, 300, 300, backlit: true, LightSimulation.Default, pixels);
        int bright = 0;
        foreach (int p in pixels)
        {
            int lum = (((p >> 16) & 255) + ((p >> 8) & 255) + (p & 255)) / 3;
            if (lum > 80) bright++;
        }
        Assert.True(bright > 2000, $"backlit relief should glow like built-ins, bright pixels={bright}");
    }

    [Fact]
    public void FaceRelief_ScaleToFit_LongestSideEqualsMaxSize()
    {
        // Regression: ScaleToFit was only honoured in silhouette mode; face relief
        // exported at source size regardless of MaxSize.
        string path = WriteStl(OvalExtrusion(), "ovalfit.stl");
        var white = new GrayImage(20, 20, Enumerable.Repeat(1f, 400).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.FaceRelief, CustomStlPath = path,
            CustomStlFaceDirection = FaceDirection.PosZ,
            CustomStlRaiseDepth = 5, CustomStlEmbedDepth = 0.2, CustomStlInset = 1,
            CustomStlScaleToFit = true, MaxSize = 100,
        };
        var (mesh, _) = CustomStlModes.GenerateFaceRelief(white, s);
        var (min, max) = mesh.Bounds();
        // Source longest side X=50 -> scaled to 100; Z: 16*2 + raise 5 = 37.
        Assert.InRange(max.X - min.X, 99, 101);
        Assert.InRange(max.Z - min.Z, 35, 39);
    }

    [Fact]
    public void Wrap_ScaleToFit_LongestSideEqualsMaxSize()
    {
        string path = WriteStl(CylinderSolid(20, 40, seg: 24, rings: 4), "wrapfit.stl");
        var s = BaseSettings() with
        {
            Shape = ShapeType.WrapDisplacement, CustomStlPath = path,
            WrapUv = WrapUvMapping.Cylindrical, WrapDepth = 0.5, WrapSubdivisions = 1,
            CustomStlScaleToFit = true, MaxSize = 80,
        };
        var (mesh, _, _) = CustomStlModes.GenerateWrap(GradientX(32, 32), s, triangleBudget: 200_000);
        var (min, max) = mesh.Bounds();
        Assert.InRange(max.Z - min.Z, 79, 81);
        Assert.InRange(max.X - min.X, 79, 81);
    }

    [Fact]
    public void ImportMultiple_CombinesParts_PreservingPositions()
    {
        var a = Frustum(20, 10, 40);
        var b = Frustum(10, 5, 20);
        b.Translate(new Vector3(100, 0, 0));
        string pa = WriteStl(a, "partA.stl");
        string pb = WriteStl(b, "partB.stl");
        var (mesh, report) = MeshImporter.ImportMultiple(new[] { pa, pb }, 1);
        Assert.True(report.Success, report.Error);
        Assert.Equal(a.TriangleCount + b.TriangleCount, mesh.TriangleCount);
        var (min, max) = mesh.Bounds();
        // Union bounds: A spans x[-20,20], B x[90,110] -> width 130.
        Assert.InRange(max.X - min.X, 129, 131);
        Assert.True(report.Watertight);
        Assert.Equal(report.Bounds.MaxX, max.X, precision: 2);
    }

    [Fact]
    public void Project_RoundTrip_MultiPartPaths()
    {
        var project = new LithophaneProject
        {
            Settings = new LithophaneSettings
            {
                Shape = ShapeType.FaceRelief,
                CustomStlPath = @"C:\parts\a.stl",
                CustomStlPaths = new List<string> { @"C:\parts\a.stl", @"C:\parts\b.stl", @"C:\parts\c.stl" },
            },
        };
        string path = Path.Combine(_dir, "multi.lipo");
        project.Save(path);
        var loaded = LithophaneProject.Load(path);
        Assert.Equal(3, loaded.Settings.CustomStlPaths.Count);
        Assert.Equal(@"C:\parts\b.stl", loaded.Settings.CustomStlPaths[1]);
        Assert.Equal(3, MeshImporter.EffectivePaths(loaded.Settings).Count);
    }

    [Fact]
    public void FaceRelief_MultiPart_ShellOnlyOverParts_NotAcrossGap()
    {
        var a = Frustum(20, 10, 40);
        var b = Frustum(10, 5, 20);
        b.Translate(new Vector3(100, 0, 0));
        string pa = WriteStl(a, "gapA.stl");
        string pb = WriteStl(b, "gapB.stl");
        var white = new GrayImage(20, 20, Enumerable.Repeat(1f, 400).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.FaceRelief,
            CustomStlPath = pa,
            CustomStlPaths = new List<string> { pa, pb },
            CustomStlFaceDirection = FaceDirection.PosZ,
            CustomStlRaiseDepth = 3, CustomStlEmbedDepth = 0.2, CustomStlInset = 1,
        };
        var (mesh, _) = CustomStlModes.GenerateFaceRelief(white, s);
        var relief = mesh.PartRanges().Single(r => r.Kind == MeshPart.CustomRelief);
        bool overA = false, overB = false, inGap = false;
        for (int i = relief.VertexStart; i < relief.VertexStart + relief.VertexCount; i++)
        {
            var v = mesh.Vertices[i];
            if (Math.Abs(v.X) < 15) overA = true;
            if (Math.Abs(v.X - 100) < 8) overB = true;
            if (v.X > 30 && v.X < 80) inGap = true;
        }
        Assert.True(overA && overB);
        Assert.False(inGap, "relief shell must not bridge the gap between parts");
    }

    [Fact]
    public void FaceRelief_ShellTaperAtBoundary_NoThickFrame()
    {
        // Regression: relief ended in a vertical cliff at the shell boundary
        // (a thick rectangular frame around the photo). With Stretch placement the
        // photo fills the shell, so any remaining drop at the edge is the taper.
        string path = WriteStl(OvalExtrusion(), "ovaltaper.stl");
        var white = new GrayImage(20, 20, Enumerable.Repeat(1f, 400).ToArray());
        var s = BaseSettings() with
        {
            Shape = ShapeType.FaceRelief, CustomStlPath = path,
            CustomStlFaceDirection = FaceDirection.PosZ,
            CustomStlRaiseDepth = 5, CustomStlEmbedDepth = 0.2, CustomStlInset = 1,
            CustomStlPhotoPlacement = PhotoPlacement.Stretch,
        };
        var (mesh, _) = CustomStlModes.GenerateFaceRelief(white, s);
        var relief = mesh.PartRanges().Single(r => r.Kind == MeshPart.CustomRelief);
        double centreMaxZ = double.MinValue, edgeMaxZ = double.MinValue;
        for (int i = relief.VertexStart; i < relief.VertexStart + relief.VertexCount; i++)
        {
            var v = mesh.Vertices[i];
            if (Math.Abs(v.X) < 5) centreMaxZ = Math.Max(centreMaxZ, v.Z);
            if (Math.Abs(v.X) > 23) edgeMaxZ = Math.Max(edgeMaxZ, v.Z);
        }
        // Centre reaches body top (8) + raise (5) = 13; edge verts taper well below that.
        Assert.InRange(centreMaxZ, 12.5, 13.5);
        Assert.True(edgeMaxZ < 7, $"edge should taper, got maxZ={edgeMaxZ}");
    }

    // ------------------------------------------------------------ Prompt 4

    [Fact]
    public void StlReader_Ascii_And_InsideOut_And_Truncated()
    {
        // ASCII cone-ish tetra
        string ascii = Path.Combine(_dir, "a.stl");
        File.WriteAllText(ascii, """
            solid t
              facet normal 0 0 1
                outer loop
                  vertex 0 0 0
                  vertex 10 0 0
                  vertex 10 10 10
                endloop
              endfacet
            endsolid t
            """);
        var r1 = StlReader.ReadFile(ascii);
        Assert.True(r1.Success, r1.ErrorMessage);
        Assert.Equal(1, r1.Mesh.TriangleCount);
        Assert.InRange(r1.Bounds.MaxX, 9.9, 10.1);

        // Inside-out frustum (flip every winding before writing)
        var m = Frustum();
        m.FlipWinding();
        string p2 = WriteStl(m, "insideout.stl");
        var r2 = StlReader.ReadFile(p2);
        Assert.True(r2.Success);
        Assert.True(r2.Mesh.SignedVolume() > 0, "reader must fix global orientation");
        Assert.True(r2.Watertight);

        // Truncated binary
        string p3 = WriteStl(Frustum(seg: 12), "norm.stl");
        byte[] bytes = File.ReadAllBytes(p3);
        string trunc = Path.Combine(_dir, "trunc.stl");
        File.WriteAllBytes(trunc, bytes[..(bytes.Length / 2)]);
        var r3 = StlReader.ReadFile(trunc);
        Assert.False(r3.Success);
        Assert.Contains("truncated", r3.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        // Garbage never crashes
        var r4 = StlReader.Read(new byte[] { 1, 2, 3 });
        Assert.False(r4.Success);
    }
}
