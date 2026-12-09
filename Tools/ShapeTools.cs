using System;
using Avalonia.Media;
using PaintShifter.Drawing;

namespace PaintShifter.Tools;

// Draws lines, rectangles, ellipses and triangles into a PixelDocument (sharp pixels, no smoothing)
public static class ShapeTools
{
    public static bool IsShape(ToolType tool) =>
        tool is ToolType.Line or ToolType.Rectangle or ToolType.Ellipse or ToolType.Triangle;

    // Shift held: perfect square / circle / equal-sided triangle, or lines locked to 45 degree steps
    public static (int X, int Y) Constrain(ToolType tool, int x0, int y0, int x1, int y1)
    {
        int dx = x1 - x0, dy = y1 - y0;

        if (tool == ToolType.Line)
        {
            double angle = Math.Atan2(dy, dx);
            double snapped = Math.Round(angle / (Math.PI / 4)) * (Math.PI / 4);
            double length = Math.Sqrt(dx * dx + dy * dy);
            return (x0 + (int)Math.Round(Math.Cos(snapped) * length),
                    y0 + (int)Math.Round(Math.Sin(snapped) * length));
        }

        int size = Math.Max(Math.Abs(dx), Math.Abs(dy));
        return (x0 + Math.Sign(dx == 0 ? 1 : dx) * size, y0 + Math.Sign(dy == 0 ? 1 : dy) * size);
    }

    public static void Draw(PixelDocument doc, ToolType tool, ShapeMode mode,
                            int x0, int y0, int x1, int y1, int size, Color color)
    {
        switch (tool)
        {
            case ToolType.Line:
                DrawingTools.Line(doc, x0, y0, x1, y1, size, color);
                break;

            case ToolType.Rectangle:
                var (l, t, r, b) = Box(x0, y0, x1, y1);
                if (mode == ShapeMode.Fill)
                    FillPolygon(doc, new[] { (l, t), (r, t), (r, b), (l, b) }, color);
                else
                    Polyline(doc, new[] { (l, t), (r, t), (r, b), (l, b) }, true, size, color);
                break;

            case ToolType.Ellipse:
                if (mode == ShapeMode.Fill) FillEllipse(doc, x0, y0, x1, y1, color);
                else OutlineEllipse(doc, x0, y0, x1, y1, size, color);
                break;

            case ToolType.Triangle:
                var (tl, tt, tr, tb) = Box(x0, y0, x1, y1);
                var points = new[] { ((tl + tr) / 2, tt), (tr, tb), (tl, tb) }; // tip in the middle at the top
                if (mode == ShapeMode.Fill) FillPolygon(doc, points, color);
                else Polyline(doc, points, true, size, color);
                break;
        }
    }

    // Left, top, right, bottom from two corners in any order
    private static (int L, int T, int R, int B) Box(int x0, int y0, int x1, int y1) =>
        (Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));

    private static void Polyline(PixelDocument doc, (int X, int Y)[] pts, bool closed, int size, Color color)
    {
        int count = closed ? pts.Length : pts.Length - 1;
        for (int i = 0; i < count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Length];
            DrawingTools.Line(doc, a.X, a.Y, b.X, b.Y, size, color);
        }
    }

    // Outline ellipse: walk around it in small angle steps and connect the points with lines
    private static void OutlineEllipse(PixelDocument doc, int x0, int y0, int x1, int y1, int size, Color color)
    {
        var (l, t, r, b) = Box(x0, y0, x1, y1);
        double cx = (l + r) / 2.0, cy = (t + b) / 2.0;
        double rx = (r - l) / 2.0, ry = (b - t) / 2.0;

        int steps = Math.Max(16, (int)(Math.PI * (rx + ry) * 2));
        int px = (int)Math.Round(cx + rx), py = (int)Math.Round(cy);
        for (int i = 1; i <= steps; i++)
        {
            double a = 2 * Math.PI * i / steps;
            int nx = (int)Math.Round(cx + rx * Math.Cos(a));
            int ny = (int)Math.Round(cy + ry * Math.Sin(a));
            DrawingTools.Line(doc, px, py, nx, ny, size, color);
            px = nx;
            py = ny;
        }
    }

    // Filled ellipse: for every row, fill between the left and right edge
    private static void FillEllipse(PixelDocument doc, int x0, int y0, int x1, int y1, Color color)
    {
        var (l, t, r, b) = Box(x0, y0, x1, y1);
        double cx = (l + r) / 2.0, cy = (t + b) / 2.0;
        double rx = (r - l) / 2.0 + 0.5, ry = (b - t) / 2.0 + 0.5;

        for (int y = t; y <= b; y++)
        {
            double dy = (y - cy) / ry;
            if (dy * dy > 1) continue;
            double half = rx * Math.Sqrt(1 - dy * dy);
            int from = (int)Math.Ceiling(cx - half), to = (int)Math.Floor(cx + half);
            for (int x = from; x <= to; x++) doc.SetPixel(x, y, color);
        }
    }

    // Filled convex polygon (rectangle, triangle): for every row, fill between the
    // leftmost and rightmost edge crossing. Points are treated as pixel centres
    private static void FillPolygon(PixelDocument doc, (int X, int Y)[] pts, Color color)
    {
        int top = int.MaxValue, bottom = int.MinValue;
        foreach (var p in pts) { top = Math.Min(top, p.Y); bottom = Math.Max(bottom, p.Y); }

        for (int y = top; y <= bottom; y++)
        {
            double left = double.MaxValue, right = double.MinValue;

            for (int i = 0; i < pts.Length; i++)
            {
                var a = pts[i];
                var c = pts[(i + 1) % pts.Length];
                if (y < Math.Min(a.Y, c.Y) || y > Math.Max(a.Y, c.Y)) continue;

                if (a.Y == c.Y)
                {
                    // Horizontal edge: the whole edge is on this row
                    left = Math.Min(left, Math.Min(a.X, c.X));
                    right = Math.Max(right, Math.Max(a.X, c.X));
                }
                else
                {
                    double x = a.X + (double)(y - a.Y) / (c.Y - a.Y) * (c.X - a.X);
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }

            if (left > right) continue;
            for (int x = (int)Math.Round(left); x <= (int)Math.Round(right); x++) doc.SetPixel(x, y, color);
        }
    }
}
