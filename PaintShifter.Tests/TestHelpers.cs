using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using PaintShifter.Drawing;

namespace PaintShifter.Tests;

// Small tools shared by the tests
public static class TestHelpers
{
    // A fresh temporary folder for one test
    public static string TempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "PaintShifter.Tests", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    // Image filled with one colour
    public static PixelDocument Filled(int width, int height, Color color)
    {
        var doc = new PixelDocument(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                doc.SetPixel(x, y, color);
        return doc;
    }

    // Number of pixels that are not fully transparent
    public static int Painted(PixelDocument doc)
    {
        int n = 0;
        for (int i = 3; i < doc.Pixels.Length; i += 4)
            if (doc.Pixels[i] > 0) n++;
        return n;
    }

    // Lets the window finish layout and draw a frame (needed before touching it)
    public static void Settle()
    {
        for (int i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    // The real main window with a new empty image, at a fixed size and zoom
    public static (MainWindow Window, DrawingSurface Surface, ScrollViewer Scroller) OpenWindow(int imageSize = 64, int zoom = 8)
    {
        var window = new MainWindow { Width = 1280, Height = 720, WindowState = WindowState.Normal };
        window.Show();
        Settle();

        var surface = window.FindControl<DrawingSurface>("Surface")!;
        surface.Image = LayeredImage.FromDocument(new PixelDocument(imageSize, imageSize));
        window.FindControl<Slider>("ZoomSlider")!.Value = zoom;
        Settle();

        var scroller = window.FindControl<ScrollViewer>("CanvasScroller")!;
        scroller.Offset = default;
        window.UpdateLayout();
        Settle();
        return (window, surface, scroller);
    }

    // ---------- Mouse (sent straight to the drawing surface) ----------

    private static ulong _time = 1;

    public static void MouseDraw(Window window, DrawingSurface surface, params (int X, int Y)[] pixels)
    {
        var mouse = new Avalonia.Input.Pointer(Avalonia.Input.Pointer.GetNextFreeId(), PointerType.Mouse, true);
        Point At((int X, int Y) p) => surface.TranslatePoint(new Point((p.X + 0.5) * surface.Zoom, (p.Y + 0.5) * surface.Zoom), window)!.Value;
        var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);

        surface.RaiseEvent(new PointerPressedEventArgs(surface, mouse, window, At(pixels[0]), _time++, down, KeyModifiers.None));
        foreach (var p in pixels.Skip(1))
            surface.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, surface, mouse, window, At(p), _time++,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
        surface.RaiseEvent(new PointerReleasedEventArgs(surface, mouse, window, At(pixels[^1]), _time++,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        Settle();
    }

    // ---------- Fingers (sent through Avalonia's real touch input, like a touch screen does) ----------

    // Avalonia keeps the raw touch types internal, so we reach them with reflection (tests only)
    public sealed class TouchScreen
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly Window _window;
        private readonly object _device = Activator.CreateInstance(typeof(TouchDevice), true)!;
        private readonly Action<RawInputEventArgs> _input;
        private readonly object _root;
        private readonly ConstructorInfo _ctor = typeof(RawTouchEventArgs).GetConstructors(Any)
            .First(c => c.GetParameters().Length > 4 && c.GetParameters()[4].ParameterType == typeof(Point));
        private static long _nextId = 1000;

        public TouchScreen(Window window)
        {
            _window = window;
            object impl = window.PlatformImpl!;
            _input = (Action<RawInputEventArgs>)impl.GetType().GetProperty("Input", Any)!.GetValue(impl)!;
            _root = impl.GetType().GetProperty("InputRoot", Any)!.GetValue(impl)!;
        }

        public long NewFinger() => _nextId++;

        // point is relative to "relativeTo" (e.g. the drawing surface or the scroll area)
        public void Send(RawPointerEventType kind, long finger, Visual relativeTo, Point point)
        {
            var onWindow = relativeTo.TranslatePoint(point, _window)!.Value;
            var mods = kind == RawPointerEventType.TouchEnd ? RawInputModifiers.None : RawInputModifiers.LeftMouseButton;
            _input((RawInputEventArgs)_ctor.Invoke(new object[] { _device, (ulong)(_time++ * 16), _root, kind, onWindow, mods, finger }));
            Dispatcher.UIThread.RunJobs();
        }

        public void Down(long finger, Visual v, Point p) => Send(RawPointerEventType.TouchBegin, finger, v, p);
        public void Move(long finger, Visual v, Point p) => Send(RawPointerEventType.TouchUpdate, finger, v, p);
        public void Up(long finger, Visual v, Point p) => Send(RawPointerEventType.TouchEnd, finger, v, p);

        // Two fingers start "gap" apart around (cx, cy) and spread to 3× the gap
        public void PinchOut(Visual v, double cx, double cy, double gap = 60)
        {
            long a = NewFinger(), b = NewFinger();
            Down(a, v, new Point(cx - gap / 2, cy));
            Down(b, v, new Point(cx + gap / 2, cy));
            for (int i = 1; i <= 10; i++)
            {
                Move(a, v, new Point(cx - gap / 2 - i * gap / 10, cy));
                Move(b, v, new Point(cx + gap / 2 + i * gap / 10, cy));
            }
            Up(a, v, new Point(cx - gap * 1.5, cy));
            Up(b, v, new Point(cx + gap * 1.5, cy));
            Settle();
        }
    }
}
