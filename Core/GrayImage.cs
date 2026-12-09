using SkiaSharp;

namespace LithophaneGUI.Core;

/// <summary>
/// A grayscale (luminance) image, values in [0,1] where 1 is white.
/// Transparent pixels are blended onto white by default; the raw alpha (and
/// RGB, for alternate luminance weights) are retained when loaded from a file
/// so the pipeline can reinterpret them (Prompt 6).
/// </summary>
public sealed class GrayImage
{
    public int Width { get; }
    public int Height { get; }
    public float[] Pixels { get; }
    /// <summary>Raw alpha in [0,1] per pixel, or null if opacity is unknown (treated as opaque).</summary>
    public float[]? Alpha { get; }
    /// <summary>Interleaved RGB in [0,1] (3 per pixel) when loaded from a file, else null.</summary>
    public float[]? Rgb { get; }

    public GrayImage(int width, int height, float[] pixels)
        : this(width, height, pixels, null, null) { }

    public GrayImage(int width, int height, float[] pixels, float[]? alpha, float[]? rgb)
    {
        Width = width; Height = height; Pixels = pixels; Alpha = alpha; Rgb = rgb;
    }

    public float this[int x, int y] => Pixels[y * Width + x];
    public float AlphaAt(int x, int y) => Alpha == null ? 1f : Alpha[y * Width + x];

    public static GrayImage Load(string path) => Load(File.ReadAllBytes(path), Path.GetFileName(path));

    /// <summary>Decodes an image from the raw bytes of an image file.</summary>
    public static GrayImage Load(byte[] fileData, string name)
    {
        using var stream = new MemoryStream(fileData, writable: false);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException($"Unsupported or corrupt image: {name}");

        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            throw new InvalidDataException($"Could not decode image: {result}");

        int w = info.Width, h = info.Height;
        var data = new float[w * h];
        var alpha = new float[w * h];
        var rgb = new float[w * h * 3];
        var span = bitmap.GetPixelSpan();
        for (int i = 0, p = 0; i < data.Length; i++, p += 4)
        {
            float r = span[p] / 255f, g = span[p + 1] / 255f, b = span[p + 2] / 255f, a = span[p + 3] / 255f;
            rgb[3 * i] = r; rgb[3 * i + 1] = g; rgb[3 * i + 2] = b;
            alpha[i] = a;
            float lum = 0.299f * r + 0.587f * g + 0.114f * b;
            data[i] = lum * a + (1f - a);
        }

        var img = new GrayImage(w, h, data, alpha, rgb);
        return img.ApplyOrigin(codec.EncodedOrigin);
    }

    /// <summary>Creates an image with new luminance pixels, preserving alpha/RGB.</summary>
    public GrayImage WithPixels(float[] pixels) => new(Width, Height, pixels, Alpha, Rgb);

    /// <summary>
    /// Selects luminance by mode. Without RGB data all modes fall back to
    /// <see cref="Pixels"/> (already Rec.601-blended in that case).
    /// </summary>
    public float[] LuminancePixels(LuminanceMode mode)
    {
        if (Rgb == null || mode == LuminanceMode.Rec601) return Pixels;
        var outPx = new float[Pixels.Length];
        for (int i = 0; i < Pixels.Length; i++)
        {
            float r = Rgb[3 * i], g = Rgb[3 * i + 1], b = Rgb[3 * i + 2];
            float lum = mode switch
            {
                LuminanceMode.Average => (r + g + b) / 3f,
                _ => 0.2126f * r + 0.7152f * g + 0.0722f * b,
            };
            outPx[i] = lum;
        }
        return outPx;
    }

    /// <summary>Applies EXIF orientation so photos from phones come out upright.</summary>
    private GrayImage ApplyOrigin(SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => Transform(Width, Height, (x, y) => (Width - 1 - x, y)),
        SKEncodedOrigin.BottomRight => Transform(Width, Height, (x, y) => (Width - 1 - x, Height - 1 - y)),
        SKEncodedOrigin.BottomLeft => Transform(Width, Height, (x, y) => (x, Height - 1 - y)),
        SKEncodedOrigin.LeftTop => Transform(Height, Width, (x, y) => (y, x)),
        SKEncodedOrigin.RightTop => Transform(Height, Width, (x, y) => (y, Height - 1 - x)),
        SKEncodedOrigin.RightBottom => Transform(Height, Width, (x, y) => (Width - 1 - y, Height - 1 - x)),
        SKEncodedOrigin.LeftBottom => Transform(Height, Width, (x, y) => (Width - 1 - y, x)),
        _ => this,
    };

