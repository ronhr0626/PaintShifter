using System;
using Avalonia.Media;
using PaintShifter.Drawing;

namespace PaintShifter.Tools;

// Pixel operations used by the tools
public static class DrawingTools
{
    // Paints a round brush of the given size centred on (cx, cy)
    public static void Stamp(PixelDocument doc, int cx, int cy, int size, Color color)
    {
        if (size <= 1)
        {
            doc.SetPixel(cx, cy, color);
            return;
        }

        int half = size / 2;
        double r = size / 2.0;
        double offset = size % 2 == 0 ? 0.5 : 0.0; // even sizes have no centre pixel

        for (int dy = -half; dy < size - half; dy++)
        {
            for (int dx = -half; dx < size - half; dx++)
            {
                double px = dx + offset;
                double py = dy + offset;
                if (px * px + py * py <= r * r)
                    doc.SetPixel(cx + dx, cy + dy, color);
            }
        }
    }

    // Stamps along a straight line so fast mouse moves leave no gaps (Bresenham)
    public static void Line(PixelDocument doc, int x0, int y0, int x1, int y1, int size, Color color)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;

        while (true)
        {
            Stamp(doc, x0, y0, size, color);
            if (x0 == x1 && y0 == y1) break;

            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }
}