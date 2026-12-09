using System;

namespace PaintShifter.Drawing;

// Whole-image operations: rotate, flip, crop, resize (sharp pixels) and copy/paste helpers
public static class ImageOps
{
    public static PixelDocument RotateRight(PixelDocument src)
    {
        var dst = new PixelDocument(src.Height, src.Width) { Dpi = src.Dpi };
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                CopyPixel(src, x, y, dst, src.Height - 1 - y, x);
        return dst;
    }

    public static PixelDocument RotateLeft(PixelDocument src)
    {
        var dst = new PixelDocument(src.Height, src.Width) { Dpi = src.Dpi };
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                CopyPixel(src, x, y, dst, y, src.Width - 1 - x);
        return dst;
    }

    public static PixelDocument FlipHorizontal(PixelDocument src)
    {
        var dst = new PixelDocument(src.Width, src.Height) { Dpi = src.Dpi };
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                CopyPixel(src, x, y, dst, src.Width - 1 - x, y);
        return dst;
    }

    public static PixelDocument FlipVertical(PixelDocument src)
    {
        var dst = new PixelDocument(src.Width, src.Height) { Dpi = src.Dpi };
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                CopyPixel(src, x, y, dst, x, src.Height - 1 - y);
        return dst;
    }

    // Cuts out a rectangle (clipped to the image)
    public static PixelDocument Crop(PixelDocument src, int left, int top, int width, int height)
    {
        left = Math.Clamp(left, 0, src.Width - 1);
        top = Math.Clamp(top, 0, src.Height - 1);
        width = Math.Clamp(width, 1, src.Width - left);
        height = Math.Clamp(height, 1, src.Height - top);

        var dst = new PixelDocument(width, height) { Dpi = src.Dpi };
        for (int y = 0; y < height; y++)
            Array.Copy(src.Pixels, ((top + y) * src.Width + left) * 4, dst.Pixels, y * width * 4, width * 4);
        return dst;
    }

    // Nearest-neighbour resize: every pixel stays sharp (best for sprites)
    public static PixelDocument ResizeSharp(PixelDocument src, int width, int height)
    {
        var dst = new PixelDocument(width, height) { Dpi = src.Dpi };
        for (int y = 0; y < height; y++)
        {
            int sy = Math.Min(src.Height - 1, (int)((y + 0.5) * src.Height / height));
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Min(src.Width - 1, (int)((x + 0.5) * src.Width / width));
                CopyPixel(src, sx, sy, dst, x, y);
            }
        }
        return dst;
    }

    // Draws 'top' onto 'target' at (left, top) with normal alpha blending (used when pasting / moving)
    public static void Stamp(PixelDocument target, PixelDocument piece, int left, int topY)
    {
        for (int y = 0; y < piece.Height; y++)
        {
            int ty = topY + y;
            if (ty < 0 || ty >= target.Height) continue;
            for (int x = 0; x < piece.Width; x++)
            {
                int tx = left + x;
                if (tx < 0 || tx >= target.Width) continue;

                int si = (y * piece.Width + x) * 4;
                int a = piece.Pixels[si + 3];
                if (a == 0) continue;

                int ti = (ty * target.Width + tx) * 4;
                if (a == 255)
                {
                    Array.Copy(piece.Pixels, si, target.Pixels, ti, 4);
                    continue;
                }

                // Blend a semi-transparent pixel over what is below
                double fa = a / 255.0, ba = target.Pixels[ti + 3] / 255.0;
                double outA = fa + ba * (1 - fa);
                for (int c = 0; c < 3; c++)
                    target.Pixels[ti + c] = (byte)Math.Round(
                        (piece.Pixels[si + c] * fa + target.Pixels[ti + c] * ba * (1 - fa)) / outA);
                target.Pixels[ti + 3] = (byte)Math.Round(outA * 255);
            }
        }
    }

    // Makes a rectangle fully transparent
    public static void Clear(PixelDocument doc, int left, int top, int width, int height)
    {
        for (int y = Math.Max(0, top); y < Math.Min(doc.Height, top + height); y++)
            for (int x = Math.Max(0, left); x < Math.Min(doc.Width, left + width); x++)
            {
                int i = (y * doc.Width + x) * 4;
                doc.Pixels[i] = doc.Pixels[i + 1] = doc.Pixels[i + 2] = doc.Pixels[i + 3] = 0;
            }
    }

    private static void CopyPixel(PixelDocument src, int sx, int sy, PixelDocument dst, int dx, int dy) =>
        Array.Copy(src.Pixels, (sy * src.Width + sx) * 4, dst.Pixels, (dy * dst.Width + dx) * 4, 4);
}