    /// <summary>Builds a new image where each destination pixel (x,y) reads source pixel map(x,y).</summary>
    private GrayImage Transform(int newW, int newH, Func<int, int, (int X, int Y)> map)
    {
        var data = new float[newW * newH];
        var alpha = Alpha == null ? null : new float[newW * newH];
        var rgb = Rgb == null ? null : new float[newW * newH * 3];
        for (int y = 0; y < newH; y++)
            for (int x = 0; x < newW; x++)
            {
                var (sx, sy) = map(x, y);
                int si = sy * Width + sx;
                data[y * newW + x] = Pixels[si];
                if (alpha != null) alpha[y * newW + x] = Alpha![si];
                if (rgb != null) { rgb[3 * (y * newW + x)] = Rgb![3 * si]; rgb[3 * (y * newW + x) + 1] = Rgb[3 * si + 1]; rgb[3 * (y * newW + x) + 2] = Rgb[3 * si + 2]; }
            }
        return new GrayImage(newW, newH, data, alpha, rgb);
    }

    public GrayImage Rotate90() => Transform(Height, Width, (x, y) => (y, Height - 1 - x));

    /// <summary>Bilinear sample at continuous pixel coordinates (pixel centers at +0.5).</summary>
    public float Sample(double px, double py)
    {
        double fx = Math.Clamp(px - 0.5, 0, Width - 1);
        double fy = Math.Clamp(py - 0.5, 0, Height - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        float tx = (float)(fx - x0), ty = (float)(fy - y0);
        float a = this[x0, y0] + (this[x1, y0] - this[x0, y0]) * tx;
        float b = this[x0, y1] + (this[x1, y1] - this[x0, y1]) * tx;
        return a + (b - a) * ty;
    }

    /// <summary>Bilinear alpha sample, 1 when alpha is unknown.</summary>
    public float SampleAlpha(double px, double py)
    {
        if (Alpha == null) return 1f;
        double fx = Math.Clamp(px - 0.5, 0, Width - 1);
        double fy = Math.Clamp(py - 0.5, 0, Height - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        float tx = (float)(fx - x0), ty = (float)(fy - y0);
        float a = Alpha[y0 * Width + x0] + (Alpha[y0 * Width + x1] - Alpha[y0 * Width + x0]) * tx;
        float b = Alpha[y1 * Width + x0] + (Alpha[y1 * Width + x1] - Alpha[y1 * Width + x0]) * tx;
        return a + (b - a) * ty;
    }

    /// <summary>Mirror-wrapped sample (triangle wave) for seamless cylindrical wraps (Prompt 3).</summary>
    public float SampleMirror(double px, double py)
    {
        double Mirror(double t, int size)
        {
            if (size <= 1) return t;
            double period = 2.0 * size;
            double m = ((t % period) + period) % period;
            return m <= size ? m : period - m;
        }
        return Sample(Mirror(px, Width), py);
    }

    // ------------------------------------------------------------ Prompt 6 ops

    public int[] Histogram(int bins = 256)
    {
        var h = new int[bins];
        foreach (float v in Pixels)
        {
            int idx = Math.Clamp((int)(Math.Clamp(v, 0, 1) * (bins - 1)), 0, bins - 1);
            h[idx]++;
        }
        return h;
    }

    /// <summary>Percentile luminance (0..1) used by auto-levels.</summary>
    public float Percentile(double fraction)
    {
        var sorted = (float[])Pixels.Clone();
        Array.Sort(sorted);
        int idx = Math.Clamp((int)(fraction * (sorted.Length - 1)), 0, sorted.Length - 1);
        return sorted[idx];
    }

    public GrayImage ApplyLevels(float black, float white)
    {
        if (white <= black) return this;
        var px = new float[Pixels.Length];
        for (int i = 0; i < px.Length; i++)
            px[i] = Math.Clamp((Pixels[i] - black) / (white - black), 0, 1);
        var result = WithPixels(px);
        // RGB no longer matches the adjusted luminance; drop it so modes don't reselect stale values.
        return new GrayImage(Width, Height, px, Alpha, null);
    }

    public GrayImage AutoLevels(float clipFraction = 0.005f)
        => ApplyLevels(Percentile(clipFraction), Percentile(1 - clipFraction));

    public GrayImage ApplyContrastBrightness(double contrast, double brightness)
    {
        if (Math.Abs(contrast - 1) < 1e-9 && Math.Abs(brightness) < 1e-9) return this;
        var px = new float[Pixels.Length];
        for (int i = 0; i < px.Length; i++)
            px[i] = (float)Math.Clamp((Pixels[i] - 0.5) * contrast + 0.5 + brightness, 0, 1);
        return new GrayImage(Width, Height, px, Alpha, null);
    }

    /// <summary>Unsharp-style sharpening: out = in + amount·(in − blurred).</summary>
    public GrayImage Sharpen(float amount)
    {
        if (amount <= 0) return this;
        var px = new float[Pixels.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float centre = this[x, y];
                float blur = 0; int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int sx = Math.Clamp(x + dx, 0, Width - 1), sy = Math.Clamp(y + dy, 0, Height - 1);
                        blur += this[sx, sy]; n++;
                    }
                blur /= n;
                px[y * Width + x] = Math.Clamp(centre + amount * (centre - blur), 0, 1);
            }
        return new GrayImage(Width, Height, px, Alpha, null);
    }

    /// <summary>Ordered 4×4 Bayer dithering to <paramref name="levels"/> steps (banding reduction).</summary>
    public GrayImage Dither(int levels = 32)
    {
        if (levels < 2) return this;
        int[,] bayer = { { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 } };
        var px = new float[Pixels.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float v = Pixels[y * Width + x];
                float t = (bayer[y % 4, x % 4] + 0.5f) / 16f - 0.5f; // -0.5..0.5
                float stepped = MathF.Round(v * (levels - 1) + t * 0.9f) / (levels - 1);
                px[y * Width + x] = Math.Clamp(stepped, 0, 1);
            }
        return new GrayImage(Width, Height, px, Alpha, null);
    }

    /// <summary>Crops a pixel rectangle (clamped to the image).</summary>
    public GrayImage Crop(int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, Width - 1); y = Math.Clamp(y, 0, Height - 1);
        w = Math.Clamp(w, 1, Width - x); h = Math.Clamp(h, 1, Height - y);
        return Transform(w, h, (dx, dy) => (x + dx, y + dy));
    }

