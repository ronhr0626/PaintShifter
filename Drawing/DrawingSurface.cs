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

// Shows the PixelDocument scaled up by Zoom and lets the user draw on it.
// Also handles selection (select, move, paste), the pixel grid and live previews.
public class DrawingSurface : Control, ICustomHitTest
{
    private static readonly Color TransparentPixel = Color.FromArgb(0, 0, 0, 0);

    private PixelDocument? _doc;
    private WriteableBitmap? _bitmap;
    private int _zoom = 8;

    // Pencil / eraser stroke
    private bool _drawing;
    private bool _erasing;
    private int _lastX, _lastY;

    public Color PenColor { get; set; } = Colors.Black;
    public int BrushSize { get; set; } = 1;
    public ToolType Tool { get; set; } = ToolType.Pencil;
    public ShapeMode ShapeMode { get; set; } = ShapeMode.Outline;

    // Pixel grid (shown from zoom 4x and up)
    private bool _showGrid;
    public bool ShowGrid
    {
        get => _showGrid;
        set { _showGrid = value; InvalidateVisual(); }
    }

    public UndoStack History { get; } = new();

    // ---------- Events for the window ----------

    public event Action<Color>? ColorPicked;               // picker tool read a colour
    public event Action<Point, int>? ZoomClickRequested;    // zoom tool click (+1 in / -1 out)
    public event Action<Rect>? ZoomRectRequested;           // zoom tool box, in image pixels
    public event Action<int, int>? TextClicked;             // text tool click, in image pixels
    public event Action<int, int>? PixelHovered;            // mouse position in image pixels (for the status bar)
    public event Action? DocumentChanged;                   // pixels changed (title gets a *)
    public event Action? DocumentResized;                   // image size changed (rotate / crop / resize / undo)
    public event Action? SelectionChanged;                  // selection made, moved or removed

    // ---------- Shapes and zoom box ----------

    private bool _shaping;
    private int _shapeX0, _shapeY0;
    private byte[]? _shapeBase;

    private bool _zoomDragging;
    private Point _zoomStart, _zoomEnd;

    // ---------- Selection ----------

    // Selected rectangle in image pixels (null = nothing selected)
    public PixelRect? Selection { get; private set; }

    private bool _selecting;            // dragging out a new selection
    private int _selX0, _selY0;

    // A "floating" piece is a selection that has been lifted off the image (moved or pasted).
    // It is drawn on top of _floatBase until it is dropped.
    private PixelDocument? _floating;
    private byte[]? _floatBase;
    private bool _movingFloat;
    private int _floatX, _floatY;       // top-left of the floating piece
    private int _grabX, _grabY;         // where in the piece the mouse grabbed it

