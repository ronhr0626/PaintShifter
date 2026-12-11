using System;
using System.Collections.Generic;
using System.Linq;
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

    // The image with all its layers. Tools draw on the active layer (_doc)
    private LayeredImage? _image;
    private PixelDocument? _doc => _image?.Active.Pixels;
    private byte[]? _composite; // merged layers (when more than one is visible)
    private byte[]? _shown;     // the pixels on screen right now (used by the colour picker)
    private WriteableBitmap? _bitmap;
    private int _zoom = 8;

    // Pencil / eraser stroke
    private bool _drawing;
    private bool _erasing;
    private int _lastX, _lastY;
    private int _lastSize;              // brush size at the last stroke point (changes with pen pressure)

    // ---------- Pen and touch screen ----------

    public bool PenPressure { get; set; } = true;  // harder press = bigger brush (up to Brush size)
    public bool FingerDraws { get; set; }          // false = fingers move and zoom the view (handled by the window)

    private DateTime _lastPenTime = DateTime.MinValue;

    // Fingers on the drawing ("Finger draws"): id -> last time we heard from it.
    // With two or more, nothing is drawn (the window zooms instead)
    private readonly Dictionary<int, DateTime> _fingers = new();

    private void ForgetFinger(int id) => _fingers.Remove(id);

    // Called when a pinch ends: the pinch took over those fingers, so we never hear them lifted
    public void ForgetAllFingers() => _fingers.Clear();

    // True while the pen is touching or hovering just above the screen.
    // Touches are ignored then, so a hand resting on the screen leaves no marks
    public bool PenRecentlyUsed => (DateTime.UtcNow - _lastPenTime).TotalSeconds < 1.5;

    // Brush size for a pen pressure from 0 to 1 (never smaller than 1 or bigger than the brush)
    public static int PressureSize(int brushSize, float pressure) =>
        Math.Clamp((int)Math.Round(brushSize * Math.Clamp(pressure, 0f, 1f)), 1, Math.Max(1, brushSize));

    private int SizeFor(PointerPoint point, IPointer pointer) =>
        pointer.Type == PointerType.Pen && PenPressure ? PressureSize(BrushSize, point.Properties.Pressure) : BrushSize;

    // "Pen 64% → 6 px" for the status bar (null = hide)
    public event Action<string?>? PenInfo;

    private void ReportPen(PointerPoint point, IPointer pointer, int size)
    {
        if (pointer.Type == PointerType.Pen)
            PenInfo?.Invoke($"Pen {point.Properties.Pressure * 100:0}% → {size} px");
    }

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
    public event Action? LayersChanged;                     // layers added, removed, moved, renamed, hidden…
    public event Action<string>? Hint;                      // short message for the status line
    public event Action? HistoryChanged;                    // undo steps added or used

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

    // The active layer (tools, copy, selection work on this one)
    public PixelDocument? Document => _doc;

    // The whole image. Setting it starts fresh (clears undo)
    public LayeredImage? Image
    {
        get => _image;
        set
        {
            _image = value;
            _editPending = false;
            _bitmap = null; // new size -> new bitmap
            _composite = null;
            _previewBase = null;
            ClearSelectionState();
            History.Clear();
            HistoryChanged?.Invoke();
            UpdateSize();
            Refresh();
            LayersChanged?.Invoke();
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
        if (_image == null || _doc == null) return;

        // Merge the visible layers (fast path when there is only one)
        var pixels = _image.SingleVisiblePixels();
        if (pixels == null)
        {
            if (_composite == null || _composite.Length != _doc.Pixels.Length)
                _composite = new byte[_doc.Pixels.Length];
            _image.CompositeInto(_composite);
            pixels = _composite;
        }
        else
        {
            _composite = null;
        }
        _shown = pixels;

        _bitmap ??= new WriteableBitmap(
            new PixelSize(_doc.Width, _doc.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);

        using (var fb = _bitmap.Lock())
        {
            int rowBytes = _doc.Width * 4;
            for (int y = 0; y < _doc.Height; y++)
                Marshal.Copy(pixels, y * rowBytes, fb.Address + y * fb.RowBytes, rowBytes);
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

    private static string ToolName(ToolType tool) => tool switch
    {
        ToolType.Pencil => "Pencil",
        ToolType.Eraser => "Eraser",
        ToolType.Fill => "Fill",
        ToolType.Line => "Line",
        ToolType.Rectangle => "Rectangle",
        ToolType.Ellipse => "Ellipse",
        ToolType.Triangle => "Triangle",
        _ => tool.ToString()
    };

    // ---------- History panel: jump to a step ----------

    // position = how many undo steps should remain (0 = the start)
    public void GoToHistory(int position)
    {
        FinishLayerEdit();
        int now = History.UndoCount;
        if (position < now)
            for (int i = 0; i < now - position && History.CanUndo; i++) Undo();
        else
            for (int i = 0; i < position - now && History.CanRedo; i++) Redo();
    }

    // ---------- Snapshots for undo ----------

    private LayerPixelsSnapshot TakeLayerPixels(Layer layer) =>
        new(layer.Id, (byte[])layer.Pixels.Pixels.Clone());

    private ImageSnapshot TakeImage()
    {
        var img = _image!;
        return new ImageSnapshot(img.Width, img.Height, img.Dpi, img.ActiveIndex,
            img.Layers.Select(l => new LayerState(l.Id, l.Name, l.Visible, l.Opacity, l.Blend, (byte[])l.Pixels.Pixels.Clone())).ToArray());
    }

    // Every undo step goes through here, so a drawing step in progress is always saved first
    private void Push(Snapshot snapshot)
    {
        FinishLayerEdit();
        History.PushSnapshot(snapshot);
        HistoryChanged?.Invoke();
    }

    // Before drawing on the active layer
    private void PushActivePixels(string name) => BeginLayerEdit(name);

    // Before adding / removing / moving layers or changing the image size
    private void PushWholeImage(string name) => Push(TakeImage() with { Name = name });

    // ---------- Drawing steps: only the changed area is kept ----------
    // When an edit starts we copy the layer once (into a buffer that is reused).
    // When it ends we compare and store only the rectangle that really changed.

    private byte[]? _editBase;
    private Guid _editLayer;
    private bool _editPending;
    private string _editName = "Change";

    private void BeginLayerEdit(string name)
    {
        FinishLayerEdit();
        _editName = name;
        var layer = _image!.Active;
        var px = layer.Pixels.Pixels;
        if (_editBase == null || _editBase.Length != px.Length) _editBase = new byte[px.Length];
        Buffer.BlockCopy(px, 0, _editBase, 0, px.Length);
        _editLayer = layer.Id;
        _editPending = true;
    }

    // A second finger came down: the first finger's stroke was the start of a pinch, not a drawing.
    // Puts the pixels back as they were before the stroke (no undo step is made)
    public void CancelStroke()
    {
        if (!_drawing) return;
        _drawing = false;
        if (_editPending && _image?.Find(_editLayer) is { } layer && _editBase != null)
        {
            Buffer.BlockCopy(_editBase, 0, layer.Pixels.Pixels, 0, _editBase.Length);
            _editPending = false;
        }
        Refresh();
    }

    // Stores the finished edit as one undo step (nothing if no pixel changed)
    public void FinishLayerEdit()
    {
        if (!_editPending) return;
        _editPending = false;
        if (_image?.Find(_editLayer) is not { } layer || _editBase == null) return;

        var snap = RegionDiff(layer, _editBase);
        if (snap == null) return;
        History.PushSnapshot(snap with { Name = _editName });
        HistoryChanged?.Invoke();
    }

    // The smallest rectangle where 'before' and the layer differ, with the old pixels in it
    private static LayerRegionSnapshot? RegionDiff(Layer layer, byte[] before)
    {
        var doc = layer.Pixels;
        int w = doc.Width, h = doc.Height;
        var oldPx = MemoryMarshal.Cast<byte, uint>(before.AsSpan());
        var newPx = MemoryMarshal.Cast<byte, uint>(doc.Pixels.AsSpan());

        int top = -1, bottom = -1, left = w, right = -1;
        for (int y = 0; y < h; y++)
        {
            var a = oldPx.Slice(y * w, w);
            var b = newPx.Slice(y * w, w);
            if (a.SequenceEqual(b)) continue;

            if (top < 0) top = y;
            bottom = y;
            int first = a.CommonPrefixLength(b);
            int last = w - 1;
            while (last > first && a[last] == b[last]) last--;
            left = Math.Min(left, first);
            right = Math.Max(right, last);
        }
        if (top < 0) return null; // nothing changed

        int rw = right - left + 1, rh = bottom - top + 1;
        return new LayerRegionSnapshot(layer.Id, left, top, rw, rh, CopyRegion(before, w, left, top, rw, rh));
    }

    private static byte[] CopyRegion(byte[] src, int srcWidth, int x, int y, int w, int h)
    {
        var region = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
            Buffer.BlockCopy(src, ((y + row) * srcWidth + x) * 4, region, row * w * 4, w * 4);
        return region;
    }

    private static void PasteRegion(byte[] dst, int dstWidth, int x, int y, int w, int h, byte[] region)
    {
        for (int row = 0; row < h; row++)
            Buffer.BlockCopy(region, row * w * 4, dst, ((y + row) * dstWidth + x) * 4, w * 4);
    }

    // The current state of the same kind as 'snap' (so redo can come back)
    private Snapshot CaptureLike(Snapshot snap)
    {
        switch (snap)
        {
            case LayerRegionSnapshot r when _image!.Find(r.LayerId) is { } layer:
                return r with { Pixels = CopyRegion(layer.Pixels.Pixels, layer.Pixels.Width, r.X, r.Y, r.Width, r.Height) };
            case LayerPixelsSnapshot p when _image!.Find(p.LayerId) is { } layer:
                return TakeLayerPixels(layer);
            case LayerPropsSnapshot p when _image!.Find(p.LayerId) is { } layer:
                return new LayerPropsSnapshot(layer.Id, layer.Name, layer.Visible, layer.Opacity, layer.Blend);
            default:
                return TakeImage();
        }
    }

    private void ApplySnapshot(Snapshot snap)
    {
        if (_image == null) return;

        switch (snap)
        {
            case LayerRegionSnapshot r when _image.Find(r.LayerId) is { } layer:
                PasteRegion(layer.Pixels.Pixels, layer.Pixels.Width, r.X, r.Y, r.Width, r.Height, r.Pixels);
                break;

            case LayerPixelsSnapshot p when _image.Find(p.LayerId) is { } layer:
                Array.Copy(p.Pixels, layer.Pixels.Pixels, p.Pixels.Length);
                break;

            case LayerPropsSnapshot p when _image.Find(p.LayerId) is { } layer:
                layer.Name = p.LayerName;
                layer.Visible = p.Visible;
                layer.Opacity = p.Opacity;
                layer.Blend = p.Blend;
                break;

            case ImageSnapshot full:
                var restored = new LayeredImage { ActiveIndex = full.ActiveIndex };
                foreach (var l in full.Layers)
                {
                    var px = new PixelDocument(full.Width, full.Height) { Dpi = full.Dpi };
                    Array.Copy(l.Pixels, px.Pixels, l.Pixels.Length);
                    restored.Layers.Add(new Layer(px) { Id = l.Id, Name = l.Name, Visible = l.Visible, Opacity = l.Opacity, Blend = l.Blend });
                }
                SetImageKeepHistory(restored);
                return;
        }
        Refresh();
    }

    // ---------- Whole-image changes (rotate, crop, resize, layers) ----------

    // Swaps in a new image (other size allowed) as one undo step
    public void ReplaceImage(LayeredImage newImage, string name = "Change image")
    {
        if (_image == null) return;
        DropFloating();
        PushWholeImage(name);
        SetImageKeepHistory(newImage);
        Selection = null;
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    private void SetImageKeepHistory(LayeredImage newImage)
    {
        bool resized = _image == null || newImage.Width != _image.Width || newImage.Height != _image.Height;
        _image = newImage;
        _image.ActiveIndex = Math.Clamp(_image.ActiveIndex, 0, _image.Layers.Count - 1);
        if (resized)
        {
            _bitmap = null;
            _composite = null;
        }
        UpdateSize();
        Refresh();
        LayersChanged?.Invoke();
        if (resized) DocumentResized?.Invoke();
    }

    // ---------- Undo / redo ----------

    public void Undo()
    {
        CancelPreview(); // a half-finished text preview is thrown away first
        DropFloating();
        if (_image == null) return;
        FinishLayerEdit();

        var snap = History.Undo(CaptureLike);
        HistoryChanged?.Invoke();
        if (snap == null) return;
        ApplySnapshot(snap);
        ClearSelection();
        LayersChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    public void Redo()
    {
        DropFloating();
        if (_image == null) return;
        FinishLayerEdit();

        var snap = History.Redo(CaptureLike);
        HistoryChanged?.Invoke();
        if (snap == null) return;
        ApplySnapshot(snap);
        ClearSelection();
        LayersChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    // ---------- Text preview (always on the layer it started on) ----------

    private LayerPixelsSnapshot? _previewBase;
    public bool HasPreview => _previewBase != null;

    private PixelDocument? PreviewLayer => _previewBase != null ? _image?.Find(_previewBase.LayerId)?.Pixels : null;

    public void BeginPreview()
    {
        if (_image == null || _previewBase != null) return;
        _previewBase = TakeLayerPixels(_image.Active);
    }

    // Puts back the original pixels and lets 'draw' paint the preview on top
    public void UpdatePreview(Action<PixelDocument> draw)
    {
        if (PreviewLayer is not { } layer) return;
        Array.Copy(_previewBase!.Pixels, layer.Pixels, _previewBase.Pixels.Length);
        draw(layer);
        Refresh();
    }

    // Keeps the preview as real pixels (one undo step)
    public void CommitPreview()
    {
        if (_previewBase == null) return;
        if (_image?.Find(_previewBase.LayerId) is { } layer && RegionDiff(layer, _previewBase.Pixels) is { } snap)
            Push(snap with { Name = "Text" });
        _previewBase = null;
        DocumentChanged?.Invoke();
        LayersChanged?.Invoke(); // thumbnail
    }

    public void CancelPreview()
    {
        if (PreviewLayer is { } layer)
        {
            Array.Copy(_previewBase!.Pixels, layer.Pixels, _previewBase.Pixels.Length);
            Refresh();
        }
        _previewBase = null;
    }

    // ---------- Layers ----------

    public void SetActiveLayer(int index)
    {
        if (_image == null || index < 0 || index >= _image.Layers.Count || index == _image.ActiveIndex) return;
        CommitPreview();
        DropFloating();
        _image.ActiveIndex = index;
        LayersChanged?.Invoke();
    }

    public void AddLayer()
    {
        if (_image == null) return;
        CommitPreview();
        DropFloating();
        PushWholeImage("New layer");
        var layer = new Layer(new PixelDocument(_image.Width, _image.Height) { Dpi = _image.Dpi }) { Name = _image.NextLayerName() };
        _image.Layers.Insert(_image.ActiveIndex + 1, layer); // just above the active layer
        _image.ActiveIndex++;
        AfterLayerChange();
    }

    public void DuplicateLayer()
    {
        if (_image == null) return;
        CommitPreview();
        DropFloating();
        PushWholeImage("Duplicate layer");
        var copy = _image.Active.Clone(keepId: false);
        copy.Name = _image.Active.Name + " copy";
        _image.Layers.Insert(_image.ActiveIndex + 1, copy);
        _image.ActiveIndex++;
        AfterLayerChange();
    }

    public void DeleteLayer()
    {
        if (_image == null) return;
        if (_image.Layers.Count == 1)
        {
            Hint?.Invoke("An image needs at least one layer.");
            return;
        }
        CommitPreview();
        DropFloating();
        PushWholeImage("Delete layer");
        _image.Layers.RemoveAt(_image.ActiveIndex);
        _image.ActiveIndex = Math.Min(_image.ActiveIndex, _image.Layers.Count - 1);
        AfterLayerChange();
    }

    // +1 = up (towards the top), -1 = down
    public void MoveLayer(int delta)
    {
        if (_image == null) return;
        int from = _image.ActiveIndex, to = from + delta;
        if (to < 0 || to >= _image.Layers.Count) return;
        CommitPreview();
        DropFloating();
        PushWholeImage(delta > 0 ? "Move layer up" : "Move layer down");
        (_image.Layers[from], _image.Layers[to]) = (_image.Layers[to], _image.Layers[from]);
        _image.ActiveIndex = to;
        AfterLayerChange();
    }

    // Merges the active layer into the one below it
    public void MergeDown()
    {
        if (_image == null) return;
        int i = _image.ActiveIndex;
        if (i == 0)
        {
            Hint?.Invoke("There is no layer below to merge into.");
            return;
        }
        CommitPreview();
        DropFloating();
        PushWholeImage("Merge down");
        var top = _image.Layers[i];
        var below = _image.Layers[i - 1];
        if (top.Visible) LayeredImage.BlendOver(below.Pixels.Pixels, top.Pixels.Pixels, top.Opacity, top.Blend);
        _image.Layers.RemoveAt(i);
        _image.ActiveIndex = i - 1;
        AfterLayerChange();
    }

    // All visible layers become one layer
    public void FlattenImage()
    {
        if (_image == null || _image.Layers.Count == 1) return;
        CommitPreview();
        DropFloating();
        PushWholeImage("Flatten image");
        var flat = _image.Flatten();
        _image.Layers.Clear();
        _image.Layers.Add(new Layer(flat) { Name = "Background" });
        _image.ActiveIndex = 0;
        AfterLayerChange();
    }

    public void SetLayerVisible(int index, bool visible)
    {
        if (_image == null || index < 0 || index >= _image.Layers.Count) return;
        var layer = _image.Layers[index];
        if (layer.Visible == visible) return;
        DropFloating();
        Push(new LayerPropsSnapshot(layer.Id, layer.Name, layer.Visible, layer.Opacity, layer.Blend)
            { Name = (visible ? "Show " : "Hide ") + layer.Name });
        layer.Visible = visible;
        AfterLayerChange();
    }

    public void RenameLayer(int index, string name)
    {
        if (_image == null || index < 0 || index >= _image.Layers.Count) return;
        var layer = _image.Layers[index];
        name = name.Trim();
        if (name.Length == 0 || name == layer.Name) return;
        Push(new LayerPropsSnapshot(layer.Id, layer.Name, layer.Visible, layer.Opacity, layer.Blend) { Name = "Rename layer" });
        layer.Name = name;
        AfterLayerChange();
    }

    public void SetLayerBlend(BlendMode mode)
    {
        if (_image == null) return;
        var layer = _image.Active;
        if (layer.Blend == mode) return;
        Push(new LayerPropsSnapshot(layer.Id, layer.Name, layer.Visible, layer.Opacity, layer.Blend) { Name = $"Blend: {mode}" });
        layer.Blend = mode;
        AfterLayerChange();
    }

    // Opacity changes while dragging the slider count as one undo step
    private Guid _opacityLayer;
    private DateTime _opacityTime;

    public void SetLayerOpacity(double opacity)
    {
        if (_image == null) return;
        var layer = _image.Active;
        opacity = Math.Clamp(opacity, 0, 1);
        if (Math.Abs(layer.Opacity - opacity) < 0.001) return;

        if (_opacityLayer != layer.Id || DateTime.Now - _opacityTime > TimeSpan.FromSeconds(1.5))
            Push(new LayerPropsSnapshot(layer.Id, layer.Name, layer.Visible, layer.Opacity, layer.Blend) { Name = "Layer opacity" });
        _opacityLayer = layer.Id;
        _opacityTime = DateTime.Now;

        layer.Opacity = opacity;
        Refresh();
        DocumentChanged?.Invoke();
    }

    private void AfterLayerChange()
    {
        Refresh();
        LayersChanged?.Invoke();
        DocumentChanged?.Invoke();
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
            PushActivePixels("Delete");
            ImageOps.Clear(_doc, sel.X, sel.Y, sel.Width, sel.Height);
        }

        Selection = null;
        FinishLayerEdit();
        Refresh();
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    // Pastes a piece as a floating selection at (x, y). Drag it to move, click outside to drop it
    public void Paste(PixelDocument piece, int x, int y)
    {
        if (_doc == null) return;
        DropFloating();

        PushActivePixels("Paste");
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
        FinishLayerEdit(); // the paste / move is one undo step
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

        PushActivePixels("Move selection");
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

        var point = e.GetCurrentPoint(this);
        var props = point.Properties;
        var type = e.Pointer.Type;
        if (type == PointerType.Pen) _lastPenTime = DateTime.UtcNow;

        // Fingers only draw when "Finger draws" is on, and never while the pen is in use (palm on the screen).
        // Not handled: the window's pinch zoom / touch scrolling gets the finger instead
        if (type == PointerType.Touch && (!FingerDraws || PenRecentlyUsed)) return;

        if (type == PointerType.Touch)
        {
            // A finger on the image only draws: the window's pinch zoom must not see it (zoom outside the image instead)
            e.PreventGestureRecognition();

            // A finger we lost track of (Windows can cancel a touch without telling us) is dropped after a while
            foreach (var old in _fingers.Where(f => (DateTime.UtcNow - f.Value).TotalSeconds > 1.5).Select(f => f.Key).ToList())
                _fingers.Remove(old);

            _fingers[e.Pointer.Id] = DateTime.UtcNow;
            if (_fingers.Count > 1)
            {
                CancelStroke(); // two fingers = pinch zoom, not drawing
                return;
            }
        }

        bool left = props.IsLeftButtonPressed;
        bool right = props.IsRightButtonPressed || (type == PointerType.Pen && props.IsBarrelButtonPressed);

        // The eraser end of the pen (or the side button) works like the right mouse button: it erases
        if (type == PointerType.Pen && (props.IsEraser || props.IsInverted))
        {
            left = false;
            right = true;
        }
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
            if (_doc.InBounds(x, y) && _shown != null)
            {
                int i = (y * _doc.Width + x) * 4; // what you see, all layers together
                var picked = Color.FromArgb(_shown[i + 3], _shown[i], _shown[i + 1], _shown[i + 2]);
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
            if (!_image!.Active.Visible)
            {
                Hint?.Invoke($"The layer \"{_image.Active.Name}\" is hidden – tick its box in Layers to write on it.");
                return;
            }
            TextClicked?.Invoke(x, y);
            return;
        }

        // Everything below changes the active layer
        if (!_image!.Active.Visible)
        {
            Hint?.Invoke($"The layer \"{_image.Active.Name}\" is hidden – tick its box in Layers to draw on it.");
            return;
        }

        // Save a snapshot first (named after the tool, for the History panel)
        PushActivePixels(right && !ShapeTools.IsShape(Tool) && Tool != ToolType.Fill ? "Eraser" : ToolName(Tool));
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

        int size = SizeFor(point, e.Pointer);
        DrawingTools.Stamp(_doc, x, y, size, CurrentColor);
        _lastX = x;
        _lastY = y;
        _lastSize = size;
        ReportPen(point, e.Pointer, size);

        Refresh();
        e.Pointer.Capture(this); // keep getting moves even outside the control
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_doc == null) return;

        if (e.Pointer.Type == PointerType.Pen) _lastPenTime = DateTime.UtcNow; // also while hovering
        if (e.Pointer.Type == PointerType.Touch && _fingers.ContainsKey(e.Pointer.Id))
        {
            _fingers[e.Pointer.Id] = DateTime.UtcNow;
            e.PreventGestureRecognition();
        }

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

        // A pen sends many more points than the screen shows between two moves: use them all for a smooth stroke
        bool changed = false;
        foreach (var pt in e.GetIntermediatePoints(this))
        {
            var (px, py) = ToPixel(pt.Position);
            int size = SizeFor(pt, e.Pointer);
            if (px == _lastX && py == _lastY && size <= _lastSize) continue; // nothing new to paint

            // Size changes smoothly from the last point to this one (pen pressure)
            DrawingTools.Line(_doc, _lastX, _lastY, px, py, _lastSize, size, CurrentColor);
            _lastX = px;
            _lastY = py;
            _lastSize = size;
            ReportPen(pt, e.Pointer, size);
            changed = true;
        }

        if (changed) Refresh();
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

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (e.Pointer.Type == PointerType.Touch) ForgetFinger(e.Pointer.Id);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Type == PointerType.Touch && _fingers.ContainsKey(e.Pointer.Id))
        {
            e.PreventGestureRecognition();
            ForgetFinger(e.Pointer.Id);
        }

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
        if (e.Pointer.Type == PointerType.Pen) PenInfo?.Invoke(null);

        // Stroke / shape / fill done: save it as one undo step (a floating piece waits until it is placed)
        if (_floating == null) FinishLayerEdit();
    }
}