    /// <summary>
    /// Largest centred crop with the given aspect (w/h), positioned by focal
    /// point (0..1): focal 0.5 centres, 0 pins left/top, 1 pins right/bottom.
    /// </summary>
    public GrayImage CropToAspect(double aspect, double focalX = 0.5, double focalY = 0.5)
    {
        if (aspect <= 0 || !double.IsFinite(aspect)) return this;
        double imgAspect = (double)Width / Height;
        int cw, ch;
        if (imgAspect > aspect) { ch = Height; cw = Math.Max(1, (int)Math.Round(ch * aspect)); }
        else { cw = Width; ch = Math.Max(1, (int)Math.Round(cw / aspect)); }
        int x = (int)Math.Round(Math.Clamp(focalX, 0, 1) * (Width - cw));
        int y = (int)Math.Round(Math.Clamp(focalY, 0, 1) * (Height - ch));
        return Crop(x, y, cw, ch);
    }

    /// <summary>Straightens by <paramref name="degrees"/> (bilinear, edge-extended).</summary>
    public GrayImage RotateDegrees(double degrees)
    {
        if (Math.Abs(degrees) < 1e-6) return this;
        double rad = degrees * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = (Width - 1) / 2.0, cy = (Height - 1) / 2.0;
        var px = new float[Pixels.Length];
        var alpha = Alpha == null ? null : new float[Pixels.Length];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double dx = x - cx, dy = y - cy;
                double sx = cx + dx * cos - dy * sin + 0.5;
                double sy = cy + dx * sin + dy * cos + 0.5;
                px[y * Width + x] = Sample(sx, sy);
                if (alpha != null) alpha[y * Width + x] = SampleAlpha(sx, sy);
            }
        return new GrayImage(Width, Height, px, alpha, null);
    }
}
