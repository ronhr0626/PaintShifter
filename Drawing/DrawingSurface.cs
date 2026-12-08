using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering;
using PaintShifter.History;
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

    public UndoStack History { get; } = new();

    // Raised when the picker tool reads a colour from the image
    public event Action<Color>? ColorPicked;

    // Raised whenever the pixels change (drawing, fill, undo, redo) - used for the * in the title
    public event Action? DocumentChanged;

    public PixelDocument? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            _bitmap = null; // new size -> new bitmap
            History.Clear();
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

    // ---------- Undo / redo ----------

    public void Undo()
    {
        if (_doc != null && History.Undo(_doc))
        {
            Refresh();
            DocumentChanged?.Invoke();
        }
    }

    public void Redo()
    {
        if (_doc != null && History.Redo(_doc))
        {
            Refresh();
            DocumentChanged?.Invoke();
        }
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
        bool left = props.IsLeftButtonPressed;
        bool right = props.IsRightButtonPressed;
        if (!left && !right) return;

        var (x, y) = ToPixel(e.GetPosition(this));
        e.Handled = true;

        // Picker: read the colour, change nothing
        if (left && Tool == ToolType.Picker)
        {
            if (_doc.InBounds(x, y))
            {
                var picked = _doc.GetPixel(x, y);
                if (picked.A > 0) ColorPicked?.Invoke(picked); // ignore transparent pixels
            }
            return;
        }

        // Everything below changes the image -> save a snapshot first
        History.Push(_doc);
        DocumentChanged?.Invoke();

        // Bucket fill
        if (left && Tool == ToolType.Fill)
        {
            DrawingTools.FloodFill(_doc, x, y, PenColor);
            Refresh();
            return;
        }

        // Pencil / eraser. Right mouse always erases
        _erasing = right || Tool == ToolType.Eraser;
        _drawing = true;

        DrawingTools.Stamp(_doc, x, y, BrushSize, CurrentColor);
        _lastX = x;
        _lastY = y;

        Refresh();
        e.Pointer.Capture(this); // keep getting moves even outside the control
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
