using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using PaintShifter.Drawing;
using PaintShifter.Tools;
using Xunit;
using static PaintShifter.Tests.TestHelpers;

namespace PaintShifter.Tests;

// Touch screen tests use Avalonia's real touch input.
// NOTE: pen pressure is only tested as maths here – it has not been tried with a real pen yet
public class PenAndTouchTests
{
    [Theory]
    [InlineData(8, 0.0f, 1)]   // never thinner than 1 pixel
    [InlineData(8, 0.25f, 2)]
    [InlineData(8, 0.5f, 4)]
    [InlineData(8, 1.0f, 8)]   // full pressure = Brush size
    [InlineData(1, 0.1f, 1)]
    public void Pen_pressure_sets_the_brush_size(int brush, float pressure, int expected)
    {
        Assert.Equal(expected, DrawingSurface.PressureSize(brush, pressure));
    }

    [Fact]
    public void Line_gets_thicker_from_start_to_end()
    {
        var doc = new PixelDocument(64, 32);
        DrawingTools.Line(doc, 5, 16, 55, 16, 1, 9, Colors.Black);

        int Column(int x) => Enumerable.Range(0, 32).Count(y => doc.GetPixel(x, y).A > 0);
        Assert.True(Column(6) < Column(30));
        Assert.True(Column(30) < Column(54));
    }

    private static void FingerMode(MainWindow window, bool fingerDraws)
    {
        var box = window.FindControl<ComboBox>("FingerModeBox")!;
        box.SelectedIndex = fingerDraws ? 0 : 1; // change it twice so the event always fires
        Settle();
        box.SelectedIndex = fingerDraws ? 1 : 0;
        Settle();
    }

    [AvaloniaFact]
    public void Finger_draws_on_the_image_and_does_not_zoom()
    {
        var (window, surface, _) = OpenWindow();
        FingerMode(window, fingerDraws: true);
        var touch = new TouchScreen(window);
        int zoom = surface.Zoom;

        long f = touch.NewFinger();
        touch.Down(f, surface, new Point(100, 100));
        for (int i = 1; i <= 10; i++) touch.Move(f, surface, new Point(100 + i * 20, 100));
        touch.Up(f, surface, new Point(300, 100));
        Settle();

        Assert.True(Painted(surface.Document!) > 10);
        Assert.Equal(zoom, surface.Zoom);
        window.Close();
    }

    [AvaloniaFact]
    public void Two_fingers_on_the_image_never_zoom_in_finger_draws_mode()
    {
        var (window, surface, _) = OpenWindow();
        FingerMode(window, fingerDraws: true);
        int zoom = surface.Zoom;

        new TouchScreen(window).PinchOut(surface, surface.Bounds.Width / 2, surface.Bounds.Height / 2);

        Assert.Equal(zoom, surface.Zoom);
        window.Close();
    }

    [AvaloniaFact]
    public void Pinch_on_the_grey_area_zooms_in()
    {
        var (window, surface, scroller) = OpenWindow(zoom: 4);
        FingerMode(window, fingerDraws: true);
        int zoom = surface.Zoom;

        // Left of the image, inside the canvas area
        var imageLeft = surface.TranslatePoint(new Point(0, 0), scroller)!.Value;
        Assert.True(imageLeft.X > 120, "Test needs grey space left of the image");
        new TouchScreen(window).PinchOut(scroller, imageLeft.X / 2, imageLeft.Y + 100, gap: 40);

        Assert.True(surface.Zoom > zoom, $"Zoom stayed {surface.Zoom}");
        Assert.Equal(0, Painted(surface.Document!));
        window.Close();
    }

    [AvaloniaFact]
    public void Move_mode_fingers_never_draw_but_pinch_zooms()
    {
        var (window, surface, _) = OpenWindow(zoom: 4);
        FingerMode(window, fingerDraws: false);
        int zoom = surface.Zoom;

        new TouchScreen(window).PinchOut(surface, surface.Bounds.Width / 2, surface.Bounds.Height / 2);

        Assert.True(surface.Zoom > zoom);
        Assert.Equal(0, Painted(surface.Document!));
        window.Close();
    }
}
