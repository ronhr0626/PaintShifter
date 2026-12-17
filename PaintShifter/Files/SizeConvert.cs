using System;
using PaintShifter.Drawing;

namespace PaintShifter.Files;

// How the image is placed when the new size has another shape (e.g. a square sprite to 16:9)
public enum FitMode
{
    Fit,     // whole image visible, transparent edges
    Fill,    // fills the whole area, the parts that stick out are cut off
    Stretch  // stretched to the exact size (can look squeezed)
}

public record SizePreset(string Group, string Name, int Width, int Height)
{
    public override string ToString() => $"{Group}: {Name} – {Width} × {Height}";
}

// Converts an image to a new size: screen sizes, icons, pixel-perfect scaling
public static class SizeConvert
{
    public static readonly SizePreset[] Presets =
    {
        new("Screen", "HD 720p", 1280, 720),
        new("Screen", "Full HD 1080p", 1920, 1080),
        new("Screen", "QHD 1440p", 2560, 1440),
        new("Screen", "4K UHD", 3840, 2160),
        new("Screen", "Ultrawide", 3440, 1440),
        new("Phone", "Portrait 1080p", 1080, 1920),
        new("Phone", "Landscape 1080p", 1920, 1080),
        new("Social", "Square post", 1080, 1080),
        new("Social", "Story", 1080, 1920),
        new("Game", "Steam capsule", 460, 215),
        new("Game", "Steam header", 920, 430),
        new("Icon", "16", 16, 16),
        new("Icon", "32", 32, 32),
        new("Icon", "48", 48, 48),
        new("Icon", "64", 64, 64),
        new("Icon", "128", 128, 128),
        new("Icon", "256", 256, 256),
        new("Icon", "512", 512, 512),
        new("Sprite", "Tile 8", 8, 8),
        new("Sprite", "Tile 16", 16, 16),
        new("Sprite", "Tile 32", 32, 32),
        new("Sprite", "Tile 64", 64, 64)
    };

    // Scales 'src' to exactly width × height.
    // smooth = soft scaling (photos). wholeSteps = only ×2, ×3… or ½, ⅓… so sprite pixels stay even.
    public static PixelDocument ToSize(PixelDocument src, int width, int height, FitMode mode, bool smooth, bool wholeSteps)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        if (mode == FitMode.Stretch)
            return Scale(src, width, height, smooth);

        double sx = (double)width / src.Width, sy = (double)height / src.Height;
        double scale = mode == FitMode.Fit ? Math.Min(sx, sy) : Math.Max(sx, sy);
        if (wholeSteps && !smooth) scale = WholeStep(scale, mode);

        int w = Math.Max(1, (int)Math.Round(src.Width * scale));
        int h = Math.Max(1, (int)Math.Round(src.Height * scale));
        var scaled = Scale(src, w, h, smooth);

        // Place the scaled image centred on a transparent canvas of the target size.
        // For Fill the image is bigger than the canvas, so the edges are cut off.
        var result = new PixelDocument(width, height) { Dpi = src.Dpi };
        ImageOps.Stamp(result, scaled, (width - w) / 2, (height - h) / 2);
        return result;
    }

    // Nearest "clean" scale: 1, 2, 3… when growing, 1/2, 1/3… when shrinking
    private static double WholeStep(double scale, FitMode mode)
    {
        if (scale >= 1)
            return mode == FitMode.Fit ? Math.Max(1, Math.Floor(scale)) : Math.Ceiling(scale);

        double divisor = mode == FitMode.Fit ? Math.Ceiling(1 / scale) : Math.Max(1, Math.Floor(1 / scale));
        return 1 / divisor;
    }

    private static PixelDocument Scale(PixelDocument src, int w, int h, bool smooth)
    {
        if (w == src.Width && h == src.Height) return src;
        return smooth ? ImageFiles.ResizeSmooth(src, w, h) : ImageOps.ResizeSharp(src, w, h);
    }
}
