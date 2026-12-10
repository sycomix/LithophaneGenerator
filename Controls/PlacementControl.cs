using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace LithophaneGUI.Controls;

/// <summary>
/// 2-D photo placement view (Prompt 5): draws the face rectangle and the
/// photo rectangle inside it. Dragging the photo moves it (offset X/Y),
/// dragging a corner scales it, dragging the top handle rotates it.
/// Values are reported back in millimetres through <see cref="PlacementChanged"/>.
/// </summary>
public sealed class PlacementControl : Control
{
    /// <summary>Photo centre offset from the face centre, in mm (U/V axes of the face).</summary>
    public double OffsetXMm { get; set; }
    public double OffsetYMm { get; set; }
    /// <summary>Photo scale, percent of the face rectangle.</summary>
    public double ScalePercent { get; set; } = 100;
    /// <summary>Photo rotation, degrees (clockwise on screen).</summary>
    public double RotationDegrees { get; set; }
    /// <summary>Face size in mm; converts drag pixels to mm. Set by the host.</summary>
    public double FaceWidthMm { get; set; } = 100;
    public double FaceHeightMm { get; set; } = 100;

    public event Action<double, double, double, double>? PlacementChanged;

    private enum DragMode { None, Move, Scale, Rotate }
    private DragMode _drag = DragMode.None;
    private Point _last;
    private double _startScale;
    private double _startRot;

    public PlacementControl()
    {
        Height = 190;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeAll);
    }

    private Rect FaceRect()
    {
        double w = Math.Max(10, Bounds.Width - 24);
        double h = Math.Max(10, Bounds.Height - 24);
        // Fit the face aspect inside the available area.
        double aspect = FaceWidthMm / Math.Max(1e-9, FaceHeightMm);
        if (w / h > aspect) w = h * aspect; else h = w / aspect;
        return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
    }

    private Rect PhotoRect()
    {
        var f = FaceRect();
        double s = Math.Clamp(ScalePercent, 1, 400) / 100.0;
        double w = f.Width * s, h = f.Height * s;
        double cx = f.Center.X + OffsetXMm / Math.Max(1e-9, FaceWidthMm) * f.Width;
        double cy = f.Center.Y - OffsetYMm / Math.Max(1e-9, FaceHeightMm) * f.Height;
        return new Rect(cx - w / 2, cy - h / 2, w, h);
    }

    public override void Render(DrawingContext context)
    {
        var f = FaceRect();
        var p = PhotoRect();
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#203040")), new Pen(new SolidColorBrush(Color.Parse("#80A0C0")), 1.5), f);
        // Photo rectangle (rotation applied around its centre).
        var center = p.Center;
        using (context.PushTransform(Matrix.CreateRotation(RotationDegrees * Math.PI / 180, center)))
        {
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#608040")), new Pen(new SolidColorBrush(Color.Parse("#C0E080")), 1.5), p);
            // Corner handles.
            var handle = new SolidColorBrush(Color.Parse("#FFFFFF"));
            foreach (var corner in new[] { p.TopLeft, p.TopRight, p.BottomLeft, p.BottomRight })
                context.DrawEllipse(handle, null, corner, 4, 4);
            // Rotate handle above top edge.
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#C0E080")), 1.5),
                new Point(center.X, p.Top), new Point(center.X, p.Top - 14));
            context.DrawEllipse(handle, null, new Point(center.X, p.Top - 16), 4, 4);
        }
        var text = new FormattedText("photo", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Inter"), 11, new SolidColorBrush(Color.Parse("#E8F0E0")));
        context.DrawText(text, new Point(p.TopLeft.X + 4, p.TopLeft.Y + 3));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pos = e.GetPosition(this);
        var p = PhotoRect();
        var center = p.Center;
        // Rotate handle (accounting crudely for rotation by checking distance to the rotated point).
        var rotHandle = RotatePoint(new Point(center.X, p.Top - 16), center, RotationDegrees);
        if (Dist(pos, rotHandle) < 9) _drag = DragMode.Rotate;
        else if (IsNearCorner(pos, p, center)) _drag = DragMode.Scale;
        else if (p.Inflate(6).Contains(pos)) _drag = DragMode.Move;
        else _drag = DragMode.None;
        _startScale = ScalePercent;
        _startRot = RotationDegrees;
        _last = pos;
        if (_drag != DragMode.None) { e.Pointer.Capture(this); e.Handled = true; }
    }

    private bool IsNearCorner(Point pos, Rect p, Point center)
    {
        foreach (var c in new[] { p.TopLeft, p.TopRight, p.BottomLeft, p.BottomRight })
            if (Dist(pos, RotatePoint(c, center, RotationDegrees)) < 10) return true;
        return false;
    }

    private static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static Point RotatePoint(Point pt, Point center, double degrees)
    {
        double r = degrees * Math.PI / 180.0;
        double cos = Math.Cos(r), sin = Math.Sin(r);
        double dx = pt.X - center.X, dy = pt.Y - center.Y;
        return new Point(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == DragMode.None) return;
        var pos = e.GetPosition(this);
        var f = FaceRect();
        double mmPerPxX = FaceWidthMm / Math.Max(1e-9, f.Width);
        double mmPerPxY = FaceHeightMm / Math.Max(1e-9, f.Height);
        switch (_drag)
        {
            case DragMode.Move:
                OffsetXMm += (pos.X - _last.X) * mmPerPxX;
                OffsetYMm -= (pos.Y - _last.Y) * mmPerPxY;
                break;
            case DragMode.Scale:
            {
                var c = PhotoRect().Center;
                double d0 = Math.Max(1, Dist(_last, c));
                double d1 = Math.Max(1, Dist(pos, c));
                ScalePercent = Math.Clamp(_startScale * d1 / d0, 5, 400);
                break;
            }
            case DragMode.Rotate:
            {
                var c = PhotoRect().Center;
                double a0 = Math.Atan2(_last.Y - c.Y, _last.X - c.X);
                double a1 = Math.Atan2(pos.Y - c.Y, pos.X - c.X);
                RotationDegrees = _startRot + (a1 - a0) * 180 / Math.PI;
                break;
            }
        }
        _last = pos;
        InvalidateVisual();
        PlacementChanged?.Invoke(OffsetXMm, OffsetYMm, ScalePercent, RotationDegrees);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = DragMode.None;
        e.Pointer.Capture(null);
    }
}
