using System.Text.Json.Serialization;

namespace LithophaneGUI.Core;

public enum ShapeType
{
    Flat,
    OuterCurve,
    InnerCurve,
    Cylinder,
    Heart,
    Dome,
    CustomStl,
    FaceRelief,
    WrapDisplacement,
}

/// <summary>UV mapping used by wrap-displacement mode (Prompt 3).</summary>
public enum WrapUvMapping
{
    Cylindrical,
    Spherical,
    Planar,
    /// <summary>Use embedded UVs if present; STL has none, so this falls back to planar (with a warning).</summary>
    ExistingOrPlanar,
}

/// <summary>How transparent pixels are treated (Prompt 6).</summary>
public enum AlphaMode
{
    /// <summary>Blend onto white (legacy behaviour).</summary>
    BlendWhite,
    /// <summary>Transparent = flat / brightest (minimum thickness, no relief).</summary>
    TransparentFlat,
    /// <summary>Transparent = full thickness (maximum relief/thickness).</summary>
    TransparentFull,
}

/// <summary>Colour-to-luminance weights (Prompt 6).</summary>
public enum LuminanceMode
{
    /// <summary>Rec.709 perceptual: 0.2126R + 0.7152G + 0.0722B.</summary>
    Perceptual,
    /// <summary>Simple average: (R+G+B)/3.</summary>
    Average,
    /// <summary>Rec.601: 0.299R + 0.587G + 0.114B (legacy).</summary>
    Rec601,
}

/// <summary>
/// Direction of the face on which the relief is projected.
/// </summary>
public enum FaceDirection
{
    /// <summary>Positive X axis.</summary>
    PosX,
    /// <summary>Negative X axis.</summary>
    NegX,
    /// <summary>Positive Y axis.</summary>
    PosY,
    /// <summary>Negative Y axis.</summary>
    NegY,
    /// <summary>Positive Z axis.</summary>
    PosZ,
    /// <summary>Negative Z axis.</summary>
    NegZ,
}

/// <summary>
/// How the photo should be placed within the face area.
/// </summary>
public enum PhotoPlacement
{
    /// <summary>Scale the photo to fit entirely inside the face area.</summary>
    Fit,
    /// <summary>Scale the photo to fill the face area (cropping if needed).</summary>
    Fill,
    /// <summary>Stretch the photo to exactly cover the face area.</summary>
    Stretch,
}

/// <summary>
/// Controls whether the relief is raised (bright = up) or inverted (bright = down).
/// </summary>
public enum ReliefInversion
{
    /// <summary>Bright parts are raised.</summary>
    Normal,
    /// <summary>Bright parts are recessed (inverted).</summary>
    Inverted,
}

/// <summary>
/// Axis about which the custom STL is revolved for silhouette mode.
/// </summary>
public enum CustomStlAxis
{
    X,
    Y,
    Z,
}

/// <summary>
/// Vertical placement mode for the photo on a custom‑STL lithophane.
/// </summary>
public enum CustomStlVerticalPlacement
{
    /// <summary>Scale the photo to fit entirely inside the model bounds.</summary>
    Fit,
    /// <summary>Scale the photo to fill the model bounds (cropping if needed).</summary>
    Fill,
    /// <summary>Center the photo; shift is applied on top of the centering.</summary>
    Center,
}

public enum LightSupportType
{
    None,
    LedStrip,
    Lamp,
}

public enum ExportLayout
{
    /// <summary>Lithophane and light support in separate files.</summary>
    SeparateFiles,
    /// <summary>One file with both parts next to each other on the print bed.</summary>
    SideBySide,
    /// <summary>One file with the lithophane standing in the support (printed as one piece).</summary>
    Assembled,
}

public enum ExportFormat
{
    /// <summary>Binary STL: one undivided object per file.</summary>
    Stl,
    /// <summary>3MF: lithophane, base and stand stay separate parts, each with its own slicer settings.</summary>
    ThreeMf,
}

