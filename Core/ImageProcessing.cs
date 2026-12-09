namespace LithophaneGUI.Core;

/// <summary>
/// The Prompt-6 image pipeline: luminance reselection, manual crop,
/// straighten rotation, levels/auto-contrast, contrast/brightness,
/// sharpening and dithering. Applied once per generation (the same settings
/// therefore apply to every image in a batch — Prompt 6 "batch").
/// Alpha is *not* baked here; <see cref="HeightMap"/> honours
/// <see cref="LithophaneSettings.AlphaMode"/> when sampling.
/// </summary>
public static class ImageProcessing
{
    public static GrayImage Apply(GrayImage img, LithophaneSettings s)
    {
        GrayImage cur = img;

        // 1. Luminance weights (needs RGB from load time).
        var lum = cur.LuminancePixels(s.LuminanceMode);
        if (!ReferenceEquals(lum, cur.Pixels))
            cur = new GrayImage(cur.Width, cur.Height, lum, cur.Alpha, cur.Rgb);

        // 2. Manual crop (fractions of the image).
        if (s.CropEnabled)
        {
            int x = (int)Math.Round(Math.Clamp(s.CropX, 0, 0.99) * cur.Width);
            int y = (int)Math.Round(Math.Clamp(s.CropY, 0, 0.99) * cur.Height);
            int w = Math.Max(1, (int)Math.Round(Math.Clamp(s.CropW, 0.01, 1) * cur.Width));
            int h = Math.Max(1, (int)Math.Round(Math.Clamp(s.CropH, 0.01, 1) * cur.Height));
            cur = cur.Crop(x, y, Math.Min(w, cur.Width - x), Math.Min(h, cur.Height - y));
        }

        // 3. Straighten.
        if (Math.Abs(s.ImageRotationDegrees) > 1e-6)
            cur = cur.RotateDegrees(Math.Clamp(s.ImageRotationDegrees, -45, 45));

        // 4. Levels / auto contrast.
        if (s.AutoContrast)
            cur = cur.AutoLevels();
        else if (s.LevelsBlack > 0 || s.LevelsWhite < 1)
            cur = cur.ApplyLevels((float)Math.Clamp(s.LevelsBlack, 0, 0.99), (float)Math.Clamp(s.LevelsWhite, 0.01, 1));

        // 5. Contrast / brightness.
        if (Math.Abs(s.Contrast - 1) > 1e-9 || Math.Abs(s.Brightness) > 1e-9)
            cur = cur.ApplyContrastBrightness(Math.Clamp(s.Contrast, 0.1, 4), Math.Clamp(s.Brightness, -0.5, 0.5));

        // 6. Sharpen, then optional dithering (dither last so it isn't smoothed away).
        if (s.SharpenAmount > 0)
            cur = cur.Sharpen((float)Math.Clamp(s.SharpenAmount, 0, 3));
        if (s.Dither)
            cur = cur.Dither(32);

        return cur;
    }

    /// <summary>
    /// Alpha-aware luminance: returns null when the pixel is treated as
    /// transparent (caller substitutes flat/full thickness). With
    /// BlendWhite the blended luminance is returned unchanged.
    /// </summary>
    public static float? AlphaLuminance(GrayImage img, double px, double py, LithophaneSettings s)
    {
        float lum = img.Sample(px, py);
        if (s.AlphaMode == AlphaMode.BlendWhite) return lum;
        float a = img.SampleAlpha(px, py);
        if (a >= 0.999f) return lum;
        // Fully transparent handled by caller; partially transparent blends toward the chosen extreme.
        return s.AlphaMode == AlphaMode.TransparentFull
            ? lum * a // toward black => full thickness after inversion in HeightMap
            : lum * a + (1 - a); // toward white => flat
    }
}
