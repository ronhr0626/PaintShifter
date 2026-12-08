using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering;
using PaintShifter.Tools;

namespace PaintShifter.Drawing;

// Shows the PixelDocument scaled up by Zoom and lets the user draw on it
public class DrawingSurface : Control, ICustomHitTest
{
    private static readonly Color TransparentPixel = Color.FromArgb(0, 0, 0, 0);

    private PixelDocument? _doc;
    private WriteableBitmap? _bitmap;
    private int _zoom = 8;

    private bool _drawing;
    private bool _erasing;
    private int _lastX, _lastY;

    public Color PenColor { get; set; } = Colors.Black;
    public int BrushSize { get; set; } = 1;
    public ToolType Tool { get; set; } = ToolType.Pencil;

    public PixelDocument? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            _bitmap = null; // new size -> new bitmap
            UpdateSize();
            Refresh();
        }
    }

    public int Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 1, 64);
            UpdateSize();
            InvalidateVisual();
        }
    }

    public DrawingSurface()
    {
        // No smoothing when scaling up -> crisp pixel art
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    // Make the whole area clickable, also where pixels are transparent
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private void UpdateSize()
    {
        if (_doc == null) return;
        Width = _doc.Width * _zoom;
        Height = _doc.Height * _zoom;
    }

    // Copies the document pixels into the on-screen bitmap
    public void Refresh()
    {
        if (_doc == null) return;

        _bitmap ??= new WriteableBitmap(
            new PixelSize(_doc.Width, _doc.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using (var fb = _bitmap.Lock())
        {
            int rowBytes = _doc.Width * 4;
            for (int y = 0; y < _doc.Height; y++)
                Marshal.Copy(_doc.Pixels, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_bitmap == null || _doc == null) return;

        context.DrawImage(_bitmap,
            new Rect(0, 0, _doc.Width, _doc.Height),
            new Rect(0, 0, Bounds.Width, Bounds.Height));
    }

    // ---------- Mouse input ----------

    private Color CurrentColor => _erasing ? TransparentPixel : PenColor;

    // Screen position -> pixel coordinate in the document
    private (int X, int Y) ToPixel(Point p) =>
        ((int)Math.Floor(p.X / _zoom), (int)Math.Floor(p.Y / _zoom));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_doc == null) return;

        var props = e.GetCurrentPoint(this).Properties;
        if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed) return;

        // Right mouse always erases, left mouse uses the selected tool
        _erasing = props.IsRightButtonPressed || Tool == ToolType.Eraser;
        _drawing = true;

        var (x, y) = ToPixel(e.GetPosition(this));
        DrawingTools.Stamp(_doc, x, y, BrushSize, CurrentColor);
        _lastX = x;
        _lastY = y;

        Refresh();
        e.Pointer.Capture(this); // keep getting moves even outside the control
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_drawing || _doc == null) return;

        var (x, y) = ToPixel(e.GetPosition(this));
        if (x == _lastX && y == _lastY) return;

        DrawingTools.Line(_doc, _lastX, _lastY, x, y, BrushSize, CurrentColor);
        _lastX = x;
        _lastY = y;

        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drawing = false;
        e.Pointer.Capture(null);
    }
}