public sealed record LithophaneSettings
{
    // Image settings
    public bool Negative { get; init; }
    public bool MirrorX { get; init; }
    public bool FlipY { get; init; }
    public int RepeatX { get; init; } = 1;
    public int RepeatY { get; init; } = 1;
    public double Gamma { get; init; } = 1.0;
    // Image pipeline (Prompt 6) — all opt-in / neutral by default.
    public LuminanceMode LuminanceMode { get; init; } = LuminanceMode.Rec601;
    public AlphaMode AlphaMode { get; init; } = AlphaMode.BlendWhite;
    public bool AutoContrast { get; init; }
    public double LevelsBlack { get; init; }
    public double LevelsWhite { get; init; } = 1;
    public double SharpenAmount { get; init; }
    public bool Dither { get; init; }
    /// <summary>Manual crop rectangle as fractions of the image (0..1). Disabled unless CropEnabled.</summary>
    public bool CropEnabled { get; init; }
    public double CropX { get; init; }
    public double CropY { get; init; }
    public double CropW { get; init; } = 1;
    public double CropH { get; init; } = 1;
    /// <summary>Focal point (0..1) used by Fill placement so cropping keeps the subject.</summary>
    public double FocalX { get; init; } = 0.5;
    public double FocalY { get; init; } = 0.5;
    /// <summary>Straighten rotation in degrees (-45..45), applied before sampling.</summary>
    public double ImageRotationDegrees { get; init; }
    public double Contrast { get; init; } = 1;
    public double Brightness { get; init; }

    // Model settings
    public ShapeType Shape { get; init; } = ShapeType.Flat;
    /// <summary>
    /// Path to a custom STL file (binary or ASCII). Used when Shape = ShapeType.CustomStl.
    /// </summary>
    public string CustomStlPath { get; init; } = "";
    /// <summary>
    /// Multiple STL parts forming one printed object (e.g. soporte superior + inferior +
    /// luz panel). When non-empty this takes precedence over <see cref="CustomStlPath"/>;
    /// parts keep their relative positions and share one scale-to-fit factor.
    /// </summary>
    public List<string> CustomStlPaths { get; init; } = new();
    /// <summary>
    /// Axis about which the STL is revolved for silhouette mode (X/Y/Z).
    /// </summary>
    public CustomStlAxis CustomStlAxis { get; init; } = CustomStlAxis.Z;
    /// <summary>
    /// Scale factor applied to the STL units (mm). Default 1.0 assumes STL is already in mm.
    /// </summary>
    public double CustomStlScale { get; init; } = 1.0;
    /// <summary>
    /// Vertical placement of the photo: Fit, Fill, or Center. See CustomStlVerticalPlacement.
    /// </summary>
    public CustomStlVerticalPlacement CustomStlVerticalPlacement { get; init; } = CustomStlVerticalPlacement.Fit;
    /// <summary>
    /// Top margin thickness in mm, held at full thickness even when the image is bright.
    /// </summary>
    public double CustomStlMarginTop { get; init; } = 3;
    /// <summary>
    /// Bottom margin thickness in mm, held at full thickness even when the image is bright.
    /// </summary>
    public double CustomStlMarginBottom { get; init; } = 3;
    /// <summary>
    /// When enabled, cone/flare compensation adjusts the radial thickness so that photo
    /// features keep their physical width as the radius changes (useful for vases/cones).
    /// </summary>
    public bool CustomStlConeFlareCompensation { get; init; } = false;
    /// <summary>
    /// Face direction on which the relief is projected for FaceRelief mode.
    /// </summary>
    public FaceDirection CustomStlFaceDirection { get; init; } = FaceDirection.PosZ;
    /// <summary>
    /// Depth of the relief raise in mm. Positive raises bright areas (or inverted if selected).
    /// </summary>
    public double CustomStlRaiseDepth { get; init; } = 2.5;
    /// <summary>
    /// Inversion control for the relief: Normal = bright raised, Inverted = bright recessed.
    /// </summary>
    public ReliefInversion CustomStlReliefInversion { get; init; } = ReliefInversion.Normal;
    /// <summary>
    /// Embedding depth (mm) so the relief shell unions cleanly with the body.
    /// </summary>
    public double CustomStlEmbedDepth { get; init; } = 0.2;
    /// <summary>
    /// Photo placement mode within the face area.
    /// </summary>
    public PhotoPlacement CustomStlPhotoPlacement { get; init; } = PhotoPlacement.Fit;
    /// <summary>
    /// Scale percent of the photo relative to the face area (100 = full size).
    /// </summary>
    public double CustomStlScalePercent { get; init; } = 100;
    /// <summary>
    /// Offset X in mm applied after scaling/rotation.
    /// </summary>
    public double CustomStlOffsetX { get; init; } = 0;
    /// <summary>
    /// Offset Y in mm applied after scaling/rotation.
    /// </summary>
    public double CustomStlOffsetY { get; init; } = 0;
    /// <summary>
    /// Rotation angle in degrees applied to the photo.
    /// </summary>
    public double CustomStlRotation { get; init; } = 0;
    /// <summary>
    /// Mirror the photo horizontally (useful for correcting reading direction when viewed from the selected face).
    /// </summary>
    public bool CustomStlMirror { get; init; } = false;
    /// <summary>Inset of the relief from the silhouette edge, in mm (FaceRelief).</summary>
    public double CustomStlInset { get; init; } = 1;
    /// <summary>Vertical shift of the photo in mm (silhouette mode, applied after Fit/Fill/Center).</summary>
    public double CustomStlVerticalShift { get; init; }
    /// <summary>Scale the imported STL so its longest side equals MaxSize; otherwise keep original mm × CustomStlScale.</summary>
    public bool CustomStlScaleToFit { get; init; }
    /// <summary>Embed the STL bytes in the .lipo project so it round-trips without the source file.</summary>
    public bool CustomStlEmbedInProject { get; init; } = true;
    // Wrap displacement (Prompt 3)
    public WrapUvMapping WrapUv { get; init; } = WrapUvMapping.Cylindrical;
    public double WrapDepth { get; init; } = 1.5;
    public int WrapSmoothingPasses { get; init; }
    public int WrapSubdivisions { get; init; } = 2;
    public double WrapCreaseAngle { get; init; } = 45;
    public bool WrapMirrorWrap { get; init; } = true;
    public bool WrapInvert { get; init; }
    /// <summary>Wall thickness used when solidifying an open wrap source (Prompt 3).</summary>
    public double WrapWallThickness { get; init; } = 1.2;
    // Printability / performance (Prompts 7–8)
    public double NozzleSize { get; init; } = 0.4;
    public string PrinterPreset { get; init; } = "";
    public bool AdaptiveResolution { get; init; }
    public bool SimplifyMesh { get; init; }
    public double SimplifyMaxErrorMm { get; init; } = 0.05;
    public bool AutoRepairOnImport { get; init; } = true;
    /// <summary>Longest side of the image area in mm (unrolled length for curved shapes).</summary>
    public double MaxSize { get; init; } = 100;
    /// <summary>Thickness of the darkest areas and of the border, in mm.</summary>
    public double Thickness { get; init; } = 3;
    /// <summary>Thickness of the brightest areas, in mm.</summary>
    public double MinThickness { get; init; } = 0.8;
    public double Border { get; init; } = 3;
    /// <summary>Mesh points per mm.</summary>
    public double Resolution { get; init; } = 5;
    /// <summary>Arc angle in degrees for the curved shapes.</summary>
    public double CurveAngle { get; init; } = 120;
    /// <summary>Depth of the stand under the model in mm (0 = no stand).</summary>
    public double StandDepth { get; init; }
    public double StandHeight { get; init; } = 3;

