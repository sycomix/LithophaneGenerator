using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LithophaneGUI.Core;
using LithophaneGUI.Localization;
using LithophaneGUI.Rendering;

namespace LithophaneGUI;

public partial class MainWindow : Window
{
    /// <summary>Node budget for the interactive preview; exports always use the full resolution.</summary>
    private const int PreviewMaxNodes = 150_000;
    private const int PreviewSupportCells = 500_000;

    private static readonly string[] ImageExtensions =
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".wbmp", ".heic", ".heif", ".avif" };

    private readonly ObservableCollection<ImageItem> _images = new();
    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _previewCts;
    private bool _resetCameraOnNextPreview = true;
    private bool _busy;
    /// <summary>Parts of the current preview, kept so the light can be shown/hidden without regenerating.</summary>
    private ModelParts? _previewParts;
    private GrayImage? _previewImage;
    private LithophaneSettings? _previewSettings;
    private bool _syncingColors;
    /// <summary>Set while the UI is being re-labelled after a language change, so handlers stay quiet.</summary>
    private bool _relocalizing;
    private string _statusKey = "Preview.Hint";
    private object[] _statusArgs = Array.Empty<object>();

    private readonly string[] _startupArgs;
    private string? _projectPath;
    private bool _dirty;
    private bool _loadingProject;
    private string _customStlPath = "";
    private List<string> _customStlPaths = new();
    private CancellationTokenSource? _exportCts;
    private bool _syncingPlacement;

    public MainWindow() : this(Array.Empty<string>())
    {
    }

    public MainWindow(string[] args)
    {
        _startupArgs = args;
        InitializeComponent();
        ImageList.ItemsSource = _images;

        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        UpdateShapeDependentControls();
        Opened += OnOpened;
        Closing += OnClosing;

        LanguageCombo.ItemsSource = Loc.Languages;
        LanguageCombo.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LanguageInfo.NativeName));
        Loc.Current.LanguageChanged += (_, _) => ApplyLanguage();
        ApplyLanguage();
        if (PlacementView != null)
            PlacementView.PlacementChanged += (ox, oy, pct, rot) =>
            {
                if (_syncingPlacement) return;
                _syncingPlacement = true;
                try
                {
                    CustomOffsetXBox.Value = (decimal)ox;
                    CustomOffsetYBox.Value = (decimal)oy;
                    CustomScalePctBox.Value = (decimal)pct;
                    CustomRotationBox.Value = (decimal)rot;
                }
                finally { _syncingPlacement = false; }
                MarkDirty();
                SchedulePreview();
            };
        if (Preview != null)
            Preview.FacePicked += OnPreviewFacePicked;
    }

    // ---------------------------------------------------------------- language

    /// <summary>Re-labels everything that is not bound in XAML after the language changed.</summary>
    private void ApplyLanguage()
    {
        _relocalizing = true;
        try
        {
            FlowDirection = Loc.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            LanguageCombo.SelectedIndex = Loc.Languages.ToList().FindIndex(l => l.Code == Loc.Current.Language);
            // A closed ComboBox keeps the text it copied when the item was selected; re-select to refresh it.
            foreach (var combo in new[] { FormatCombo, LayoutCombo, ShapeCombo, LightCombo, LampPresetCombo, LightPresetCombo, FilamentPresetCombo })
            {
                int i = combo.SelectedIndex;
                combo.SelectedIndex = -1;
                combo.SelectedIndex = i;
            }
            foreach (var item in _images) item.RefreshTexts();
            if (PowerText != null) PowerText.Text = Loc.Get("Preview.Percent", PowerSlider.Value * 100);
            UpdateTitle();
            RefreshInfoText();
            SetStatus(_statusKey, _statusArgs);
        }
        finally
        {
            _relocalizing = false;
        }
    }

    private void OnLanguageSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_relocalizing || LanguageCombo.SelectedItem is not LanguageInfo info) return;
        Loc.Current.Override = info.Code;
    }

    private ImageItem? SelectedItem => ImageList?.SelectedItem as ImageItem;

    // ---------------------------------------------------------------- settings

    private LithophaneSettings ReadSettings()
    {
        static double V(NumericUpDown box, double fallback) => box.Value is { } v ? (double)v : fallback;

        return new LithophaneSettings
        {
            Negative = NegativeRadio.IsChecked == true,
            MirrorX = MirrorCheck.IsChecked == true,
            FlipY = FlipCheck.IsChecked == true,
            RepeatX = (int)V(RepeatXBox, 1),
            RepeatY = (int)V(RepeatYBox, 1),
            Gamma = V(GammaBox, 1),
            Shape = (ShapeType)Math.Max(0, ShapeCombo.SelectedIndex),
            MaxSize = V(SizeBox, 100),
            Thickness = V(ThicknessBox, 3),
            MinThickness = V(MinThicknessBox, 0.8),
            Border = V(BorderBox, 3),
            Resolution = V(ResolutionBox, 5),
            CurveAngle = V(CurveBox, 120),
            StandDepth = V(StandDepthBox, 0),
            StandHeight = V(StandHeightBox, 3),
            LightSupport = (LightSupportType)Math.Max(0, LightCombo.SelectedIndex),
            SupportHeight = V(SupportHeightBox, 20),
            SlotDepth = V(SlotDepthBox, 4),
            SlotClearance = V(ClearanceBox, 0.3),
            SupportWall = V(SupportWallBox, 2),
            SupportMinDepth = V(MinDepthBox, 30),
            CableDiameter = V(CableBox, 6),
            SupportFill = V(SupportFillBox, 100),
            LedChannelWidth = V(LedWidthBox, 12),
            LedChannelDepth = V(LedDepthBox, 6),
            LampDiameter = V(LampDiameterBox, 40),
            LampDepth = V(LampDepthBox, 12),
            LampThroughHole = ThroughCheck.IsChecked == true,
            CustomStlPath = _customStlPath,
            CustomStlPaths = new List<string>(_customStlPaths),
            CustomStlAxis = (CustomStlAxis)Math.Max(0, CustomAxisCombo.SelectedIndex),
            CustomStlScale = V(CustomScaleBox, 1),
            CustomStlVerticalPlacement = (CustomStlVerticalPlacement)Math.Max(0, CustomVertCombo.SelectedIndex),
            CustomStlMarginTop = V(CustomMarginTopBox, 3),
            CustomStlMarginBottom = V(CustomMarginBottomBox, 3),
            CustomStlVerticalShift = V(CustomVertShiftBox, 0),
            CustomStlScaleToFit = CustomScaleToFitCheck.IsChecked == true,
            CustomStlConeFlareCompensation = CustomConeCheck.IsChecked == true,
            CustomStlFaceDirection = (FaceDirection)Math.Max(0, CustomFaceCombo.SelectedIndex),
            CustomStlRaiseDepth = V(CustomRaiseBox, 5),
            CustomStlEmbedDepth = V(CustomEmbedBox, 0.2),
            CustomStlReliefInversion = CustomInvertCheck.IsChecked == true ? ReliefInversion.Inverted : ReliefInversion.Normal,
            CustomStlPhotoPlacement = (PhotoPlacement)Math.Max(0, CustomPhotoCombo.SelectedIndex),
            CustomStlScalePercent = V(CustomScalePctBox, 100),
            CustomStlOffsetX = V(CustomOffsetXBox, 0),
            CustomStlOffsetY = V(CustomOffsetYBox, 0),
            CustomStlRotation = V(CustomRotationBox, 0),
            CustomStlMirror = CustomMirrorCheck.IsChecked == true,
            CustomStlInset = V(CustomInsetBox, 1),
            CustomStlEmbedInProject = CustomEmbedCheck.IsChecked == true,
            WrapUv = (WrapUvMapping)Math.Max(0, WrapUvCombo.SelectedIndex),
            WrapDepth = V(WrapDepthBox, 1.5),
            WrapSmoothingPasses = (int)V(WrapSmoothBox, 0),
            WrapSubdivisions = (int)V(WrapSubdivBox, 1),
            WrapCreaseAngle = V(WrapCreaseBox, 45),
            WrapMirrorWrap = WrapMirrorCheck.IsChecked == true,
            WrapInvert = WrapInvertCheck.IsChecked == true,
            WrapWallThickness = V(WrapWallBox, 1.2),
            LuminanceMode = (LuminanceMode)Math.Max(0, LuminanceCombo.SelectedIndex),
            AlphaMode = (AlphaMode)Math.Max(0, AlphaCombo.SelectedIndex),
            AutoContrast = AutoContrastCheck.IsChecked == true,
            SharpenAmount = V(SharpenBox, 0),
            Dither = DitherCheck.IsChecked == true,
            CropEnabled = CropCheck.IsChecked == true,
            ImageRotationDegrees = V(ImgRotationBox, 0),
            Contrast = V(ContrastBox, 1),
            Brightness = V(BrightnessBox, 0),
            FocalX = V(FocalXBox, 0.5),
            FocalY = V(FocalYBox, 0.5),
            NozzleSize = V(NozzleBox, 0.4),
            PrinterPreset = PrinterPresets.All.ElementAtOrDefault(Math.Max(0, PrinterPresetCombo.SelectedIndex))?.Name ?? "",
        };
    }

    private void ApplySettings(LithophaneSettings s)
    {
        NegativeRadio.IsChecked = s.Negative;
        PositiveRadio.IsChecked = !s.Negative;
        MirrorCheck.IsChecked = s.MirrorX;
        FlipCheck.IsChecked = s.FlipY;
        RepeatXBox.Value = s.RepeatX;
        RepeatYBox.Value = s.RepeatY;
        GammaBox.Value = (decimal)s.Gamma;
        ShapeCombo.SelectedIndex = (int)s.Shape;
        SizeBox.Value = (decimal)s.MaxSize;
        ThicknessBox.Value = (decimal)s.Thickness;
        MinThicknessBox.Value = (decimal)s.MinThickness;
        BorderBox.Value = (decimal)s.Border;
        ResolutionBox.Value = (decimal)s.Resolution;
        CurveBox.Value = (decimal)s.CurveAngle;
        StandDepthBox.Value = (decimal)s.StandDepth;
        StandHeightBox.Value = (decimal)s.StandHeight;
        LightCombo.SelectedIndex = (int)s.LightSupport;
        SupportHeightBox.Value = (decimal)s.SupportHeight;
        SlotDepthBox.Value = (decimal)s.SlotDepth;
        ClearanceBox.Value = (decimal)s.SlotClearance;
        SupportWallBox.Value = (decimal)s.SupportWall;
        MinDepthBox.Value = (decimal)s.SupportMinDepth;
        CableBox.Value = (decimal)s.CableDiameter;
        SupportFillBox.Value = (decimal)Math.Clamp(s.SupportFill, 10, 100);
        LedWidthBox.Value = (decimal)s.LedChannelWidth;
        LedDepthBox.Value = (decimal)s.LedChannelDepth;
        LampDiameterBox.Value = (decimal)s.LampDiameter;
        LampDepthBox.Value = (decimal)s.LampDepth;
        ThroughCheck.IsChecked = s.LampThroughHole;
        _customStlPaths = s.CustomStlPaths is { Count: > 0 } ? new List<string>(s.CustomStlPaths)
            : (!string.IsNullOrEmpty(s.CustomStlPath) ? new List<string> { s.CustomStlPath } : new List<string>());
        _customStlPath = _customStlPaths.FirstOrDefault() ?? "";
        CustomStlPathText.Text = _customStlPaths.Count == 0 ? Loc.Get("Custom.NoStl")
            : string.Join("\n", _customStlPaths.Select(Path.GetFileName));
        CustomAxisCombo.SelectedIndex = Math.Clamp((int)s.CustomStlAxis, 0, 2);
        CustomScaleBox.Value = (decimal)s.CustomStlScale;
        CustomVertCombo.SelectedIndex = Math.Clamp((int)s.CustomStlVerticalPlacement, 0, 2);
        CustomMarginTopBox.Value = (decimal)s.CustomStlMarginTop;
        CustomMarginBottomBox.Value = (decimal)s.CustomStlMarginBottom;
        CustomVertShiftBox.Value = (decimal)s.CustomStlVerticalShift;
        CustomScaleToFitCheck.IsChecked = s.CustomStlScaleToFit;
        CustomConeCheck.IsChecked = s.CustomStlConeFlareCompensation;
        CustomFaceCombo.SelectedIndex = Math.Clamp((int)s.CustomStlFaceDirection, 0, 5);
        CustomRaiseBox.Value = (decimal)s.CustomStlRaiseDepth;
        CustomEmbedBox.Value = (decimal)s.CustomStlEmbedDepth;
        CustomInvertCheck.IsChecked = s.CustomStlReliefInversion == ReliefInversion.Inverted;
        CustomPhotoCombo.SelectedIndex = Math.Clamp((int)s.CustomStlPhotoPlacement, 0, 2);
        CustomScalePctBox.Value = (decimal)s.CustomStlScalePercent;
        CustomOffsetXBox.Value = (decimal)s.CustomStlOffsetX;
        CustomOffsetYBox.Value = (decimal)s.CustomStlOffsetY;
        CustomRotationBox.Value = (decimal)s.CustomStlRotation;
        CustomMirrorCheck.IsChecked = s.CustomStlMirror;
        CustomInsetBox.Value = (decimal)s.CustomStlInset;
        CustomEmbedCheck.IsChecked = s.CustomStlEmbedInProject;
        WrapUvCombo.SelectedIndex = Math.Clamp((int)s.WrapUv, 0, 3);
        WrapDepthBox.Value = (decimal)s.WrapDepth;
        WrapSmoothBox.Value = (decimal)s.WrapSmoothingPasses;
        WrapSubdivBox.Value = (decimal)s.WrapSubdivisions;
        WrapCreaseBox.Value = (decimal)s.WrapCreaseAngle;
        WrapMirrorCheck.IsChecked = s.WrapMirrorWrap;
        WrapInvertCheck.IsChecked = s.WrapInvert;
        WrapWallBox.Value = (decimal)s.WrapWallThickness;
        LuminanceCombo.SelectedIndex = Math.Clamp((int)s.LuminanceMode, 0, 2);
        AlphaCombo.SelectedIndex = Math.Clamp((int)s.AlphaMode, 0, 2);
        AutoContrastCheck.IsChecked = s.AutoContrast;
        SharpenBox.Value = (decimal)s.SharpenAmount;
        DitherCheck.IsChecked = s.Dither;
        CropCheck.IsChecked = s.CropEnabled;
        ImgRotationBox.Value = (decimal)s.ImageRotationDegrees;
        ContrastBox.Value = (decimal)s.Contrast;
        BrightnessBox.Value = (decimal)s.Brightness;
        FocalXBox.Value = (decimal)s.FocalX;
        FocalYBox.Value = (decimal)s.FocalY;
        NozzleBox.Value = (decimal)s.NozzleSize;
        int presetIdx = PrinterPresets.IndexOf(s.PrinterPreset ?? "");
        if (presetIdx >= 0) PrinterPresetCombo.SelectedIndex = presetIdx;
        SyncPlacementView(s);
        UpdateShapeDependentControls();
        _ = RefreshCustomReportAsync();
    }

    private void SyncPlacementView(LithophaneSettings s)
    {
        if (PlacementView == null) return;
        _syncingPlacement = true;
        try
        {
            PlacementView.OffsetXMm = s.CustomStlOffsetX;
            PlacementView.OffsetYMm = s.CustomStlOffsetY;
            PlacementView.ScalePercent = s.CustomStlScalePercent;
            PlacementView.RotationDegrees = s.CustomStlRotation;
            PlacementView.InvalidateVisual();
        }
        finally { _syncingPlacement = false; }
    }

    private async Task RefreshCustomReportAsync()
    {
        try
        {
            if (_customStlPaths.Count == 0) { if (CustomStlReportText != null) CustomStlReportText.Text = ""; return; }
            string pathKey = string.Join(";", _customStlPaths);
            // Capture UI values on the UI thread before any Task.Run (Avalonia controls
            // throw when touched from a background thread).
            var settingsNow = ReadSettings();
            var report = await Task.Run(() => MeshImporter.TryImportForSettings(settingsNow));
            if (pathKey != string.Join(";", _customStlPaths) || CustomStlReportText == null) return;
            string text = report.Describe();
            if (report.Success && settingsNow.Shape == ShapeType.CustomStl)
            {
                try
                {
                    var axis = settingsNow.CustomStlAxis;
                    // Heavy import/profile work off the UI thread.
                    string? profileLine = await Task.Run(() =>
                    {
                        var (mesh, _) = MeshImporter.ImportForSettings(settingsNow);
                        var profile = SilhouetteProfile.Extract(mesh, axis, 1.0);
                        return Loc.Get("Custom.ProfileInfo", profile.HeightMm, profile.Radius.Min(), profile.Radius.Max());
                    });
                    if (profileLine != null) text += "\n" + profileLine;
                }
                catch (Exception ex) { text += "\n⚠ " + ex.Message; }
            }
            if (pathKey != string.Join(";", _customStlPaths)) return;
            CustomStlReportText.Text = text;
            if (report.Success && PlacementView != null)
            {
                var dir = (FaceDirection)Math.Max(0, CustomFaceCombo.SelectedIndex);
                double w = dir is FaceDirection.PosZ or FaceDirection.NegZ ? report.SizeMm.X : dir is FaceDirection.PosX or FaceDirection.NegX ? report.SizeMm.Y : report.SizeMm.X;
                double h = dir is FaceDirection.PosZ or FaceDirection.NegZ ? report.SizeMm.Y : report.SizeMm.Z;
                PlacementView.FaceWidthMm = Math.Max(1, w);
                PlacementView.FaceHeightMm = Math.Max(1, h);
            }
        }
        catch (Exception ex)
        {
            // Never let report refreshing crash the app (it is fire-and-forget from ApplySettings).
            try { CustomStlReportText.Text = ex.Message; } catch { /* control not ready */ }
        }
    }

    private async void OnChooseStlClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc.Get("Custom.ChooseStl"),
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("STL") { Patterns = new[] { "*.stl" } },
                    FilePickerFileTypes.All,
                },
            });
            var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (paths.Count > 0)
                await SetCustomStlAsync(paths);
        }
        catch (Exception ex)
        {
            SetStatus("Status.StlFailed", "?", ex.Message);
        }
    }

    private async Task SetCustomStlAsync(IReadOnlyList<string> paths)
    {
        string label = paths.Count > 0 ? Path.GetFileName(paths[0]) : "?";
        try
        {
            _customStlPaths = paths.ToList();
            _customStlPath = paths.FirstOrDefault() ?? "";
            CustomStlPathText.Text = string.Join("\n", paths.Select(Path.GetFileName));
            // Capture all UI values on the UI thread FIRST (ReadSettings): reading any
            // Avalonia control inside the Task.Run delegate touches it on a background
            // thread and throws, escaping the import catch and crashing via async-void.
            var settingsNow = ReadSettings();
            var report = await Task.Run(() => MeshImporter.TryImportForSettings(settingsNow));
            if (!report.Success)
            {
                SetStatus("Status.StlFailed", label, report.Error ?? "?");
                CustomStlReportText.Text = Loc.Get("Status.StlFailed", label, report.Error ?? "?");
            }
            else
            {
                SetStatus("Status.StlLoaded", label, report.Describe());
            }
            MarkDirty();
            await RefreshCustomReportAsync();
            SchedulePreview(immediate: true);
        }
        catch (Exception ex)
        {
            // Choosing an STL must never crash the app: surface the reason instead.
            try { SetStatus("Status.StlFailed", label, ex.Message); } catch { /* window going away */ }
        }
    }

    private void OnFacePickChanged(object? sender, RoutedEventArgs e)
    {
        if (Preview == null || FacePickCheck == null) return;
        Preview.FacePickMode = FacePickCheck.IsChecked == true;
    }

    private void OnPreviewFacePicked(System.Numerics.Vector3 normal)
    {
        var abs = new[] { Math.Abs(normal.X), Math.Abs(normal.Y), Math.Abs(normal.Z) };
        int axis = Array.IndexOf(abs, abs.Max());
        var dir = (axis, Math.Sign(axis == 0 ? normal.X : axis == 1 ? normal.Y : normal.Z)) switch
        {
            (0, > 0) => FaceDirection.PosX,
            (0, _) => FaceDirection.NegX,
            (1, > 0) => FaceDirection.PosY,
            (1, _) => FaceDirection.NegY,
            (2, > 0) => FaceDirection.PosZ,
            _ => FaceDirection.NegZ,
        };
        CustomFaceCombo.SelectedIndex = (int)dir;
        SetStatus("Status.FacePicked", Loc.Get("Face." + dir));
    }

    private void OnPrinterPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_relocalizing || _loadingProject || PrinterPresetCombo == null) return;
        int i = PrinterPresetCombo.SelectedIndex;
        if (i < 0) return;
        var applied = PrinterPresets.Apply(ReadSettings(), i);
        NozzleBox.Value = (decimal)applied.NozzleSize;
        ResolutionBox.Value = (decimal)applied.Resolution;
        MinThicknessBox.Value = (decimal)applied.MinThickness;
        MarkDirty();
        SchedulePreview();
    }

    private void OnValidateClick(object? sender, RoutedEventArgs e) => RunValidation();
    private void OnFixClick(object? sender, RoutedEventArgs e)
    {
        if (_previewParts?.Lithophane is not { } mesh) { ValidationText.Text = Loc.Get("Info.Empty"); return; }
        var fixes = MeshValidator.ApplySafeFixes(mesh);
        ValidationText.Text = fixes.Count == 0 ? Loc.Get("Print.Ok") : string.Join("\n", fixes.Select(f => Loc.Get(f)));
        SetStatus("Status.FixesApplied", fixes.Count);
        Preview.SetMesh(LithophaneGenerator.Assemble(_previewParts, ShowLightCheck.IsChecked == true), false);
        RefreshInfoText();
    }

    private void RunValidation()
    {
        if (_previewParts?.Lithophane is not { } mesh || _previewSettings is not { } settings)
        { ValidationText.Text = Loc.Get("Info.Empty"); return; }
        var result = MeshValidator.Validate(mesh, settings);
        var lines = result.Issues.Select(i => (i.IsWarning ? "⚠ " : "✖ ") + Loc.Get(i.Key, i.Value)).ToList();
        if (lines.Count == 0) lines.Add(Loc.Get("Print.Ok"));
        lines.Add(Loc.Get("Print.Summary", mesh.TriangleCount, result.EstimatedFilamentGrams, result.EstimatedMinutes, result.BinaryStlBytes / (1024.0 * 1024.0)));
        ValidationText.Text = string.Join("\n", lines);
        SetStatus("Status.Validated", result.Issues.Count);
    }

    private void OnCancelExportClick(object? sender, RoutedEventArgs e) => _exportCts?.Cancel();

    private void OnSettingChanged(object? sender, RoutedEventArgs e)
    {
        // Keep dependent visibility (placement panel for planar wrap, etc.) in sync.
        UpdateShapeDependentControls();
        MarkDirty();
        SchedulePreview();
    }

    private void OnLayoutChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_relocalizing) MarkDirty();
    }

    /// <summary>The base is only hollowed in the exported file, so the preview stays as it is.</summary>
    private void OnSupportFillChanged(object? sender, NumericUpDownValueChangedEventArgs e) => MarkDirty();

    private void OnShapeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_relocalizing) return;
        MarkDirty();
        UpdateShapeDependentControls();
        _resetCameraOnNextPreview = true;
        SchedulePreview();
    }

    private void OnLightChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_relocalizing) return;
        MarkDirty();
        UpdateShapeDependentControls();
        _resetCameraOnNextPreview = true;
        SchedulePreview();
    }

    private static readonly (double Diameter, double Depth, bool Through)[] LampPresets =
    {
        (40, 12, false),   // tea light, Ø38 + clearance
        (62, 12, false),   // LED puck light
        (29, 0, true),     // E14 lamp holder
        (40.5, 0, true),   // E27 lamp holder
        (10.5, 0, true),   // M10 threaded lamp tube
    };

    private void OnLampPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (LampDiameterBox == null || _relocalizing) return;
        int i = LampPresetCombo.SelectedIndex;
        MarkDirty();
        if (i < 0 || i >= LampPresets.Length) return; // custom: keep values
        var (dia, depth, through) = LampPresets[i];
        LampDiameterBox.Value = (decimal)dia;
        if (depth > 0) LampDepthBox.Value = (decimal)depth;
        ThroughCheck.IsChecked = through;
        SchedulePreview();
    }

    private void UpdateShapeDependentControls()
    {
        if (CurveBox == null || LightCombo == null) return;
        var shape = (ShapeType)Math.Max(0, ShapeCombo.SelectedIndex);
        bool curved = shape is ShapeType.OuterCurve or ShapeType.InnerCurve;
        CurveBox.IsEnabled = CurveLabel.IsEnabled = curved;
        CurveLabel.Opacity = curved ? 1 : 0.5;

        var light = (LightSupportType)Math.Max(0, LightCombo.SelectedIndex);
        bool closed = shape is ShapeType.Cylinder or ShapeType.Heart or ShapeType.Dome;
        LedPanel.IsVisible = light == LightSupportType.LedStrip;
        LampPanel.IsVisible = light == LightSupportType.Lamp;
        LightHint.IsVisible = ShowLightCheck.IsVisible = light != LightSupportType.None;
        foreach (var c in new Control[] { SupportHeightBox, SlotDepthBox, ClearanceBox, SupportWallBox, CableBox, SupportFillBox })
            c.IsEnabled = light != LightSupportType.None;
        // Closed shapes get a tray over the whole inside instead of a channel, and have no front/back depth.
        MinDepthBox.IsEnabled = MinDepthLabel.IsEnabled = light != LightSupportType.None && !closed;
        MinDepthLabel.Opacity = MinDepthBox.IsEnabled ? 1 : 0.5;
        LedWidthBox.IsEnabled = !closed;
        LedWidthLabel.Opacity = closed ? 0.5 : 1;
        LayoutLabel.IsVisible = LayoutCombo.IsVisible = light != LightSupportType.None
            && shape is not (ShapeType.CustomStl or ShapeType.FaceRelief or ShapeType.WrapDisplacement);

        bool stand = shape != ShapeType.Dome && light == LightSupportType.None;
        StandDepthBox.IsEnabled = StandHeightBox.IsEnabled = stand;
        StandDepthLabel.Opacity = StandHeightLabel.Opacity = stand ? 1 : 0.5;

        bool custom = shape is ShapeType.CustomStl or ShapeType.FaceRelief or ShapeType.WrapDisplacement;
        if (CustomPanel != null) CustomPanel.IsVisible = true; // always discoverable; settings only apply to Custom shapes
        if (PlacementPanel != null)
            PlacementPanel.IsVisible = shape == ShapeType.FaceRelief
                || (shape == ShapeType.WrapDisplacement && WrapUvCombo?.SelectedIndex >= 2);
        if (Preview != null) Preview.FacePickMode = custom && FacePickCheck?.IsChecked == true;
        if (custom && _previewSettings != null) SyncPlacementView(ReadSettings());
    }

    // ---------------------------------------------------------------- images

    private async void OnAddImagesClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("File.ChooseImages"),
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(Loc.Get("File.Images")) { Patterns = ImageExtensions.Select(x => "*" + x).ToArray() },
                FilePickerFileTypes.All,
            },
        });
        await AddFilesAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files == null) return;
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        var project = paths.FirstOrDefault(IsProjectFile);
        if (project != null)
        {
            if (await ConfirmDiscardChangesAsync())
                await OpenProjectFileAsync(project);
            return;
        }
        var stls = paths.Where(p => p.EndsWith(".stl", StringComparison.OrdinalIgnoreCase)).ToList();
        if (stls.Count > 0)
        {
            ShapeCombo.SelectedIndex = (int)ShapeType.CustomStl;
            await SetCustomStlAsync(stls);
            paths = paths.Where(p => !p.EndsWith(".stl", StringComparison.OrdinalIgnoreCase)).ToList();
            if (paths.Count == 0) return;
        }
        await AddFilesAsync(paths);
    }

    private async Task AddFilesAsync(IEnumerable<string> paths)
    {
        ImageItem? last = null;
        foreach (var path in paths)
        {
            try
            {
                SetStatus("Status.Loading", Path.GetFileName(path));
                var (data, img) = await Task.Run(() =>
                {
                    var bytes = File.ReadAllBytes(path);
                    return (bytes, GrayImage.Load(bytes, Path.GetFileName(path)));
                });
                last = new ImageItem(path, data, img);
                _images.Add(last);
                MarkDirty();
            }
            catch (Exception ex)
            {
                SetStatus("Status.CouldNotLoad", Path.GetFileName(path), ex.Message);
            }
        }

        if (last != null)
        {
            ImageList.SelectedItem = last;
            SetStatus("Preview.Hint");
        }
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } item) return;
        int index = _images.IndexOf(item);
        _images.Remove(item);
        MarkDirty();
        if (_images.Count > 0)
            ImageList.SelectedIndex = Math.Min(index, _images.Count - 1);
    }

    private void OnRotateClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } item) return;
        item.Rotate90();
        MarkDirty();
        _resetCameraOnNextPreview = true;
        SchedulePreview();
    }

    private void OnImageSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        bool has = SelectedItem != null;
        RemoveButton.IsEnabled = RotateButton.IsEnabled = has;
        UpdateExportButtons();
        EmptyHint.IsVisible = !has;
        _resetCameraOnNextPreview = true;
        if (has)
        {
            SchedulePreview(immediate: true);
        }
        else
        {
            _previewCts?.Cancel();
            _previewParts = null;
            _previewImage = null;
            Preview.SetMesh(null, true);
            InfoText.Text = Loc.Get("Info.Empty");
        }
    }

    // ---------------------------------------------------------------- preview

    private void SchedulePreview(bool immediate = false)
    {
        if (!IsInitialized || SelectedItem == null) return;
        _debounceCts?.Cancel();
        if (immediate)
        {
            _ = UpdatePreviewAsync();
            return;
        }

        // Wait for the user to stop changing values before regenerating.
        var cts = _debounceCts = new CancellationTokenSource();
        _ = DebouncedPreviewAsync(cts.Token);
    }

    private async Task DebouncedPreviewAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(250, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await UpdatePreviewAsync();
    }

    private async Task UpdatePreviewAsync()
    {
        if (SelectedItem is not { } item) return;
        _previewCts?.Cancel();
        var cts = new CancellationTokenSource();
        _previewCts = cts;

        var settings = ReadSettings();
        var image = item.Image;
        try
        {
            bool showLight = ShowLightCheck.IsChecked == true;
            var (parts, mesh) = await Task.Run(() =>
            {
                var parts = LithophaneGenerator.GenerateParts(image, settings, PreviewMaxNodes, PreviewSupportCells, cts.Token);
                return (parts, LithophaneGenerator.Assemble(parts, showLight));
            }, cts.Token);
            if (cts.IsCancellationRequested) return;

            _previewParts = parts;
            _previewImage = image;
            _previewSettings = settings;
            Preview.SetMesh(mesh, _resetCameraOnNextPreview);
            _resetCameraOnNextPreview = false;
            RefreshInfoText();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            InfoText.Text = Loc.Get("Info.PreviewFailed", ex.Message);
        }
    }

    private void RefreshInfoText()
    {
        if (_previewParts is not { } parts || _previewImage is not { } image || _previewSettings is not { } settings)
        {
            if (SelectedItem == null) InfoText.Text = Loc.Get("Info.Empty");
            return;
        }
        InfoText.Text = DescribeModel(LithophaneGenerator.Assemble(parts), image, settings) +
            string.Concat(parts.Notes.Select(n => "\n⚠ " + Loc.Get("Note." + n.Key, n.Value)));
    }

    private static string DescribeModel(Mesh previewMesh, GrayImage image, LithophaneSettings s)
    {
        var (min, max) = previewMesh.Bounds();
        var size = max - min;
        double triangles;
        if (s.IsCustomStlMode)
        {
            triangles = previewMesh.TriangleCount;
        }
        else
        {
            var (imgW, imgH) = HeightMap.ImageSize(image, s);
            double totalW = imgW + (s.IsClosed ? 0 : 2 * s.Border);
            double totalH = imgH + 2 * s.Border;
            double nodes = totalW * s.Resolution * totalH * s.Resolution;
            triangles = nodes * 4;
        }
        double mb = (84 + triangles * 50) / (1024.0 * 1024.0);
        return Loc.Get("Info.Model", size.X, size.Y, size.Z) + "\n" +
               Loc.Get("Info.Lithophane", triangles / 1e6, mb);
    }

    private void OnBacklitChanged(object? sender, RoutedEventArgs e)
    {
        bool on = BacklitSwitch.IsChecked == true;
        Preview.Backlit = on;
        if (SimPanel != null) SimPanel.IsVisible = on;
        MarkDirty();
    }

    private void OnShowLightChanged(object? sender, RoutedEventArgs e)
    {
        MarkDirty();
        if (_previewParts is { } parts)
            Preview.SetMesh(LithophaneGenerator.Assemble(parts, ShowLightCheck.IsChecked == true), false);
    }

    // ---------------------------------------------------------------- backlit simulation

    private static readonly Color[] LightPresets =
    {
        Color.Parse("#FFA957"), // warm white 2700 K
        Color.Parse("#FFB46B"), // soft white 3000 K
        Color.Parse("#FFD1A3"), // neutral white 4000 K
        Color.Parse("#FFFEFA"), // cool white 6500 K
        Color.Parse("#FF2A14"), Color.Parse("#FF8C00"), Color.Parse("#FFD000"),
        Color.Parse("#30FF50"), Color.Parse("#3060FF"), Color.Parse("#B040FF"),
    };

    private static readonly Color[] FilamentPresets =
    {
        Color.Parse("#FFFFFF"), Color.Parse("#F6F0E0"), Color.Parse("#C8C8C8"),
        Color.Parse("#FFD840"), Color.Parse("#FF8A30"), Color.Parse("#E03030"), Color.Parse("#FF80B0"),
        Color.Parse("#40B050"), Color.Parse("#3070E0"), Color.Parse("#9050D0"),
    };

    private void OnLightPresetChanged(object? sender, SelectionChangedEventArgs e) =>
        ApplyPreset(LightPresetCombo, LightPresets, LightColorPicker);

    private void OnFilamentPresetChanged(object? sender, SelectionChangedEventArgs e) =>
        ApplyPreset(FilamentPresetCombo, FilamentPresets, FilamentColorPicker);

    private void ApplyPreset(ComboBox combo, Color[] presets, ColorPicker picker)
    {
        if (picker == null || _syncingColors || _relocalizing) return;
        int i = combo.SelectedIndex;
        if (i < 0 || i >= presets.Length) { MarkDirty(); return; } // custom: keep the picked colour
        _syncingColors = true;
        picker.Color = presets[i];
        _syncingColors = false;
        ApplySimulation();
    }

    private void OnLightColorPicked(object? sender, ColorChangedEventArgs e) => ColorPicked(LightPresetCombo, LightPresets);

    private void OnFilamentColorPicked(object? sender, ColorChangedEventArgs e) => ColorPicked(FilamentPresetCombo, FilamentPresets);

    /// <summary>A colour chosen in the picker switches the preset list to "Custom".</summary>
    private void ColorPicked(ComboBox combo, Color[] presets)
    {
        if (_syncingColors || combo == null) return;
        _syncingColors = true;
        combo.SelectedIndex = presets.Length;
        _syncingColors = false;
        ApplySimulation();
    }

    private void OnPowerChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (PowerText != null) PowerText.Text = Loc.Get("Preview.Percent", PowerSlider.Value * 100);
        ApplySimulation();
    }

    private void ApplySimulation()
    {
        if (Preview == null || PowerSlider == null) return;
        Preview.Simulation = new LightSimulation(ToVector(LightColorPicker.Color), (float)PowerSlider.Value,
            ToVector(FilamentColorPicker.Color));
        MarkDirty();
    }

    private static System.Numerics.Vector3 ToVector(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    private void OnResetViewClick(object? sender, RoutedEventArgs e) => Preview.ResetView();

    // ---------------------------------------------------------------- export

    private void UpdateExportButtons()
    {
        ExportButton.IsEnabled = !_busy && SelectedItem != null;
        ExportAllButton.IsEnabled = !_busy && _images.Count > 1;
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } item) return;
        var format = SelectedFormat;
        string ext = Extension(format);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.Get("File.SaveStl"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(item.Name) + ext,
            DefaultExtension = ext.TrimStart('.'),
            FileTypeChoices = new[]
            {
                new FilePickerFileType(Loc.Get(format == ExportFormat.ThreeMf ? "File.ThreeMfModel" : "File.StlModel"))
                {
                    Patterns = new[] { "*" + ext },
                },
            },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        await ExportAsync(new[] { (item, path) }, format);
    }

    private async void OnExportAllClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Loc.Get("File.ChooseFolder"),
        });
        var folder = folders.FirstOrDefault()?.TryGetLocalPath();
        if (folder == null) return;

        var format = SelectedFormat;
        var jobs = _images.Select(item =>
            (item, Path.Combine(folder, Path.GetFileNameWithoutExtension(item.Name) + Extension(format)))).ToArray();
        await ExportAsync(jobs, format);
    }

    private ExportFormat SelectedFormat => (ExportFormat)Math.Max(0, FormatCombo.SelectedIndex);

    private static string Extension(ExportFormat format) => format == ExportFormat.ThreeMf ? ".3mf" : ".stl";

    /// <summary>Name a slicer shows for a part of a 3MF file.</summary>
    private static string PartName(MeshPart part) => Loc.Get(part switch
    {
        MeshPart.Support => "Part.Base",
        MeshPart.Stand => "Part.Stand",
        MeshPart.CustomBody => "Part.CustomBody",
        MeshPart.CustomRelief => "Part.CustomRelief",
        _ => "Part.Picture",
    });

    private async Task ExportAsync(IReadOnlyList<(ImageItem Item, string Path)> jobs, ExportFormat format)
    {
        _busy = true;
        _exportCts?.Cancel();
        _exportCts = new CancellationTokenSource();
        var exportCt = _exportCts.Token;
        if (CancelExportButton != null) CancelExportButton.IsVisible = true;
        UpdateExportButtons();
        var settings = ReadSettings();
        var layout = (ExportLayout)Math.Max(0, LayoutCombo.SelectedIndex);
        var sw = Stopwatch.StartNew();
        var written = new List<string>();
        try
        {
            for (int n = 0; n < jobs.Count; n++)
            {
                var (item, path) = jobs[n];
                string prefix = jobs.Count > 1 ? Loc.Get("Status.Progress", n + 1, jobs.Count) : "";
                SetStatus("Status.Generating", prefix, item.Name);
                var image = item.Image;
                var files = await Task.Run(() =>
                    LithophaneGenerator.Arrange(LithophaneGenerator.GenerateParts(image, settings, ct: exportCt), layout), exportCt);

                string dir = Path.GetDirectoryName(path) ?? "";
                string stem = Path.GetFileNameWithoutExtension(path);
                foreach (var (suffix, meshIn, loose) in files)
                {
                    exportCt.ThrowIfCancellationRequested();
                    var mesh = meshIn;
                    if (settings.SimplifyMesh && format == ExportFormat.Stl)
                    {
                        // Optional simplification with a max-error bound (Prompt 8); STL only,
                        // because clustering drops the per-part identity 3MF relies on.
                        double cell = Math.Max(1e-6, settings.SimplifyMaxErrorMm * 2 / Math.Sqrt(3));
                        mesh = MeshSimplifier.Cluster(mesh, cell, out _);
                    }
                    string target = Path.Combine(dir, stem + suffix + Extension(format));
                    SetStatus("Status.Writing", prefix, Path.GetFileName(target), mesh.TriangleCount);
                    await Task.Run(() =>
                    {
                        if (format == ExportFormat.ThreeMf)
                            ThreeMfWriter.Write(mesh, target, stem + suffix, PartName, loose);
                        else
                            StlWriter.WriteBinary(mesh, target, stem + suffix);
                    });
                    written.Add(target);
                }
            }
            if (written.Count == 1)
                SetStatus("Status.SavedOne", written[0], sw.Elapsed.TotalSeconds);
            else
                SetStatus("Status.SavedMany", written.Count,
                    string.Join(", ", written.Take(3).Select(Path.GetFileName)) + (written.Count > 3 ? ", …" : ""),
                    sw.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Status.ExportFailed", Loc.Get("Dialog.Cancel"));
        }
        catch (Exception ex)
        {
            SetStatus("Status.ExportFailed", ex.Message);
        }
        finally
        {
            if (CancelExportButton != null) CancelExportButton.IsVisible = false;
            _busy = false;
            UpdateExportButtons();
            GC.Collect();
        }
    }

    // ---------------------------------------------------------------- project

    private static bool IsProjectFile(string path) =>
        string.Equals(Path.GetExtension(path), LithophaneProject.Extension, StringComparison.OrdinalIgnoreCase);

    private static FilePickerFileType ProjectFileType =>
        new(Loc.Get("File.Project")) { Patterns = new[] { "*" + LithophaneProject.Extension } };

    private void MarkDirty()
    {
        if (_loadingProject || !IsInitialized || _dirty) return;
        _dirty = true;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        string name = _projectPath != null ? Path.GetFileName(_projectPath) : Loc.Get("App.Untitled");
        Title = Loc.Get("App.Title", name, _dirty ? " *" : "");
    }

    private LithophaneProject BuildProject()
    {
        var proj = new LithophaneProject()
        {
        Settings = ReadSettings(),
        Layout = (ExportLayout)Math.Max(0, LayoutCombo.SelectedIndex),
        Format = SelectedFormat,
        LampPreset = LampPresetCombo.SelectedIndex,
        Backlit = BacklitSwitch.IsChecked == true,
        ShowLight = ShowLightCheck.IsChecked == true,
        LightPreset = LightPresetCombo.SelectedIndex,
        LightColor = LightColorPicker.Color.ToString(),
        LightPower = PowerSlider.Value,
        FilamentPreset = FilamentPresetCombo.SelectedIndex,
        FilamentColor = FilamentColorPicker.Color.ToString(),
        SelectedImage = ImageList.SelectedIndex,
        Images = _images.Select(i => new ProjectImage { SourcePath = i.Path, Data = i.FileData, Rotation = i.Rotation })
            .ToList(),
        };
        // Embed the custom STL part(s) optionally so the project round-trips without the source files (Prompt 5).
        if (proj.Settings.IsCustomStlMode && proj.Settings.CustomStlEmbedInProject)
        {
            try
            {
                var effective = MeshImporter.EffectivePaths(proj.Settings);
                var existing = effective.Where(File.Exists).ToList();
                if (existing.Count > 0)
                {
                    proj.CustomStlData = File.ReadAllBytes(existing[0]);
                    proj.CustomStlName = Path.GetFileName(existing[0]);
                    if (existing.Count > 1)
                    {
                        proj.CustomStlDataAll = existing.Select(p => File.ReadAllBytes(p)).ToList();
                        proj.CustomStlNamesAll = existing.Select(p => Path.GetFileName(p)!).ToList();
                    }
                }
            }
            catch { /* keep path-only round-trip */ }
        }
        return proj;
    }

    private async Task LoadProjectAsync(LithophaneProject project, string? path, bool dirty)
    {
        _loadingProject = true;
        int failed = 0;
        try
        {
            _images.Clear();
            // Restore an embedded custom STL (Prompt 5) to a temp file if the original is gone.
            if (project.CustomStlData is { Length: > 0 } stlData)
            {
                try
                {
                    string dir = Path.Combine(Path.GetTempPath(), "LithophaneGUI", "custom-stl");
                    Directory.CreateDirectory(dir);
                    string name = string.IsNullOrWhiteSpace(project.CustomStlName) ? "custom.stl" : Path.GetFileName(project.CustomStlName);
                    string restored = Path.Combine(dir, name);
                    if (!string.Equals(project.Settings.CustomStlPath, restored, StringComparison.OrdinalIgnoreCase)
                        || !File.Exists(restored))
                        File.WriteAllBytes(restored, stlData);
                    project.Settings = project.Settings with { CustomStlPath = restored };
                }
                catch { /* fall back to the stored path */ }
            }
            if (project.CustomStlDataAll is { Count: > 0 } allData)
            {
                try
                {
                    string dir = Path.Combine(Path.GetTempPath(), "LithophaneGUI", "custom-stl");
                    Directory.CreateDirectory(dir);
                    var restoredPaths = new List<string>();
                    for (int i = 0; i < allData.Count; i++)
                    {
                        string name = i < project.CustomStlNamesAll.Count && !string.IsNullOrWhiteSpace(project.CustomStlNamesAll[i])
                            ? Path.GetFileName(project.CustomStlNamesAll[i]) : $"part{i}.stl";
                        string restored = Path.Combine(dir, name);
                        File.WriteAllBytes(restored, allData[i]);
                        restoredPaths.Add(restored);
                    }
                    if (restoredPaths.Count > 0)
                        project.Settings = project.Settings with { CustomStlPaths = restoredPaths, CustomStlPath = restoredPaths[0] };
                }
                catch { /* fall back to stored paths */ }
            }
            // The preset first: selecting it overwrites the lamp values, which ApplySettings then restores.
            LampPresetCombo.SelectedIndex = Math.Clamp(project.LampPreset, 0, LampPresets.Length);
            ApplySettings(project.Settings);
            LayoutCombo.SelectedIndex = Math.Clamp((int)project.Layout, 0, LayoutCombo.ItemCount - 1);
            FormatCombo.SelectedIndex = Math.Clamp((int)project.Format, 0, FormatCombo.ItemCount - 1);
            BacklitSwitch.IsChecked = project.Backlit;
            ShowLightCheck.IsChecked = project.ShowLight;
            LoadSimulation(project);

            SetStatus("Status.LoadingProject");
            var decoded = await Task.Run(() => project.Images.Select(pi =>
            {
                try
                {
                    return (pi, ImageItem.Decode(pi.Data, Path.GetFileName(pi.SourcePath), pi.Rotation));
                }
                catch (Exception)
                {
                    return (pi, (GrayImage?)null);
                }
            }).ToList());

            foreach (var (pi, image) in decoded)
            {
                if (image == null) failed++;
                else _images.Add(new ImageItem(pi.SourcePath, pi.Data, image, pi.Rotation % 4));
            }
        }
        finally
        {
            _loadingProject = false;
        }

        _projectPath = path;
        _dirty = dirty;
        UpdateTitle();
        _resetCameraOnNextPreview = true;
        if (_images.Count > 0)
            ImageList.SelectedIndex = Math.Clamp(project.SelectedImage, 0, _images.Count - 1);
        if (failed > 0) SetStatus("Status.ImagesFailed", failed);
        else SetStatus("Preview.Hint");
    }

    private void LoadSimulation(LithophaneProject project)
    {
        _syncingColors = true;
        try
        {
            LightPresetCombo.SelectedIndex = Math.Clamp(project.LightPreset, 0, LightPresets.Length);
            FilamentPresetCombo.SelectedIndex = Math.Clamp(project.FilamentPreset, 0, FilamentPresets.Length);
            if (Color.TryParse(project.LightColor, out var light)) LightColorPicker.Color = light;
            if (Color.TryParse(project.FilamentColor, out var filament)) FilamentColorPicker.Color = filament;
            PowerSlider.Value = Math.Clamp(project.LightPower, PowerSlider.Minimum, PowerSlider.Maximum);
        }
        finally
        {
            _syncingColors = false;
        }
        ApplySimulation();
    }

    private async Task<bool> OpenProjectFileAsync(string path)
    {
        try
        {
            var project = await Task.Run(() => LithophaneProject.Load(path));
            await LoadProjectAsync(project, path, dirty: false);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus("Status.CouldNotOpen", Path.GetFileName(path), ex.Message);
            return false;
        }
    }

    /// <summary>Saves the project, asking for a file name when needed. Returns false if cancelled or failed.</summary>
    private async Task<bool> SaveProjectAsync(bool saveAs)
    {
        string? path = saveAs ? null : _projectPath;
        if (path == null)
        {
            string suggested = _projectPath != null
                ? Path.GetFileNameWithoutExtension(_projectPath)
                : _images.Count > 0 ? Path.GetFileNameWithoutExtension(_images[0].Name) : Loc.Get("File.DefaultName");
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc.Get("File.SaveProject"),
                SuggestedFileName = suggested + LithophaneProject.Extension,
                DefaultExtension = LithophaneProject.Extension.TrimStart('.'),
                FileTypeChoices = new[] { ProjectFileType },
            });
            path = file?.TryGetLocalPath();
            if (path == null) return false;
            if (!IsProjectFile(path)) path += LithophaneProject.Extension;
        }

        try
        {
            var project = BuildProject();
            await Task.Run(() => project.Save(path));
            _projectPath = path;
            _dirty = false;
            UpdateTitle();
            SetStatus("Status.SavedProject", path);
            return true;
        }
        catch (Exception ex)
        {
            SetStatus("Status.SaveFailed", ex.Message);
            return false;
        }
    }

    /// <summary>Asks whether to save unsaved changes. Returns false if the user cancelled.</summary>
    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!_dirty) return true;

        string? choice = null;
        var dialog = new Window
        {
            Title = Loc.Get("Dialog.UnsavedTitle"),
            Icon = Icon,
            FlowDirection = FlowDirection, // not inherited across windows
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        Button MakeButton(string text, string value, bool accent = false)
        {
            var b = new Button { Content = text, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (accent) b.Classes.Add("accent");
            b.Click += (_, _) =>
            {
                choice = value;
                dialog.Close();
            };
            return b;
        }
        string name = _projectPath != null ? Path.GetFileName(_projectPath) : Loc.Get("Dialog.CurrentProject");
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = Loc.Get("Dialog.SaveChanges", name) },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { MakeButton(Loc.Get("Dialog.Save"), "save", true), MakeButton(Loc.Get("Dialog.DontSave"), "discard"), MakeButton(Loc.Get("Dialog.Cancel"), "cancel") },
                },
            },
        };
        await dialog.ShowDialog(this);

        return choice switch
        {
            "save" => await SaveProjectAsync(saveAs: false),
            "discard" => true,
            _ => false,
        };
    }

    private async void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (await ConfirmDiscardChangesAsync())
            await LoadProjectAsync(new LithophaneProject(), null, dirty: false);
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDiscardChangesAsync()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.Get("File.OpenProject"),
            FileTypeFilter = new[] { ProjectFileType, FilePickerFileTypes.All },
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await OpenProjectFileAsync(path);
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: false);

    private async void OnSaveAsClick(object? sender, RoutedEventArgs e) => await SaveProjectAsync(saveAs: true);

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.S:
                e.Handled = true;
                await SaveProjectAsync(saveAs: shift);
                break;
            case Key.O:
                e.Handled = true;
                OnOpenClick(this, e);
                break;
            case Key.N:
                e.Handled = true;
                OnNewClick(this, e);
                break;
        }
    }

    // ---------------------------------------------------------------- session (reopen where you left off)

    private async void OnOpened(object? sender, EventArgs e)
    {
        // A project given on the command line (e.g. double-clicking a .lipo file) wins over the last session.
        var argProject = _startupArgs.FirstOrDefault(a => IsProjectFile(a) && File.Exists(a));
        if (argProject != null)
        {
            await OpenProjectFileAsync(argProject);
        }
        else
        {
            try
            {
                if (AppState.Load() is { } state)
                {
                    string? path = state.ProjectPath;
                    bool projectExists = path != null && File.Exists(path);
                    if (!state.Modified && projectExists)
                        await OpenProjectFileAsync(path!);
                    else if (File.Exists(AppState.SessionFile))
                        await LoadProjectAsync(LithophaneProject.Load(AppState.SessionFile), path, dirty: state.Modified);
                    else if (projectExists)
                        await OpenProjectFileAsync(path!);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Status.RestoreFailed", ex.Message);
            }
        }

        // Images given on the command line are added to whatever was restored.
        var argImages = _startupArgs.Where(a => !IsProjectFile(a) && File.Exists(a)).ToList();
        if (argImages.Count > 0)
            await AddFilesAsync(argImages);
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_loadingProject) return;
        try
        {
            Directory.CreateDirectory(AppState.Dir);
            // Unsaved work is kept in a session file so it comes back on the next start; a saved project is
            // simply reopened from its own file.
            if (_dirty || _projectPath == null)
                BuildProject().Save(AppState.SessionFile);
            else if (File.Exists(AppState.SessionFile))
                File.Delete(AppState.SessionFile);
            AppState.Save(new SessionState(_projectPath, _dirty, Loc.Current.Override));
        }
        catch (Exception)
        {
            // Never block closing the app because the session could not be stored.
        }
    }

    private void SetStatus(string key, params object[] args)
    {
        _statusKey = key;
        _statusArgs = args;
        StatusText.Text = Loc.Get(key, args);
    }
}
