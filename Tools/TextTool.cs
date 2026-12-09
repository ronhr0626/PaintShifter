using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PaintShifter.Drawing;

namespace PaintShifter.Tools;

// Turns text into pixels in the document (used by the Text tool)
public static class TextTool
{
    // Draws text with its top-left corner at (x, y). Size is in pixels.
    // smooth = false gives sharp pixels (best for pixel fonts and sprites)
    public static void Draw(PixelDocument doc, int x, int y, string text, FontFamily family,
                            double size, bool bold, bool italic, Color color, bool smooth)
    {
        if (string.IsNullOrEmpty(text)) return;

        var typeface = new Typeface(family,
            italic ? FontStyle.Italic : FontStyle.Normal,
            bold ? FontWeight.Bold : FontWeight.Normal);

        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, size, Brushes.White);

        int w = (int)Math.Ceiling(formatted.WidthIncludingTrailingWhitespace) + 2;
        int h = (int)Math.Ceiling(formatted.Height) + 2;
        if (w <= 2 || h <= 2) return;

        // Render white text on a black background; the brightness of each pixel tells how much it is covered
        using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.Black, new Rect(0, 0, w, h)); // a new bitmap is not always empty

            // Sharp: no smoothing at all (pixel fonts stay exact). Smooth: grey edges, no coloured ClearType fringes
            var mode = smooth ? TextRenderingMode.Antialias : TextRenderingMode.Alias;
            using (ctx.PushTextOptions(new TextOptions { TextRenderingMode = mode }))
                ctx.DrawText(formatted, new Point(0, 0));
        }

        var buffer = new byte[w * h * 4];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), buffer.Length, w * 4);
        }
        finally
        {
            handle.Free();
        }

        for (int py = 0; py < h; py++)
        {
            for (int px = 0; px < w; px++)
            {
                int i = (py * w + px) * 4;
                int coverage = (buffer[i] + buffer[i + 1] + buffer[i + 2]) / 3; // white = fully covered
                if (!smooth) coverage = coverage >= 128 ? 255 : 0; // sharp: a pixel is either on or off
                if (coverage == 0) continue;

                int dx = x + px, dy = y + py;
                if (!doc.InBounds(dx, dy)) continue;

                double a = coverage / 255.0 * (color.A / 255.0);
                doc.SetPixel(dx, dy, BlendOver(doc.GetPixel(dx, dy), color, a));
            }
        }
    }

    // Puts 'top' with opacity 'a' over 'bottom' (normal alpha blending)
    private static Color BlendOver(Color bottom, Color top, double a)
    {
        double ba = bottom.A / 255.0;
        double outA = a + ba * (1 - a);
        if (outA <= 0) return Color.FromArgb(0, 0, 0, 0);

        byte Mix(byte t, byte b) => (byte)Math.Round((t * a + b * ba * (1 - a)) / outA);
        return Color.FromArgb((byte)Math.Round(outA * 255), Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }
}