    // Light support (base that holds the lithophane and the light source)
    public LightSupportType LightSupport { get; init; } = LightSupportType.None;
    public double SupportHeight { get; init; } = 20;
    public double SlotDepth { get; init; } = 4;
    /// <summary>Gap on each side of the lithophane inside the slot, in mm.</summary>
    public double SlotClearance { get; init; } = 0.3;
    public double SupportWall { get; init; } = 2;
    /// <summary>Minimum front-to-back depth of the base for flat and curved lithophanes.</summary>
    public double SupportMinDepth { get; init; } = 30;
    public double LedChannelWidth { get; init; } = 12;
    public double LedChannelDepth { get; init; } = 6;
    public double LampDiameter { get; init; } = 40;
    public double LampDepth { get; init; } = 12;
    public bool LampThroughHole { get; init; }
    public double CableDiameter { get; init; } = 6;
    /// <summary>
    /// How much of the inside of the base is material, in percent. Below 100 the exported base is
    /// hollowed out with a lattice, so it stays light even when sliced at 100 % infill.
    /// </summary>
    public double SupportFill { get; init; } = 100;

    [JsonIgnore] public bool IsClosed => Shape is ShapeType.Cylinder or ShapeType.Heart or ShapeType.Dome or ShapeType.CustomStl;
    [JsonIgnore] public bool IsCustomStlMode => Shape is ShapeType.CustomStl or ShapeType.FaceRelief or ShapeType.WrapDisplacement;
    [JsonIgnore] public bool HasLightSupport => LightSupport != LightSupportType.None && !IsCustomStlMode;
    [JsonIgnore] public bool SupportsStand => Shape != ShapeType.Dome && !HasLightSupport && !IsCustomStlMode;
}
