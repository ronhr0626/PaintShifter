using Avalonia.Media;

namespace PaintShifter.Drawing;

// Holds the actual image: 4 bytes per pixel (R, G, B, A). Alpha 0 = transparent
public class PixelDocument
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    // Print resolution (dots per inch). Only affects printing / physical size, not the pixels
    public int Dpi { get; set; } = 96;

    public PixelDocument(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4]; // all zeros = fully transparent
    }

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public Color GetPixel(int x, int y)
    {
        int i = (y * Width + x) * 4;
        return Color.FromArgb(Pixels[i + 3], Pixels[i], Pixels[i + 1], Pixels[i + 2]);
    }

    public void SetPixel(int x, int y, Color c)
    {
        if (!InBounds(x, y)) return;

        int i = (y * Width + x) * 4;
        Pixels[i] = c.R;
        Pixels[i + 1] = c.G;
        Pixels[i + 2] = c.B;
        Pixels[i + 3] = c.A;
    }
}
