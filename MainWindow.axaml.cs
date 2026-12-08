using Avalonia.Controls;
using Avalonia.Media;
using PaintShifter.Drawing;

namespace PaintShifter;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var doc = new PixelDocument(64, 64);

        // Test: red diagonal + blue square so we can see real pixels
        for (int i = 0; i < 64; i++)
            doc.SetPixel(i, i, Colors.Red);

        for (int y = 10; y < 20; y++)
            for (int x = 40; x < 50; x++)
                doc.SetPixel(x, y, Colors.Blue);

        Surface.Document = doc;
        Surface.Zoom = 8;
    }
}