    public bool HasFloating => _floating != null;

    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross);
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);

    // ---------- Text preview ----------

    private Snapshot? _previewBase;
    public bool HasPreview => _previewBase != null;

    public PixelDocument? Document
    {
        get => _doc;
        set
        {
            _doc = value;
            _bitmap = null; // new size -> new bitmap
            _previewBase = null;
            ClearSelectionState();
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
        Cursor = CrossCursor;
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

        // Pixel grid: a thin line between every pixel when zoomed in enough to see it
        if (_showGrid && _zoom >= 4)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(110, 60, 60, 60)), 1);
            for (int x = 1; x < _doc.Width; x++)
                context.DrawLine(pen, new Point(x * _zoom + 0.5, 0), new Point(x * _zoom + 0.5, Bounds.Height));
            for (int y = 1; y < _doc.Height; y++)
                context.DrawLine(pen, new Point(0, y * _zoom + 0.5), new Point(Bounds.Width, y * _zoom + 0.5));
        }

        // Selection: dashed black + white frame ("marching ants") so it shows on any colour
        if (Selection is { } sel)
            DrawDashedBox(context, new Rect(sel.X * _zoom, sel.Y * _zoom, sel.Width * _zoom, sel.Height * _zoom));

        // Zoom tool box while dragging
        if (_zoomDragging)
            DrawDashedBox(context, new Rect(_zoomStart, _zoomEnd).Normalize());
    }

    private static void DrawDashedBox(DrawingContext context, Rect box)
    {
        context.DrawRectangle(null, new Pen(Brushes.Black, 1), box);
        context.DrawRectangle(null, new Pen(Brushes.White, 1, new DashStyle(new double[] { 4, 4 }, 0)), box);
    }

    // ---------- Whole-document changes (rotate, crop, resize) ----------

    // Swaps in a new image (other size allowed) as one undo step
    public void ReplaceDocument(PixelDocument newDoc)
    {
        if (_doc == null) return;
        DropFloating();
        History.Push(_doc);
        SetDocumentKeepHistory(newDoc);
        Selection = null;
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    private void SetDocumentKeepHistory(PixelDocument newDoc)
    {
        bool resized = _doc == null || newDoc.Width != _doc.Width || newDoc.Height != _doc.Height;
        _doc = newDoc;
        _bitmap = null;
        UpdateSize();
        Refresh();
        if (resized) DocumentResized?.Invoke();
    }

    // Puts a snapshot from the undo history back on screen (size may differ)
    private void ApplySnapshot(Snapshot snap)
    {
        if (_doc == null) return;

        if (snap.Width == _doc.Width && snap.Height == _doc.Height)
        {
            Array.Copy(snap.Pixels, _doc.Pixels, snap.Pixels.Length);
            Refresh();
        }
        else
        {
            var restored = new PixelDocument(snap.Width, snap.Height) { Dpi = _doc.Dpi };
            Array.Copy(snap.Pixels, restored.Pixels, snap.Pixels.Length);
            SetDocumentKeepHistory(restored);
        }
    }

    // ---------- Undo / redo ----------

    public void Undo()
    {
        CancelPreview(); // a half-finished text preview is thrown away first
        DropFloating();
        if (_doc == null) return;

        var snap = History.Undo(_doc);
        if (snap == null) return;
        ApplySnapshot(snap);
        ClearSelection();
        DocumentChanged?.Invoke();
    }

    public void Redo()
    {
        DropFloating();
        if (_doc == null) return;

        var snap = History.Redo(_doc);
        if (snap == null) return;
        ApplySnapshot(snap);
        ClearSelection();
        DocumentChanged?.Invoke();
    }

    // ---------- Text preview ----------

    public void BeginPreview()
    {
        if (_doc == null || _previewBase != null) return;
        _previewBase = UndoStack.Take(_doc);
    }

    // Puts back the original pixels and lets 'draw' paint the preview on top
    public void UpdatePreview(Action<PixelDocument> draw)
    {
        if (_doc == null || _previewBase == null) return;
        Array.Copy(_previewBase.Pixels, _doc.Pixels, _previewBase.Pixels.Length);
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

    public void CancelPreview()
    {
        if (_doc == null || _previewBase == null) return;
        Array.Copy(_previewBase.Pixels, _doc.Pixels, _previewBase.Pixels.Length);
        _previewBase = null;
        Refresh();
    }

    // ---------- Selection: public actions ----------

    public void SelectAll()
    {
        if (_doc == null) return;
        DropFloating();
        Selection = new PixelRect(0, 0, _doc.Width, _doc.Height);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    // Drops a floating piece where it is and removes the selection frame
    public void ClearSelection()
    {
        DropFloating();
        if (Selection == null) return;
        Selection = null;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    // The selected pixels as their own little image (for copy / crop)
    public PixelDocument? GetSelectedPixels()
    {
        if (_doc == null || Selection is not { } sel) return null;
        if (_floating != null) return ImageOps.Crop(_floating, 0, 0, _floating.Width, _floating.Height);
        return ImageOps.Crop(_doc, sel.X, sel.Y, sel.Width, sel.Height);
    }

    // Makes the selected area transparent (Delete / Cut)
    public void DeleteSelection()
    {
        if (_doc == null || Selection is not { } sel) return;

        if (_floating != null)
        {
            // Throw the floating piece away: the image goes back to how it was under it
            Array.Copy(_floatBase!, _doc.Pixels, _floatBase!.Length);
            _floating = null;
            _floatBase = null;
        }
        else
        {
            History.Push(_doc);
            ImageOps.Clear(_doc, sel.X, sel.Y, sel.Width, sel.Height);
        }

        Selection = null;
        Refresh();
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    // Pastes a piece as a floating selection at (x, y). Drag it to move, click outside to drop it
    public void Paste(PixelDocument piece, int x, int y)
    {
        if (_doc == null) return;
        DropFloating();

        History.Push(_doc);
        _floatBase = (byte[])_doc.Pixels.Clone();
        _floating = piece;
        _floatX = x;
        _floatY = y;
        DrawFloating();

        Tool = ToolType.Select;
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    private void DrawFloating()
    {
        if (_doc == null || _floating == null || _floatBase == null) return;
        Array.Copy(_floatBase, _doc.Pixels, _floatBase.Length);
        ImageOps.Stamp(_doc, _floating, _floatX, _floatY);
        Selection = new PixelRect(_floatX, _floatY, _floating.Width, _floating.Height);
        Refresh();
    }

    // Leaves the floating piece where it is (it is already drawn into the image)
    public void DropFloating()
    {
        _movingFloat = false;
        if (_floating == null) return;
        _floating = null;
        _floatBase = null;
        InvalidateVisual();
    }

    private void ClearSelectionState()
    {
        _floating = null;
        _floatBase = null;
        _movingFloat = false;
        _selecting = false;
        Selection = null;
    }

    private bool InsideSelection(int x, int y) =>
        Selection is { } s && x >= s.X && y >= s.Y && x < s.X + s.Width && y < s.Y + s.Height;

    // Lifts the selected pixels off the image so they can be moved (leaves transparency behind)
    private void LiftSelection()
    {
        if (_doc == null || Selection is not { } sel || _floating != null) return;

        History.Push(_doc);
        _floating = ImageOps.Crop(_doc, sel.X, sel.Y, sel.Width, sel.Height);
        ImageOps.Clear(_doc, sel.X, sel.Y, sel.Width, sel.Height);
        _floatBase = (byte[])_doc.Pixels.Clone();
        _floatX = sel.X;
        _floatY = sel.Y;
        DocumentChanged?.Invoke();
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

        // Select tool: drag inside the selection = move it, drag outside = new selection
        if (Tool == ToolType.Select)
        {
            if (!left) return;

            if (InsideSelection(x, y))
            {
                LiftSelection();
                _movingFloat = true;
                _grabX = x - _floatX;
                _grabY = y - _floatY;
            }
            else
            {
                DropFloating();
                _selecting = true;
                _selX0 = Math.Clamp(x, 0, _doc.Width - 1);
                _selY0 = Math.Clamp(y, 0, _doc.Height - 1);
                Selection = null;
                InvalidateVisual();
            }
            e.Pointer.Capture(this);
            return;
        }

        // Any other tool first drops a floating piece where it is
        if (_floating != null) ClearSelection();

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
        if (_doc == null) return;

        var (x, y) = ToPixel(e.GetPosition(this));
        PixelHovered?.Invoke(x, y);

        if (Tool == ToolType.Select)
        {
            // Move cursor when over the selection
            var wanted = InsideSelection(x, y) || _movingFloat ? MoveCursor : CrossCursor;
            if (Cursor != wanted) Cursor = wanted;

            if (_movingFloat && _floating != null)
            {
                _floatX = x - _grabX;
                _floatY = y - _grabY;
                DrawFloating();
                SelectionChanged?.Invoke();
                return;
            }

            if (_selecting)
            {
                int cx = Math.Clamp(x, 0, _doc.Width - 1), cy = Math.Clamp(y, 0, _doc.Height - 1);
                int l = Math.Min(_selX0, cx), t = Math.Min(_selY0, cy);
                Selection = new PixelRect(l, t, Math.Abs(cx - _selX0) + 1, Math.Abs(cy - _selY0) + 1);
                SelectionChanged?.Invoke();
                InvalidateVisual();
            }
            return;
        }
        else if (Cursor != CrossCursor)
        {
            Cursor = CrossCursor;
        }

        if (_zoomDragging)
        {
            _zoomEnd = e.GetPosition(this);
            InvalidateVisual(); // redraw the dashed zoom box
            return;
        }

        if (_shaping)
        {
            DrawShapePreview(x, y, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }

        if (!_drawing) return;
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

        if (_selecting)
        {
            _selecting = false;
            // A click without dragging removes the selection
            if (Selection is { Width: <= 1, Height: <= 1 }) Selection = null;
            SelectionChanged?.Invoke();
            InvalidateVisual();
        }
        _movingFloat = false;

        _shaping = false;     // the last preview stays as the final shape
        _shapeBase = null;
        _drawing = false;
        e.Pointer.Capture(null);
    }
}
