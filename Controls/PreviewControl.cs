using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LithophaneGUI.Core;
using LithophaneGUI.Rendering;

namespace LithophaneGUI.Controls;

/// <summary>Interactive 3D preview: left-drag rotates, right/middle-drag pans, wheel zooms.</summary>
public sealed class PreviewControl : Control
{
    private readonly SoftwareRenderer _renderer = new();
    private readonly OrbitCamera _camera = new();
    private WriteableBitmap? _bitmap;
    private int[] _pixels = Array.Empty<int>();
    private Mesh? _mesh;
    private bool _backlit;
    private LightSimulation _simulation = LightSimulation.Default;
    private bool _dirty = true;
    private Point _lastPointer;
    private bool _rotating, _panning;

    /// <summary>When true, a left click picks the clicked face instead of rotating (Prompt 5).</summary>
    public bool FacePickMode { get; set; }
    /// <summary>Raised with the world-space face normal of the clicked triangle.</summary>
    public event Action<System.Numerics.Vector3>? FacePicked;

    public PreviewControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>The 3D view is drawn by hand and must not be mirrored for right-to-left languages.</summary>
    protected override bool BypassFlowDirectionPolicies => true;

    public bool Backlit
    {
        get => _backlit;
        set { _backlit = value; Redraw(); }
    }

    /// <summary>Light and filament used by the backlit view.</summary>
    public LightSimulation Simulation
    {
        get => _simulation;
        set { _simulation = value; Redraw(); }
    }

    public void SetMesh(Mesh? mesh, bool resetCamera)
    {
        bool first = _mesh == null;
        _mesh = mesh;
        if (mesh != null && (resetCamera || first))
            _camera.Frame(mesh);
        Redraw();
    }

    public void ResetView()
    {
        if (_mesh != null) _camera.Frame(_mesh);
        Redraw();
    }

    private void Redraw()
    {
        _dirty = true;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        int w = Math.Max(1, (int)Bounds.Width);
        int h = Math.Max(1, (int)Bounds.Height);

        if (_bitmap == null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _pixels = new int[w * h];
            _dirty = true;
        }

        if (_dirty)
        {
            _renderer.Render(_mesh, _camera, w, h, _backlit, _simulation, _pixels);
            using var fb = _bitmap.Lock();
            if (fb.RowBytes == w * 4)
            {
                Marshal.Copy(_pixels, 0, fb.Address, w * h);
            }
            else
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(_pixels, y * w, fb.Address + y * fb.RowBytes, w);
            }
            _dirty = false;
        }

        context.DrawImage(_bitmap, new Rect(0, 0, w, h));
    }

    /// <summary>Nearest triangle hit along the camera ray through a screen point, or null.</summary>
    public (int Triangle, System.Numerics.Vector3 Normal)? PickFace(Point screen)
    {
        if (_mesh == null || Bounds.Width <= 0 || Bounds.Height <= 0) return null;
        var camPos = _camera.Position;
        var forward = System.Numerics.Vector3.Normalize(_camera.Target - camPos);
        var right = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(forward, System.Numerics.Vector3.UnitZ));
        var up = System.Numerics.Vector3.Cross(right, forward);
        double aspect = Bounds.Width / Bounds.Height;
        double tan = Math.Tan(_camera.FieldOfView / 2);
        double nx = (2 * screen.X / Bounds.Width - 1) * aspect * tan;
        double ny = (1 - 2 * screen.Y / Bounds.Height) * tan;
        var dir = System.Numerics.Vector3.Normalize(forward + right * (float)nx + up * (float)ny);
        int best = -1; double bestDist = double.MaxValue;
        var verts = _mesh.Vertices; var idx = _mesh.Indices;
        int stride = _mesh.TriangleCount > 400_000 ? 4 : 1;
        for (int t = 0; t < _mesh.TriangleCount; t += stride)
        {
            var a = verts[idx[3 * t]]; var b = verts[idx[3 * t + 1]]; var c = verts[idx[3 * t + 2]];
            if (RayTri(camPos, dir, a, b, c, out double dist) && dist < bestDist && dist > 0)
            { bestDist = dist; best = t; }
        }
        if (best < 0) return null;
        var A = verts[idx[3 * best]]; var B = verts[idx[3 * best + 1]]; var C = verts[idx[3 * best + 2]];
        var n = System.Numerics.Vector3.Cross(B - A, C - A);
        if (n.LengthSquared() < 1e-18) return null;
        n = System.Numerics.Vector3.Normalize(n);
        if (System.Numerics.Vector3.Dot(n, dir) > 0) n = -n; // face toward viewer
        return (best, n);
    }

    private static bool RayTri(System.Numerics.Vector3 o, System.Numerics.Vector3 d,
        System.Numerics.Vector3 a, System.Numerics.Vector3 b, System.Numerics.Vector3 c, out double dist)
    {
        dist = 0;
        var e1 = b - a; var e2 = c - a;
        var p = System.Numerics.Vector3.Cross(d, e2);
        double det = System.Numerics.Vector3.Dot(e1, p);
        if (Math.Abs(det) < 1e-12) return false;
        double inv = 1.0 / det;
        var tv = o - a;
        double u = System.Numerics.Vector3.Dot(tv, p) * inv;
        if (u < 0 || u > 1) return false;
        var q = System.Numerics.Vector3.Cross(tv, e1);
        double v = System.Numerics.Vector3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1) return false;
        dist = System.Numerics.Vector3.Dot(e2, q) * inv;
        return dist >= 0;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var props = e.GetCurrentPoint(this).Properties;
        if (FacePickMode && props.IsLeftButtonPressed)
        {
            var hit = PickFace(e.GetPosition(this));
            if (hit != null)
            {
                FacePicked?.Invoke(hit.Value.Normal);
                e.Handled = true;
                return;
            }
        }
        _rotating = props.IsLeftButtonPressed;
        _panning = props.IsRightButtonPressed || props.IsMiddleButtonPressed;
        _lastPointer = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_rotating && !_panning) return;
        var p = e.GetPosition(this);
        var d = p - _lastPointer;
        _lastPointer = p;

        if (_rotating)
        {
            _camera.Yaw -= (float)d.X * 0.01f;
            _camera.Pitch = Math.Clamp(_camera.Pitch + (float)d.Y * 0.01f, -1.55f, 1.55f);
        }
        else
        {
            _camera.Pan((float)d.X, (float)d.Y, (int)Bounds.Height);
        }
        Redraw();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _rotating = _panning = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _camera.Distance *= MathF.Pow(0.9f, (float)e.Delta.Y);
        _camera.Distance = Math.Clamp(_camera.Distance, 1f, 100000f);
        Redraw();
        e.Handled = true;
    }
}
