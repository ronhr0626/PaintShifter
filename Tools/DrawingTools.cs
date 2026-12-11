using System;
using System.Collections.Generic;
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
    public static void Line(PixelDocument doc, int x0, int y0, int x1, int y1, int size, Color color) =>
        Line(doc, x0, y0, x1, y1, size, size, color);

    // Same, but the brush size goes smoothly from startSize to endSize (pen pressure)
    public static void Line(PixelDocument doc, int x0, int y0, int x1, int y1, int startSize, int endSize, Color color)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        int steps = Math.Max(dx, -dy);
        int step = 0;

        while (true)
        {
            int size = steps == 0 ? endSize
                : (int)Math.Round(startSize + (endSize - startSize) * (double)step / steps);
            Stamp(doc, x0, y0, size, color);
            step++;
            if (x0 == x1 && y0 == y1) break;

            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    // Bucket fill: replaces the connected area of the same colour (4 directions)
    public static void FloodFill(PixelDocument doc, int x, int y, Color color)
    {
        if (!doc.InBounds(x, y)) return;

        var target = doc.GetPixel(x, y);
        if (SameColor(target, color)) return; // nothing to do

        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));

        while (stack.Count > 0)
        {
            var (px, py) = stack.Pop();
            if (!doc.InBounds(px, py)) continue;
            if (!SameColor(doc.GetPixel(px, py), target)) continue;

            doc.SetPixel(px, py, color);

            stack.Push((px + 1, py));
            stack.Push((px - 1, py));
            stack.Push((px, py + 1));
            stack.Push((px, py - 1));
        }
    }

    // All fully transparent pixels count as the same colour
    private static bool SameColor(Color a, Color b) =>
        (a.A == 0 && b.A == 0) || a == b;
}
