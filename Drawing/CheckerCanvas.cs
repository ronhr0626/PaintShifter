using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintShifter.Drawing;

// Draws the classic grey/white checkerboard that represents transparency
public class CheckerCanvas : Control
{
    public int CellSize { get; set; } = 8;

    private static readonly IBrush Light = new SolidColorBrush(Color.FromRgb(255, 255, 255));
    private static readonly IBrush Dark = new SolidColorBrush(Color.FromRgb(204, 204, 204));

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width;
        double h = Bounds.Height;

        // Fill everything light, then paint every other cell dark
        context.FillRectangle(Light, new Rect(0, 0, w, h));

        for (int y = 0; y * CellSize < h; y++)
        {
            for (int x = 0; x * CellSize < w; x++)
            {
                if ((x + y) % 2 == 1)
                    context.FillRectangle(Dark, new Rect(x * CellSize, y * CellSize, CellSize, CellSize));
            }
        }
    }
}
