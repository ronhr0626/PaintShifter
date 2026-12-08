using Avalonia.Controls;
using Avalonia.Media;
using PaintShifter.Drawing;

namespace PaintShifter;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Start with an empty transparent 64x64 sprite
        Surface.Document = new PixelDocument(64, 64);
        Surface.Zoom = 8;
        Surface.PenColor = Colors.Black;
        Surface.BrushSize = 1;
    }
}