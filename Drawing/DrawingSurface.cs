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
    public ShapeMode ShapeMode { get; set; } = ShapeMode.Outline;

    // Shape being dragged: start point + copy of the pixels before the shape (for live preview)
    private bool _shaping;
    private int _shapeX0, _shapeY0;
    private byte[]? _shapeBase;

    public UndoStack History { get; } = new();

    // Raised when the picker tool reads a colour from the image
    public event Action<Color>? ColorPicked;

    // Zoom tool: click (+1 in / -1 out) at a screen point, or drag a box to zoom into
    public event Action<Point, int>? ZoomClickRequested;   // point in this control's coordinates
    public event Action<Rect>? ZoomRectRequested;           // rectangle in image pixels

    private bool _zoomDragging;
    private Point _zoomStart, _zoomEnd;

    // Raised when the Text tool clicks on the image (pixel position)
    public event Action<int, int>? TextClicked;

    // Live preview (used by the Text tool): pixels from before the preview started
    private byte[]? _previewBase;
    public bool HasPreview => _previewBase != null;

    public void BeginPreview()
    {
        if (_doc == null || _previewBase != null) return;
        _previewBase = (byte[])_doc.Pixels.Clone();
    }

    // Puts back the original pixels and lets 'draw' paint the preview on top
    public void UpdatePreview(Action<PixelDocument> draw)
    {
        if (_doc == null || _previewBase == null) return;
        Array.Copy(_previewBase, _doc.Pixels, _previewBase.Length);
        draw(_doc);
        Refresh();
    }

    // Keeps the preview as real pixels (one undo step)
    public void CommitPreview()
    {
        if (_doc == null || _previewBase == null) return;
        History.PushSnapshot(_previewBase);
        _previewBase = null;
        DocumentChanged?.Invoke();
    }

    // Throws the preview away
    public void CancelPreview()
    {
        if (_doc == null || _previewBase == null) return;
        Array.Copy(_previewBase, _doc.Pixels, _previewBase.Length);
        _previewBase = null;
        Refresh();
    }

    // Raised whenever the pixels change (drawing, fill, undo, redo) - used for the * in the title
    public event Action? DocumentChanged;

    public PixelDocument? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            _bitmap = null; // new size -> new bitmap
            _previewBase = null;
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

        // Dashed box while dragging with the zoom tool (black + white so it shows on any colour)
        if (_zoomDragging)
        {
            var box = new Rect(_zoomStart, _zoomEnd).Normalize();
            context.DrawRectangle(null, new Pen(Brushes.Black, 1), box);
            context.DrawRectangle(null, new Pen(Brushes.White, 1, new DashStyle(new double[] { 4, 4 }, 0)), box);
        }
    }

    // ---------- Undo / redo ----------

    public void Undo()
    {
        CancelPreview(); // a half-finished text preview is thrown away first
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

        // Zoom tool: start a zoom box (left) or zoom out (right)
        if (Tool == ToolType.Zoom)
        {
            if (right)
            {
                ZoomClickRequested?.Invoke(e.GetPosition(this), -1);
            }
            else
            {
                _zoomDragging = true;
                _zoomStart = _zoomEnd = e.GetPosition(this);
                e.Pointer.Capture(this);
            }
            return;
        }

        // Text tool: tell the window where the text should go
        if (left && Tool == ToolType.Text)
        {
            TextClicked?.Invoke(x, y);
            return;
        }

        // Everything below changes the image -> save a snapshot first
        History.Push(_doc);
        DocumentChanged?.Invoke();

        // Shapes: remember where we started, draw the preview while dragging
        if (left && ShapeTools.IsShape(Tool))
        {
            _shaping = true;
            _shapeX0 = x;
            _shapeY0 = y;
            _shapeBase = (byte[])_doc.Pixels.Clone();
            DrawShapePreview(x, y, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            e.Pointer.Capture(this);
            return;
        }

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

        if (_zoomDragging)
        {
            _zoomEnd = e.GetPosition(this);
            InvalidateVisual(); // redraw the dashed zoom box
            return;
        }

        if (_shaping && _doc != null)
        {
            var (sx, sy) = ToPixel(e.GetPosition(this));
            DrawShapePreview(sx, sy, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (!_drawing || _doc == null) return;

        var (x, y) = ToPixel(e.GetPosition(this));
        if (x == _lastX && y == _lastY) return;

        DrawingTools.Line(_doc, _lastX, _lastY, x, y, BrushSize, CurrentColor);
        _lastX = x;
        _lastY = y;

        Refresh();
    }

    // Puts back the pixels from before the shape, then draws the shape to the current mouse position
    private void DrawShapePreview(int x, int y, bool shift)
    {
        if (_doc == null || _shapeBase == null) return;

        Array.Copy(_shapeBase, _doc.Pixels, _shapeBase.Length);
        if (shift) (x, y) = ShapeTools.Constrain(Tool, _shapeX0, _shapeY0, x, y);
        ShapeTools.Draw(_doc, Tool, ShapeMode, _shapeX0, _shapeY0, x, y, BrushSize, PenColor);
        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (_zoomDragging)
        {
            _zoomDragging = false;
            e.Pointer.Capture(null);
            InvalidateVisual();

            var box = new Rect(_zoomStart, _zoomEnd).Normalize();
            if (box.Width < 6 && box.Height < 6)
                ZoomClickRequested?.Invoke(_zoomEnd, +1); // just a click: zoom in one step
            else
                ZoomRectRequested?.Invoke(new Rect(box.X / _zoom, box.Y / _zoom, box.Width / _zoom, box.Height / _zoom));
            return;
        }

        _shaping = false;     // the last preview stays as the final shape
        _shapeBase = null;
        _drawing = false;
        e.Pointer.Capture(null);
    }
}
