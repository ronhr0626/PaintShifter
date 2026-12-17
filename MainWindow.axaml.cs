using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintShifter.Commands;
using PaintShifter.Controls;
using PaintShifter.Dialogs;
using PaintShifter.Drawing;
using PaintShifter.Files;
using PaintShifter.Tools;

namespace PaintShifter;

public partial class MainWindow : Window
{
    // Preset colours. The palette starts with the transparent (eraser) box,
    // then these 27 colours fill 4 rows of 7. Row 5 is the user's own colours.
    private static readonly string[] PaletteColors =
    {
        "#000000", "#880015", "#7A4A1E", "#808000", "#1E6B2E", "#1F2A7A",            // row 1 (after transparent)
        "#4B1A6B", "#7F7F7F", "#ED1C24", "#FF7F27", "#FFF200", "#22B14C", "#0078D7", // row 2
        "#A349A4", "#FFFFFF", "#FFAEC9", "#FFD3A8", "#FFF9A8", "#B5E61D", "#99D9EA", // row 3
        "#C8BFE7", "#404040", "#C0C0C0", "#F1C27D", "#8D5524", "#008080", "#FF00FF"  // row 4
    };

    // Undo memory presets: which PC size -> how much memory undo may use
    private record UndoPreset(string Label, int RamGb, long Bytes);

    private static readonly UndoPreset[] UndoPresets =
    {
        new("8 GB PC – 512 MB", 8, 512L * 1024 * 1024),
        new("16 GB PC – 1 GB", 16, 1024L * 1024 * 1024),
        new("32 GB PC – 2 GB", 32, 2048L * 1024 * 1024),
        new("64 GB PC – 4 GB", 64, 4096L * 1024 * 1024)
    };

    // New image presets. Paper sizes are in millimetres and turned into pixels from the chosen DPI
    private record SizePreset(string Label, int Width = 0, int Height = 0, double PaperWidthMm = 0, double PaperHeightMm = 0)
    {
        public bool IsPaper => PaperWidthMm > 0;
        public bool IsCustom => Width == 0 && !IsPaper;
    }

    private static readonly SizePreset[] SizePresets =
    {
        new("Sprite 16 × 16", 16, 16),
        new("Sprite 32 × 32", 32, 32),
        new("Sprite 64 × 64", 64, 64),
        new("Sprite 128 × 128", 128, 128),
        new("Sprite 256 × 256", 256, 256),
        new("Screen HD 1280 × 720", 1280, 720),
        new("Screen Full HD 1920 × 1080", 1920, 1080),
        new("Screen 4K 3840 × 2160", 3840, 2160),
        new("Paper A5", PaperWidthMm: 148, PaperHeightMm: 210),
        new("Paper A4", PaperWidthMm: 210, PaperHeightMm: 297),
        new("Paper A3", PaperWidthMm: 297, PaperHeightMm: 420),
        new("Paper Letter", PaperWidthMm: 215.9, PaperHeightMm: 279.4),
        new("Custom")
    };

    private static readonly int[] DpiChoices = { 96, 150, 300 };

    // Bottom colour row: 7 boxes for the user's own colours
    private const int CustomColorSlots = 7;
    private static readonly Color TransparentColor = Color.FromArgb(0, 0, 0, 0);

    private bool _settingColor; // stops SetColor <-> colour spectrum from calling each other forever

    // All colour boxes, so we can highlight the active one
    private readonly List<Border> _presetBoxes = new();
    private readonly List<Border> _customBoxes = new();
    private Border? _transparentBox;
    private Border? _activeBox;
    private int _activeCustomSlot = -1; // index in "My colors", -1 = not a custom box
    private int _activePresetSlot = -1; // index in the palette, -1 = not a palette box

    private bool _applyingPreset;

    // Zoom steps used by the zoom tool and Ctrl + mouse wheel
    private static readonly int[] ZoomSteps = { 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64 };

    // Middle mouse panning
    private bool _panning;
    private Point _panStart;
    private Vector _panOffset;

    // Copy / paste inside PaintShifter (the Windows clipboard is used too)
    private PixelDocument? _clipboardPiece;
    private bool _closeConfirmed;
    private string? _suggestedName; // file name to suggest when the image has no file yet (e.g. a PDF page)
    private string _sourceInfo = "New image – not saved yet"; // first part of the status bar: which file / type
    private int _hoverX = -1, _hoverY = -1;

    // Text tool state
    private readonly List<FontFamily?> _fontFamilies = new(); // same order as FontBox items (null = heading)
    private int _textX, _textY; // where the text box sits, in image pixels

    // Pixel fonts bundled with PaintShifter (SIL Open Font License, see Assets/Fonts/licenses)
    private static readonly (string Name, int Step)[] PixelFonts =
    {
        ("Press Start 2P", 8), ("Silkscreen", 8), ("Pixelify Sans", 1), ("VT323", 1)
    }; // stops the size boxes from switching the preset to "Custom" while we fill them

    // Total RAM in this machine, read from .NET
    private readonly double _ramGb =
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);

    private readonly AppSettings _settings = AppSettings.Load();

    // The file we are editing (null = never saved) and whether it has unsaved changes
    private string? _currentFile;
    private bool _dirty;

    public MainWindow()
    {
        InitializeComponent();

        BuildPalette();
        BuildCustomPalette();
        SetActiveBox(_presetBoxes[0], presetSlot: 0); // start with black selected
        ColorPick.ColorChanged += (_, e) => { if (!_settingColor) ApplyChosenColor(e.NewColor); };
        CloseColorButton.Click += (_, _) => ChangeColorButton.IsChecked = false;

        // Clicking the big current-colour box opens Change color for the selected box
        ColorSwatch.PointerPressed += (_, e) =>
        {
            ChangeColorButton.IsChecked = !(ChangeColorButton.IsChecked ?? false);
            e.Handled = true;
        };

        // Clicking the colour bar under the spectrum chooses the colour and closes the box
        UseColorBar.PointerPressed += (_, e) =>
        {
            ChangeColorButton.IsChecked = false;
            e.Handled = true;
        };

        SetColor(Colors.Black);
        SetupUndoMemory();
        SetupNewImagePresets();
        SetupText();
        SetupImageAndSelection();
        SetImage(LayeredImage.FromDocument(new PixelDocument(64, 64) { Dpi = SelectedDpi }), null);
        UpdateSaveFolderText();

        // All actions (buttons + keyboard) come from the command registry
        BuildCommands();

        // Started with a file ("PaintShifter hero.psd" or "Open with"): open it once the window is shown
        if (App.StartupFile is { } startupFile)
        {
            App.StartupFile = null;
            Opened += async (_, _) => await OpenPathAsync(startupFile);
        }

        // Settings buttons
        ChangeFolderButton.Click += async (_, _) => await ChangeSaveFolderAsync();
        OpenFolderButton.Click += (_, _) => OpenInExplorer(_settings.SaveFolder);

        // Tool buttons

        // Outline / Fill for shapes
        ShapeModeBox.SelectedIndex = 0;
        ShapeModeBox.SelectionChanged += (_, _) =>
            Surface.ShapeMode = ShapeModeBox.SelectedIndex == 1 ? ShapeMode.Fill : ShapeMode.Outline;

        // Picker tool sends the colour back here
        Surface.ColorPicked += SetColor;

        // Any change to the pixels marks the document as unsaved
        Surface.DocumentChanged += () => SetDirty(true);

        // Undo / redo buttons

        // Brush size: listen directly to the Value property (works for arrows, typing and mouse wheel)
        SizeBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != NumericUpDown.ValueProperty) return;

            int size = (int)Math.Clamp(SizeBox.Value ?? 1, 1, 32);
            Surface.BrushSize = size;
            SizeLabel.Text = $"Brush size: {size}";
        };

        // Zoom
        ZoomSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;

            Surface.Zoom = (int)ZoomSlider.Value;
            ZoomLabel.Text = $"Zoom: {Surface.Zoom}x";
            StyleCanvasTextBox(); // the text box follows the zoom
            UpdateStatusBar();
        };

        // Ctrl + mouse wheel = zoom around the mouse pointer. Without Ctrl the wheel scrolls.
        CanvasScroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

            int next = NextZoomStep(Surface.Zoom, e.Delta.Y > 0 ? +1 : -1);
            ZoomAround(next, e.GetPosition(Surface), e.GetPosition(CanvasScroller));
            e.Handled = true; // don't scroll at the same time
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Zoom tool
        Surface.ZoomClickRequested += (point, direction) =>
            ZoomAround(NextZoomStep(Surface.Zoom, direction), point, Surface.TranslatePoint(point, CanvasScroller) ?? point);
        Surface.ZoomRectRequested += ZoomToRect;

        // Middle mouse button (press the wheel) + drag = move around the image
        CanvasScroller.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(CanvasScroller).Properties.IsMiddleButtonPressed) return;
            _panning = true;
            _panStart = e.GetPosition(CanvasScroller);
            _panOffset = CanvasScroller.Offset;
            e.Pointer.Capture(CanvasScroller);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        CanvasScroller.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (!_panning) return;
            var delta = e.GetPosition(CanvasScroller) - _panStart;
            CanvasScroller.Offset = new Vector(_panOffset.X - delta.X, _panOffset.Y - delta.Y);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        CanvasScroller.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (!_panning) return;
            _panning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Hex colour: type e.g. #FF8800 and press Enter
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Color.TryParse(HexBox.Text, out var c))
                ApplyChosenColor(c);
        };
    }

    // ---------- Zoom ----------

    private static int NextZoomStep(int current, int direction)
    {
        if (direction > 0)
        {
            foreach (var z in ZoomSteps) if (z > current) return z;
            return ZoomSteps[^1];
        }
        for (int i = ZoomSteps.Length - 1; i >= 0; i--) if (ZoomSteps[i] < current) return ZoomSteps[i];
        return ZoomSteps[0];
    }

    // Changes zoom so that the image point under 'surfacePoint' stays at 'viewportPoint' in the window
    private void ZoomAround(int newZoom, Point surfacePoint, Point viewportPoint)
    {
        newZoom = Math.Clamp(newZoom, 1, 64);
        double imageX = surfacePoint.X / Surface.Zoom;
        double imageY = surfacePoint.Y / Surface.Zoom;

        ZoomSlider.Value = newZoom; // also sets Surface.Zoom and the label
        CanvasScroller.UpdateLayout();

        // Where is that image point now? Scroll so it lands under the mouse again
        var now = Surface.TranslatePoint(new Point(imageX * newZoom, imageY * newZoom), CanvasScroller);
        if (now is { } p)
            CanvasScroller.Offset = new Vector(CanvasScroller.Offset.X + p.X - viewportPoint.X,
                                               CanvasScroller.Offset.Y + p.Y - viewportPoint.Y);
    }

    // Zoom so the dragged box (in image pixels) fills the window, centred
    private void ZoomToRect(Rect box)
    {
        var view = CanvasScroller.Viewport;
        if (box.Width < 1 || box.Height < 1 || view.Width < 1) return;

        int zoom = (int)Math.Floor(Math.Min((view.Width - 40) / box.Width, (view.Height - 40) / box.Height));
        zoom = Math.Clamp(zoom, 1, 64);

        var centre = new Point((box.X + box.Width / 2) * Surface.Zoom, (box.Y + box.Height / 2) * Surface.Zoom);
        ZoomAround(zoom, centre, new Point(view.Width / 2, view.Height / 2));
    }

    // Whole image visible in the window
    private void ZoomToFit()
    {
        var doc = Surface.Document;
        var view = CanvasScroller.Viewport;
        if (doc == null) return;

        int zoom = view.Width > 1
            ? (int)Math.Floor(Math.Min((view.Width - 40) / doc.Width, (view.Height - 40) / doc.Height))
            : 640 / Math.Max(doc.Width, doc.Height); // window not shown yet
        ZoomSlider.Value = Math.Clamp(zoom, 1, 64);
    }

    // ---------- Document ----------

    // Puts a new image on the canvas and picks a zoom that fits the window
    private void SetImage(LayeredImage image, string? file)
    {
        if (file != null) _suggestedName = null;
        _sourceInfo = file != null ? FileInfoText(file) : "New image – not saved yet";
        Surface.Image = image; // also clears undo history
        var doc = image.Active.Pixels;
        GC.Collect(); // free memory from the previous image right away

        ZoomToFit();
        Surface.Zoom = (int)ZoomSlider.Value;
        ZoomLabel.Text = $"Zoom: {Surface.Zoom}x";

        _currentFile = file;
        SetDirty(false);
        ApplyUndoPreset(); // step counts depend on image size
        StatusText.Text = $"{doc.Width} × {doc.Height} px · {doc.Dpi} DPI";
        UpdateStatusBar();
    }

    private async Task NewDocumentAsync()
    {
        if (!await ConfirmDiscardAsync()) return;
        int w = (int)(NewWidthBox.Value ?? 64);
        int h = (int)(NewHeightBox.Value ?? 64);
        _suggestedName = null;
        SetImage(LayeredImage.FromDocument(new PixelDocument(w, h) { Dpi = SelectedDpi }), null);
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        string name = _currentFile != null ? Path.GetFileName(_currentFile) : "Untitled";
        Title = $"PaintShifter – {name}{(_dirty ? " *" : "")}";
    }

    // ---------- New image presets ----------

    private int SelectedDpi => DpiBox.SelectedIndex >= 0 ? DpiChoices[DpiBox.SelectedIndex] : 300;

    private void SetupNewImagePresets()
    {
        foreach (var p in SizePresets) SizePresetBox.Items.Add(p.Label);
        foreach (var d in DpiChoices) DpiBox.Items.Add($"{d}");

        DpiBox.SelectedIndex = Array.IndexOf(DpiChoices, 300); // 300 DPI is the print standard
        SizePresetBox.SelectedIndex = 2;                       // Sprite 64 x 64

        SizePresetBox.SelectionChanged += (_, _) => ApplySizePreset();
        DpiBox.SelectionChanged += (_, _) => ApplySizePreset(); // paper sizes change with DPI

        // Typing your own size switches the preset to "Custom"
        NewWidthBox.PropertyChanged += (_, e) => { if (e.Property == NumericUpDown.ValueProperty) MarkCustomSize(); };
        NewHeightBox.PropertyChanged += (_, e) => { if (e.Property == NumericUpDown.ValueProperty) MarkCustomSize(); };
    }

    private void ApplySizePreset()
    {
        int index = SizePresetBox.SelectedIndex;
        if (index < 0) return;

        var preset = SizePresets[index];
        if (preset.IsCustom) return; // keep whatever the user typed

        int w = preset.Width, h = preset.Height;
        if (preset.IsPaper)
        {
            // millimetres -> inches -> pixels
            w = (int)Math.Round(preset.PaperWidthMm / 25.4 * SelectedDpi);
            h = (int)Math.Round(preset.PaperHeightMm / 25.4 * SelectedDpi);
        }

        _applyingPreset = true;
        NewWidthBox.Value = w;
        NewHeightBox.Value = h;
        _applyingPreset = false;
    }

    private void MarkCustomSize()
    {
        if (_applyingPreset) return;
        SizePresetBox.SelectedIndex = SizePresets.Length - 1; // "Custom"
    }

    // ---------- Text tool ----------

    private void SetupText()
    {
        // Font list: bundled pixel fonts, then Microsoft's newest fonts if installed, then every Windows font
        void Heading(string title)
        {
            FontBox.Items.Add(new ComboBoxItem { Content = title, IsEnabled = false, FontWeight = FontWeight.Bold });
            _fontFamilies.Add(null);
        }
        void AddFont(string name, FontFamily family)
        {
            FontBox.Items.Add(new ComboBoxItem { Content = name });
            _fontFamilies.Add(family);
        }

        Heading("── Pixel fonts ──");
        foreach (var (name, _) in PixelFonts)
            AddFont(name, new FontFamily($"avares://PaintShifter/Assets/Fonts#{name}"));

        var systemNames = FontManager.Current.SystemFonts.Select(f => f.Name).Distinct().OrderBy(n => n).ToList();

        var microsoft = new[] { "Aptos", "Michelangelus" }.Where(systemNames.Contains).ToList();
        if (microsoft.Count > 0)
        {
            Heading("── Microsoft ──");
            foreach (var name in microsoft) AddFont(name, new FontFamily(name));
        }

        Heading("── All fonts on this PC ──");
        foreach (var name in systemNames.Except(microsoft)) AddFont(name, new FontFamily(name));

        FontBox.SelectedIndex = 1; // Press Start 2P

        // Every option change updates how the text box on the paper looks
        FontBox.SelectionChanged += (_, _) => { SnapPixelFontSize(); StyleCanvasTextBox(); };
        TextSizeBox.PropertyChanged += (_, e) => { if (e.Property == NumericUpDown.ValueProperty) StyleCanvasTextBox(); };
        BoldButton.IsCheckedChanged += (_, _) => StyleCanvasTextBox();
        ItalicButton.IsCheckedChanged += (_, _) => StyleCanvasTextBox();

        // Click on the paper: finish the text that is there, or open a new text box at that spot
        Surface.TextClicked += (x, y) =>
        {
            if (CanvasTextBox.IsVisible && !string.IsNullOrEmpty(CanvasTextBox.Text))
            {
                CommitCanvasText(); // clicking outside the box finishes it (like Paint)
                return;
            }

            _textX = x;
            _textY = y;
            CanvasTextBox.Text = "";
            CanvasTextBox.IsVisible = true;
            StyleCanvasTextBox();
            CanvasTextBox.Focus();
        };

        // X closes the text tool (keeps the text) and goes back to the pencil
        CloseTextButton.Click += (_, _) => FinishText(keep: true);
        CanvasTextBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { FinishText(keep: false); e.Handled = true; }
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { FinishText(keep: true); e.Handled = true; }
        };

        // Links and font installing
        LinkGoogleFonts.Click += (_, _) => FontInstaller.OpenLink("https://fonts.google.com/?query=pixel");
        LinkMichelangelus.Click += (_, _) => FontInstaller.OpenLink(
            "https://www.microsoft.com/en-us/download/details.aspx?id=108856");
        LinkDaFont.Click += (_, _) => FontInstaller.OpenLink("https://www.dafont.com/bitmap.php");
        AddFontButton.Click += async (_, _) => await AddFontFileAsync();
    }

    // Pixel fonts look sharp only at their own size steps (Press Start 2P: 8, 16, 24 ...)
    private void SnapPixelFontSize()
    {
        int index = FontBox.SelectedIndex;
        if (index < 1 || index > PixelFonts.Length) return;

        int step = PixelFonts[index - 1].Step;
        if (step <= 1) return;

        int size = (int)(TextSizeBox.Value ?? 16);
        TextSizeBox.Value = Math.Max(step, (int)Math.Round(size / (double)step) * step);
        TextSizeBox.Increment = step;
    }

    private FontFamily? SelectedFontFamily =>
        FontBox.SelectedIndex >= 0 ? _fontFamilies[FontBox.SelectedIndex] : null;

    // Places the text box on the paper and makes it look like the final text (font, size x zoom, colour)
    private void StyleCanvasTextBox()
    {
        if (!CanvasTextBox.IsVisible) return;
        var family = SelectedFontFamily;
        if (family == null) return;

        int zoom = Surface.Zoom;
        double size = (double)(TextSizeBox.Value ?? 16);
        var color = Surface.PenColor.A == 0 ? Colors.Black : Surface.PenColor;

        CanvasTextBox.FontFamily = family;
        CanvasTextBox.FontSize = size * zoom;
        CanvasTextBox.FontWeight = BoldButton.IsChecked == true ? FontWeight.Bold : FontWeight.Normal;
        CanvasTextBox.FontStyle = ItalicButton.IsChecked == true ? FontStyle.Italic : FontStyle.Normal;
        CanvasTextBox.Foreground = new SolidColorBrush(color);
        CanvasTextBox.CaretBrush = new SolidColorBrush(color);
        Canvas.SetLeft(CanvasTextBox, _textX * zoom - 1); // -1 for the box border
        Canvas.SetTop(CanvasTextBox, _textY * zoom - 1);
    }

    // Turns the text in the box into pixels (one undo step) and hides the box
    private void CommitCanvasText()
    {
        var text = CanvasTextBox.Text ?? "";
        var family = SelectedFontFamily;

        if (CanvasTextBox.IsVisible && text.Length > 0 && family != null)
        {
            double size = (double)(TextSizeBox.Value ?? 16);
            bool bold = BoldButton.IsChecked == true;
            bool italic = ItalicButton.IsChecked == true;
            bool smooth = SmoothTextBox.IsChecked == true;
            var color = Surface.PenColor;
            int x = _textX, y = _textY;

            Surface.BeginPreview();
            Surface.UpdatePreview(doc => TextTool.Draw(doc, x, y, text, family, size, bold, italic, color, smooth));
            Surface.CommitPreview();
        }

        CanvasTextBox.Text = "";
        CanvasTextBox.IsVisible = false;
    }

    private void CancelCanvasText()
    {
        CanvasTextBox.Text = "";
        CanvasTextBox.IsVisible = false;
    }

    // Keeps (or throws away) the text and closes the text tool by going back to the pencil
    private void FinishText(bool keep)
    {
        if (keep) CommitCanvasText();
        else CancelCanvasText();
        SetTool(ToolType.Pencil);
    }

    private async Task AddFontFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a font file to install",
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("Fonts (.ttf, .otf)") { Patterns = new[] { "*.ttf", "*.otf" } }
            }
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;

        try
        {
            FontInstaller.Install(path);
            StatusText.Text = $"Installed {Path.GetFileName(path)}. Restart PaintShifter to see it in the font list.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not install font: {ex.Message}";
        }
    }

    // ---------- Open / save ----------

    private async Task<IStorageFolder?> StartFolderAsync() =>
        await StorageProvider.TryGetFolderFromPathAsync(_settings.StartFolder);

    private void RememberFolder(string? path)
    {
        var folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder)) return;
        _settings.LastFolder = folder;
        _settings.Save();
    }

    private async Task OpenAsync()
    {
        if (!await ConfirmDiscardAsync()) return;

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open image",
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolderAsync(),
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("All images") { Patterns = ImageFiles.OpenExtensions.Select(e => "*." + e).ToList() },
                new("All files") { Patterns = new[] { "*" } }
            }
        });

        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) await OpenPathAsync(path);
    }

    // Opens an image file from disk (used by Open and by drag & drop)
    private async Task OpenPathAsync(string path)
    {
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            await OpenPdfAsync(path);
            return;
        }

        try
        {
            StatusText.Text = "Opening…";
            LayeredImage image;
            await using (var stream = File.OpenRead(path))
                image = await ImageFiles.LoadLayeredAsync(stream, path);

            SetImage(image, path);
            RememberFolder(path);
            if (image.Layers.Count > 1)
                StatusText.Text = $"{image.Width} × {image.Height} px · {image.Layers.Count} layers";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open: {ex.Message}";
        }
    }

    // PDF: choose page and resolution, then the page becomes a picture you can draw on
    private async Task OpenPdfAsync(string path)
    {
        try
        {
            StatusText.Text = "Reading PDF…";
            var bytes = await File.ReadAllBytesAsync(path);
            var pages = await Task.Run(() => PdfFiles.GetPages(bytes));
            if (pages.Count == 0)
            {
                StatusText.Text = "The PDF has no pages.";
                return;
            }

            var choice = await new PdfImportDialog(Path.GetFileName(path), bytes, pages).ShowDialog<PdfImportResult?>(this);
            if (choice == null)
            {
                StatusText.Text = "";
                return;
            }

            StatusText.Text = "Rendering PDF…";
            LayeredImage image;
            if (choice.AllPagesAsLayers)
            {
                // Every page on its own layer, on a canvas as big as the biggest page
                var docs = await Task.Run(() =>
                {
                    var list = new List<PixelDocument>();
                    for (int i = 0; i < pages.Count; i++)
                        list.Add(PdfFiles.RenderPage(bytes, i, choice.Dpi, choice.Transparent));
                    return list;
                });
                int w = docs.Max(d => d.Width), h = docs.Max(d => d.Height);
                image = new LayeredImage();
                for (int i = 0; i < docs.Count; i++)
                {
                    var full = new PixelDocument(w, h) { Dpi = choice.Dpi };
                    ImageOps.Stamp(full, docs[i], 0, 0);
                    image.Layers.Add(new Layer(full) { Name = $"Page {i + 1}", Visible = i == 0 });
                }
                image.ActiveIndex = 0;
                _suggestedName = Path.GetFileNameWithoutExtension(path);
            }
            else
            {
                var doc = await Task.Run(() => PdfFiles.RenderPage(bytes, choice.PageIndex, choice.Dpi, choice.Transparent));
                image = LayeredImage.FromDocument(doc, $"Page {choice.PageIndex + 1}");
                _suggestedName = $"{Path.GetFileNameWithoutExtension(path)}_page{choice.PageIndex + 1}";
            }

            // No current file: Ctrl+S must never overwrite the original (maybe many-page) PDF
            SetImage(image, null);
            _sourceInfo = choice.AllPagesAsLayers
                ? $"From PDF: {Path.GetFileName(path)}, all {pages.Count} pages – not saved yet"
                : $"From PDF: {Path.GetFileName(path)}, page {choice.PageIndex + 1} of {pages.Count} – not saved yet";
            UpdateStatusBar();
            RememberFolder(path);
            StatusText.Text = choice.AllPagesAsLayers
                ? $"{pages.Count} pages as layers (only page 1 is shown – tick the others in Layers)"
                : $"PDF page {choice.PageIndex + 1} of {pages.Count} · {image.Width} × {image.Height} px · {choice.Dpi} DPI";
        }
        catch (DllNotFoundException)
        {
            StatusText.Text = "Could not open PDF: pdfium.dll is missing. Run 'dotnet build' again.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open PDF: {ex.Message}";
        }
    }

    // Ctrl+S: save to the current file, or ask for a name the first time
    private async Task<bool> SaveAsync()
    {
        if (_currentFile == null) return await SaveAsAsync();
        return await SaveToPathAsync(_currentFile);
    }

    // Ctrl+Shift+S: always ask for name, folder and format
    private async Task<bool> SaveAsAsync()
    {
        var types = ImageFiles.SaveFormats
            .Select(f => new FilePickerFileType(f.Name) { Patterns = f.Extensions.Select(e => "*." + e).ToList() })
            .ToList();

        var suggestedName = _currentFile != null
            ? Path.GetFileNameWithoutExtension(_currentFile)
            : _suggestedName ?? "sprite";

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save image",
            SuggestedFileName = suggestedName,
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolderAsync(),
            FileTypeChoices = types
        });

        var path = file?.TryGetLocalPath();
        if (path == null) return false;

        // If the user typed no extension, use PNG
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";

        return await SaveToPathAsync(path);
    }

    private async Task<bool> SaveToPathAsync(string path)
    {
        Surface.DropFloating(); // a pasted piece that is still floating becomes part of the image
        Surface.CommitPreview();
        var image = Surface.Image;
        if (image == null) return false;

        try
        {
            var format = ImageFiles.FormatFromPath(path);
            StatusText.Text = "Saving…";

            await using (var stream = File.Create(path))
                await ImageFiles.SaveAsync(image, stream, format);

            _currentFile = path;
            _suggestedName = null;
            _sourceInfo = FileInfoText(path);
            SetDirty(false);
            RememberFolder(path);
            UpdateStatusBar();

            var note = "";
            if (!format.SupportsAlpha) note = $" (no transparency in {format.Name}, white background used)";
            if (image.Layers.Count > 1 && format.Format != ImageMagick.MagickFormat.Psd)
                note += " – layers merged in this file. Save as PSD to keep the layers";
            StatusText.Text = $"Saved {Path.GetFileName(path)}{note}";
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not save: {ex.Message}";
            return false;
        }
    }

    // "Save changes?" before something replaces the image. Returns false if the user cancelled
    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!_dirty) return true;

        var name = _currentFile != null ? Path.GetFileName(_currentFile) : "Untitled";
        var choice = await new SaveChangesDialog(name).ShowDialog<SaveChoice?>(this);

        return choice switch
        {
            SaveChoice.Save => await SaveAsync(),
            SaveChoice.DontSave => true,
            _ => false // Cancel or closed with X
        };
    }

    // ---------- Image menu, selection, clipboard, drag & drop, status bar ----------

    private void SetupImageAndSelection()
    {


        GridBox.IsCheckedChanged += (_, _) => Surface.ShowGrid = GridBox.IsChecked == true;

        // Right side: Layers on top, History below (each can be hidden, drag the bar between them)
        var layers = new LayersPanel(Surface);
        var history = new HistoryPanel(Surface);
        var splitter = new GridSplitter
        {
            Height = 6,
            Background = new SolidColorBrush(Color.Parse("#3C3C3C")),
            ResizeDirection = GridResizeDirection.Rows
        };
        var rightColumn = _rightColumn;
        Grid.SetRow(layers, 0);
        Grid.SetRow(splitter, 1);
        Grid.SetRow(history, 2);
        rightColumn.Children.Add(layers);
        rightColumn.Children.Add(splitter);
        rightColumn.Children.Add(history);
        LayersHost.Child = rightColumn;

        void UpdateRightSide()
        {
            bool showLayers = LayersBox.IsChecked == true, showHistory = HistoryBox.IsChecked == true;
            layers.IsVisible = showLayers;
            history.IsVisible = showHistory;
            splitter.IsVisible = showLayers && showHistory;
            // Only History: let it use the whole height
            rightColumn.RowDefinitions[0].Height = showLayers ? GridLength.Star : new GridLength(0);
            rightColumn.RowDefinitions[2].Height = !showHistory ? new GridLength(0)
                : showLayers ? new GridLength(_historyHeight) : GridLength.Star;
            LayersHost.IsVisible = showLayers || showHistory;
            _settings.LayersPanelOpen = showLayers;
            _settings.HistoryPanelOpen = showHistory;
            _settings.Save();
        }

        layers.CloseRequested += () => LayersBox.IsChecked = false;
        history.CloseRequested += () => HistoryBox.IsChecked = false;
        LayersBox.IsChecked = _settings.LayersPanelOpen;
        HistoryBox.IsChecked = _settings.HistoryPanelOpen;
        LayersBox.IsCheckedChanged += (_, _) => UpdateRightSide();
        HistoryBox.IsCheckedChanged += (_, _) => UpdateRightSide();
        UpdateRightSide();
        _updateRightSide = UpdateRightSide;
        SetupLayout();
        SetupPenAndTouch();
        Surface.LayersChanged += UpdateStatusBar;
        Surface.HistoryChanged += UpdateUndoInfo;
        Surface.Hint += message => StatusText.Text = message;

        // Status bar follows the mouse, the selection and the image size
        Surface.PixelHovered += (x, y) => { _hoverX = x; _hoverY = y; UpdateStatusBar(); };
        Surface.SelectionChanged += UpdateStatusBar;
        Surface.DocumentResized += () =>
        {
            var doc = Surface.Document!;
            StatusText.Text = $"{doc.Width} × {doc.Height} px · {doc.Dpi} DPI";
            ApplyUndoPreset();
            UpdateStatusBar();
        };

        // Drag an image file onto the window to open it
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetFiles()?.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var path = e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            if (await ConfirmDiscardAsync()) await OpenPathAsync(path);
        });

        // Ask before closing when there are unsaved changes
        Closing += async (_, e) =>
        {
            if (_closeConfirmed || !_dirty) return;
            e.Cancel = true;
            if (await ConfirmDiscardAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        };
    }

    // "LayerTest.psd · Photoshop document"
    private static string FileInfoText(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var format = ImageFiles.SaveFormats.FirstOrDefault(f => f.Extensions.Contains(ext));
        var type = format?.Name ?? $"{ext.ToUpperInvariant()} file";
        return $"{Path.GetFileName(path)} · {type}";
    }

    private void UpdateStatusBar()
    {
        var doc = Surface.Document;
        if (doc == null) return;

        var parts = new List<string> { _sourceInfo };
        if (_hoverX >= 0 && _hoverY >= 0 && _hoverX < doc.Width && _hoverY < doc.Height)
            parts.Add($"x {_hoverX}, y {_hoverY}");
        parts.Add($"{doc.Width} × {doc.Height} px");
        parts.Add($"Zoom {Surface.Zoom}x");
        if (Surface.Image is { } img && img.Layers.Count > 1)
            parts.Add($"Layer {img.Layers.Count - img.ActiveIndex} of {img.Layers.Count}: {img.Active.Name}"); // 1 = top
        if (Surface.Selection is { } sel)
            parts.Add($"Selection {sel.Width} × {sel.Height} at {sel.X}, {sel.Y}");
        if (_penText != null) parts.Add(_penText);

        StatusBarText.Text = string.Join("    |    ", parts);
    }

    // Rotate / flip the whole image as one undo step
    private void TransformImage(Func<PixelDocument, PixelDocument> op, string name)
    {
        Surface.DropFloating();
        var image = Surface.Image;
        if (image == null) return;
        Surface.ReplaceImage(image.Map(op), name); // every layer
    }

    // Size / Export: change size, convert to a screen or icon size, or export as a new file.
    // Uses the selection if something is selected, otherwise the whole image.
    private async Task SizeOrExportAsync()
    {
        Surface.DropFloating();
        Surface.CommitPreview();
        var image = Surface.Image;
        if (image == null) return;
        var doc = image.Flatten(); // what you see, all layers together

        var sel = Surface.Selection;
        var source = sel is { } s
            ? ImageOps.Crop(doc, s.X, s.Y, s.Width, s.Height)
            : doc;
        var sourceText = sel is { } r
            ? $"Source: selection {r.Width} × {r.Height} px (at {r.X}, {r.Y})"
            : $"Source: whole image {doc.Width} × {doc.Height} px";

        var result = await new SizeDialog(source.Width, source.Height, sourceText, sel != null)
            .ShowDialog<SizeResult?>(this);
        if (result == null) return;

        var converted = SizeConvert.ToSize(source, result.Width, result.Height, result.Mode, result.Smooth, result.WholeSteps);

        if (result.Action == SizeAction.Export)
        {
            var exported = await ExportAsync(converted);
            if (exported == null) return; // cancelled or failed

            // What next? Change the screen too, show the new file, or just keep it
            bool sameSize = converted.Width == doc.Width && converted.Height == doc.Height && sel == null;
            int next = await new QuestionDialog(
                    $"Exported {Path.GetFileName(exported)} ({converted.Width} × {converted.Height} px)",
                    $"Saved in: {Path.GetDirectoryName(exported)}" +
                    (sameSize ? "" : $"\n\nDo you also want to change the image on the screen to {converted.Width} × {converted.Height}? You can undo it with Ctrl+Z."),
                    sameSize ? "OK" : "Change image too", "Just save", "Show in folder")
                .ShowDialog<int?>(this) ?? 2; // closed with X = just save

            if (next == 1) ShowInExplorer(exported);
            if (next != 0 || sameSize) return;
        }

        if (converted == doc) return; // nothing changed

        // Apply: every layer gets the same crop and size change, so the layers are kept
        Surface.ReplaceImage(image.Map(layer =>
        {
            var part = sel is { } c ? ImageOps.Crop(layer, c.X, c.Y, c.Width, c.Height) : layer;
            return SizeConvert.ToSize(part, result.Width, result.Height, result.Mode, result.Smooth, result.WholeSteps);
        }), $"Size {result.Width} × {result.Height}");
        ZoomToFit();
        StatusText.Text = $"Image is now {converted.Width} × {converted.Height} px";
    }

    // Saves a picture as a new file without touching the open image or its file name
    // Returns the path of the new file, or null if cancelled / failed
    private async Task<string?> ExportAsync(PixelDocument picture)
    {
        var types = ImageFiles.SaveFormats
            .Select(f => new FilePickerFileType(f.Name) { Patterns = f.Extensions.Select(e => "*." + e).ToList() })
            .ToList();

        var baseName = _currentFile != null ? Path.GetFileNameWithoutExtension(_currentFile) : _suggestedName ?? "sprite";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export image",
            SuggestedFileName = $"{baseName}_{picture.Width}x{picture.Height}",
            DefaultExtension = "png",
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolderAsync(),
            FileTypeChoices = types
        });

        var path = file?.TryGetLocalPath();
        if (path == null) return null;
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";

        try
        {
            var format = ImageFiles.FormatFromPath(path);
            await using (var stream = File.Create(path))
                await ImageFiles.SaveAsync(picture, stream, format);
            RememberFolder(path);
            StatusText.Text = $"Exported to {path}";
            return path;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not export: {ex.Message}";
            return null;
        }
    }

    private void CropToSelection()
    {
        Surface.DropFloating();
        var image = Surface.Image;
        if (image == null || Surface.Selection is not { } sel)
        {
            StatusText.Text = "Select an area first (Select tool, S), then press Crop.";
            return;
        }

        Surface.ReplaceImage(image.Map(layer => ImageOps.Crop(layer, sel.X, sel.Y, sel.Width, sel.Height)), "Crop");
        ZoomToFit();
    }

    // Ctrl+C: copy the selection (or the whole image if nothing is selected)
    private async Task CopyAsync()
    {
        var piece = Surface.GetSelectedPixels() ?? (Surface.Document is { } d ? ImageOps.Crop(d, 0, 0, d.Width, d.Height) : null);
        if (piece == null) return;

        _clipboardPiece = piece;
        try
        {
            // Also put it on the Windows clipboard so other programs can paste it
            using var ms = new MemoryStream(await ImageFiles.ToPngBytesAsync(piece));
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(ms);
            if (Clipboard != null) await Clipboard.SetBitmapAsync(bitmap);
        }
        catch
        {
            // The internal copy still works if Windows' clipboard is busy
        }
        StatusText.Text = $"Copied {piece.Width} × {piece.Height} px";
    }

    private async Task CutAsync()
    {
        if (Surface.Selection == null) return;
        await CopyAsync();
        Surface.DeleteSelection();
    }

    // Ctrl+V: paste from the Windows clipboard (e.g. a screenshot), or from PaintShifter's own copy
    private async Task PasteAsync()
    {
        PixelDocument? piece = null;
        try
        {
            if (Clipboard != null && await Clipboard.TryGetBitmapAsync() is { } bitmap)
            {
                using var ms = new MemoryStream();
                bitmap.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                ms.Position = 0;
                piece = await ImageFiles.LoadAsync(ms, "clipboard.png");
                bitmap.Dispose();
            }
        }
        catch
        {
            // Clipboard had something we can't read: fall back to the internal copy
        }

        piece ??= _clipboardPiece;
        if (piece == null)
        {
            StatusText.Text = "Nothing to paste.";
            return;
        }

        // Paste at the top-left of what you can see (or at the selection)
        int x = 0, y = 0;
        if (Surface.Selection is { } sel) { x = sel.X; y = sel.Y; }
        else if (CanvasScroller.TranslatePoint(new Point(0, 0), Surface) is { } p)
        {
            x = Math.Max(0, (int)(p.X / Surface.Zoom));
            y = Math.Max(0, (int)(p.Y / Surface.Zoom));
        }

        SetTool(ToolType.Select);
        Surface.Paste(piece, x, y);
        StatusText.Text = $"Pasted {piece.Width} × {piece.Height} px – drag it to move, click outside to place it";
    }

    // Opens Explorer with the file selected (other systems: just the folder)
    private void ShowInExplorer(string file)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start("explorer.exe", $"/select,\"{file}\"");
            else
                OpenInExplorer(Path.GetDirectoryName(file)!);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open the folder: {ex.Message}";
        }
    }

    // ---------- Save folder setting ----------

    private void UpdateSaveFolderText() => SaveFolderText.Text = _settings.SaveFolder;

    private async Task ChangeSaveFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose save folder",
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolderAsync()
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;

        _settings.SaveFolder = path;
        _settings.LastFolder = null; // start in the new folder next time
        _settings.Save();
        UpdateSaveFolderText();
    }

    private static void OpenInExplorer(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch
        {
            // Ignore: opening a folder is not important enough to crash for
        }
    }

    // ---------- Undo memory ----------

    private void SetupUndoMemory()
    {
        // Each item shows a simple hint: how many undos you get on a Full HD image
        foreach (var p in UndoPresets)
        {
            long fullHd = StepsFor(p.Bytes, 1920, 1080);
            UndoMemoryBox.Items.Add($"{p.Label}  (≈ {fullHd:N0} undos on Full HD)");
        }

        int index = _settings.UndoPresetIndex;
        if (index < 0 || index >= UndoPresets.Length)
        {
            // Pick the biggest preset this PC can handle (10 % slack because Windows reports a bit less)
            index = 0;
            for (int i = 0; i < UndoPresets.Length; i++)
                if (UndoPresets[i].RamGb <= _ramGb * 1.1) index = i;
        }

        UndoMemoryBox.SelectedIndex = index;
        UndoMemoryBox.SelectionChanged += (_, _) =>
        {
            _settings.UndoPresetIndex = UndoMemoryBox.SelectedIndex;
            _settings.Save();
            ApplyUndoPreset();
        };
    }

    // How many undo steps fit for an image of the given size
    private static long StepsFor(long bytes, int width, int height) =>
        bytes / ((long)width * height * 4);

    private void ApplyUndoPreset()
    {
        int index = UndoMemoryBox.SelectedIndex;
        var doc = Surface.Document;
        if (index < 0 || doc == null) return;

        var preset = UndoPresets[index];
        Surface.History.MaxBytes = preset.Bytes;

        bool tooMuch = preset.RamGb > _ramGb * 1.1;

        _undoTooMuch = tooMuch;
        UpdateUndoInfo();
    }

    private bool _undoTooMuch;

    private static string UsedText(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(0, bytes) / 1024.0:0} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private static string SizeText(long bytes) =>
        bytes >= 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024 * 1024):0.#} GB" : $"{bytes / (1024.0 * 1024):0} MB";

    // Live undo info: what is saved now, and the worst case (every step changes the whole image)
    private void UpdateUndoInfo()
    {
        int index = UndoMemoryBox.SelectedIndex;
        var image = Surface.Image;
        if (index < 0 || image == null) return;
        var preset = UndoPresets[index];
        var history = Surface.History;

        long worst = StepsFor(preset.Bytes, image.Width, image.Height);

        UndoInfo.Text =
            $"This PC: {_ramGb:0} GB RAM\n" +
            $"Saved now: {history.UndoCount:N0} {(history.UndoCount == 1 ? "step" : "steps")} · {UsedText(history.UsedBytes)} of {SizeText(preset.Bytes)}\n" +
            $"Room for at least ≈ {worst:N0} big steps. Small strokes only store the changed area, so many more fit." +
            (_undoTooMuch ? "\nWarning: more than this PC is made for" : "");

        UndoInfo.Foreground = _undoTooMuch ? Brushes.Orange : new SolidColorBrush(Color.Parse("#AAAAAA"));
    }

    // ---------- Palette and tools ----------

    private void BuildPalette()
    {
        Palette.Children.Clear();
        _presetBoxes.Clear();

        // First box: always transparent (works like an eraser), locked. Shown as a checkerboard
        _transparentBox = MakeColorBox();
        _transparentBox.Child = new CheckerCanvas { CellSize = 5 };
        ToolTip.SetTip(_transparentBox, "Transparent: draw or fill to erase pixels");
        _transparentBox.PointerPressed += (_, e) =>
        {
            SetColor(TransparentColor);
            SetActiveBox(_transparentBox, -1);
            e.Handled = true;
        };
        Palette.Children.Add(_transparentBox);

        while (_settings.PaletteOverrides.Count < PaletteColors.Length) _settings.PaletteOverrides.Add("");

        for (int i = 0; i < PaletteColors.Length; i++)
        {
            int slot = i; // capture for the lambda
            var box = MakeColorBox();
            box.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return; // menu
                SetColor(PaletteColor(slot));
                SetActiveBox(box, presetSlot: slot); // the spectrum now edits this box
                e.Handled = true;
            };
            box.ContextMenu = MakePaletteBoxMenu(slot);
            _presetBoxes.Add(box);
            Palette.Children.Add(box);
            DrawPaletteSlot(slot);
        }
    }

    // Palette colour: the user's edit if there is one, otherwise the default
    private Color PaletteColor(int slot) =>
        Color.TryParse(_settings.PaletteOverrides[slot], out var c) ? c : Color.Parse(PaletteColors[slot]);

    private void DrawPaletteSlot(int slot)
    {
        var c = PaletteColor(slot);
        _presetBoxes[slot].Background = new SolidColorBrush(c);
        ToolTip.SetTip(_presetBoxes[slot], $"{ToHex(c)} · right-click to reset");
    }

    // Right-click menu for palette boxes: put the colours back to the defaults
    private ContextMenu MakePaletteBoxMenu(int slot)
    {
        var reset = new MenuItem { Header = "Reset this colour" };
        reset.Click += (_, _) =>
        {
            _settings.PaletteOverrides[slot] = "";
            _settings.Save();
            DrawPaletteSlot(slot);
            if (_activePresetSlot == slot) SetColor(PaletteColor(slot));
        };

        var resetAll = new MenuItem { Header = "Reset all palette colours" };
        resetAll.Click += (_, _) =>
        {
            for (int i = 0; i < PaletteColors.Length; i++)
            {
                _settings.PaletteOverrides[i] = "";
                DrawPaletteSlot(i);
            }
            _settings.Save();
            if (_activePresetSlot >= 0) SetColor(PaletteColor(_activePresetSlot));
        };

        return new ContextMenu { ItemsSource = new object[] { reset, resetAll } };
    }

    private static Border MakeColorBox() => new()
    {
        Height = 19,
        Margin = new Thickness(1),
        BorderBrush = Brushes.Gray,
        BorderThickness = new Thickness(1),
        Cursor = new Cursor(StandardCursorType.Hand),
        ClipToBounds = true
    };

    // The active box gets a thick white frame, all others a thin grey one
    private void SetActiveBox(Border? box, int customSlot = -1, int presetSlot = -1)
    {
        foreach (var b in _presetBoxes.Concat(_customBoxes).Append(_transparentBox!))
        {
            if (b == null) continue;
            b.BorderBrush = Brushes.Gray;
            b.BorderThickness = new Thickness(1);
        }

        _activeBox = box;
        _activeCustomSlot = customSlot;
        _activePresetSlot = presetSlot;

        if (box != null)
        {
            box.BorderBrush = Brushes.White;
            box.BorderThickness = new Thickness(2.5);
        }
    }

    // Sets the pen colour and updates swatch, hex box and spectrum (does not touch any box)
    private void SetColor(Color c)
    {
        if (_settingColor) return;
        _settingColor = true;

        Surface.PenColor = c;
        ColorSwatch.Background = new SolidColorBrush(c);
        UseColorBar.Background = new SolidColorBrush(c);
        ColorPick.Color = c;
        HexBox.Text = c.A == 0 ? "Transparent" : ToHex(c);
        StyleCanvasTextBox();

        // Picking a colour switches from eraser / picker back to the pencil (other tools stay)
        if (Surface.Tool is ToolType.Eraser or ToolType.Picker)
            SetTool(ToolType.Pencil);

        _settingColor = false;
    }

    // A colour chosen in the spectrum or hex box goes into the active box (palette or "My colors").
    // If the transparent box is active, it goes into the first empty "My colors" box instead.
    private void ApplyChosenColor(Color c)
    {
        if (c.A == 0) c = Color.FromArgb(255, c.R, c.G, c.B); // never make an invisible colour box
        var hex = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

        if (_activePresetSlot >= 0)
        {
            _settings.PaletteOverrides[_activePresetSlot] = hex;
            _settings.Save();
            DrawPaletteSlot(_activePresetSlot);
        }
        else
        {
            int slot = _activeCustomSlot;
            if (slot < 0) slot = _settings.CustomColors.FindIndex(h => !Color.TryParse(h, out _));

            if (slot >= 0 && slot < CustomColorSlots)
            {
                _settings.CustomColors[slot] = hex;
                _settings.Save();
                DrawCustomSlot(slot);
                SetActiveBox(_customBoxes[slot], customSlot: slot);
            }
        }

        SetColor(c);
    }

    // #RRGGBB, or #AARRGGBB when the colour is semi-transparent
    private static string ToHex(Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------- Bottom row: the user's own colours ----------

    private void BuildCustomPalette()
    {
        // Make sure the saved list always has one entry per box
        while (_settings.CustomColors.Count < CustomColorSlots) _settings.CustomColors.Add("");

        CustomPalette.Children.Clear();
        _customBoxes.Clear();

        // The user's own colours
        for (int i = 0; i < CustomColorSlots; i++)
        {
            int slot = i; // capture for the lambda
            var box = MakeColorBox();
            box.PointerPressed += (_, e) => OnCustomColorPressed(slot, e);
            box.ContextMenu = MakeCustomBoxMenu(slot);
            _customBoxes.Add(box);
            CustomPalette.Children.Add(box);
            DrawCustomSlot(slot);
        }
    }

    private void DrawCustomSlot(int slot)
    {
        var box = _customBoxes[slot];
        var hex = _settings.CustomColors[slot];

        if (Color.TryParse(hex, out var color))
        {
            box.Background = new SolidColorBrush(color);
            box.Child = null;
            ToolTip.SetTip(box, $"{ToHex(color)} · right-click to clear or replace");
        }
        else
        {
            // Empty box: dark with a "+"
            box.Background = new SolidColorBrush(Color.Parse("#2B2B2B"));
            box.Child = new TextBlock
            {
                Text = "+",
                Foreground = Brushes.Gray,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            ToolTip.SetTip(box, "Empty: click to choose a colour for this box");
        }
    }

    private void OnCustomColorPressed(int slot, PointerPressedEventArgs e)
    {
        // Right-click opens the box menu (see BuildCustomPalette)
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;

        SetActiveBox(_customBoxes[slot], slot); // the spectrum now edits this box

        if (Color.TryParse(_settings.CustomColors[slot], out var saved))
        {
            SetColor(saved);
        }
        else
        {
            // Empty "+" box: open the spectrum so the user can pick a colour for it
            ChangeColorButton.IsChecked = true;
        }

        e.Handled = true;
    }

    // Right-click menu for the user's own colour boxes
    private ContextMenu MakeCustomBoxMenu(int slot)
    {
        var replace = new MenuItem { Header = "Put current colour here" };
        replace.Click += (_, _) =>
        {
            var c = Surface.PenColor;
            if (c.A == 0) return; // transparent has its own box
            _settings.CustomColors[slot] = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
            _settings.Save();
            DrawCustomSlot(slot);
            SetActiveBox(_customBoxes[slot], slot);
        };

        var clear = new MenuItem { Header = "Clear this box" };
        clear.Click += (_, _) => ClearCustomSlot(slot);

        var clearAll = new MenuItem { Header = "Clear all my colours" };
        clearAll.Click += (_, _) =>
        {
            for (int i = 0; i < CustomColorSlots; i++) ClearCustomSlot(i);
        };

        return new ContextMenu { ItemsSource = new object[] { replace, clear, new Separator(), clearAll } };
    }

    private void ClearCustomSlot(int slot)
    {
        _settings.CustomColors[slot] = "";
        _settings.Save();
        DrawCustomSlot(slot);
        if (_activeCustomSlot == slot) SetActiveBox(_presetBoxes[0], presetSlot: 0); // fall back to black
    }

    private void SetTool(ToolType tool)
    {
        // Leaving the Text tool keeps the text that was being written
        if (Surface.Tool == ToolType.Text && tool != ToolType.Text) CommitCanvasText();

        Surface.Tool = tool;
        TextPanel.IsVisible = tool == ToolType.Text;
        TextButton.IsChecked = tool == ToolType.Text;
        SelectButton.IsChecked = tool == ToolType.Select;
        if (tool != ToolType.Select) Surface.ClearSelection(); // other tools: place a moved/pasted piece
        ZoomToolButton.IsChecked = tool == ToolType.Zoom;
        PencilButton.IsChecked = tool == ToolType.Pencil;
        EraserButton.IsChecked = tool == ToolType.Eraser;
        FillButton.IsChecked = tool == ToolType.Fill;
        PickerButton.IsChecked = tool == ToolType.Picker;
        LineButton.IsChecked = tool == ToolType.Line;
        RectButton.IsChecked = tool == ToolType.Rectangle;
        EllipseButton.IsChecked = tool == ToolType.Ellipse;
        TriangleButton.IsChecked = tool == ToolType.Triangle;
    }

    // ---------- Keyboard shortcuts ----------

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return; // e.g. a text box already used Ctrl+C / Ctrl+Z itself

        // While typing in a text field, plain keys are letters - only Ctrl/Alt shortcuts and F1–F12 work
        if (e.Source is TextBox)
        {
            bool withCtrlOrAlt = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != 0;
            bool functionKey = e.Key is >= Key.F1 and <= Key.F12;
            if (!withCtrlOrAlt && !functionKey) return;
        }

        await _commands.TryHandleAsync(e);
    }

    // ---------- Screen layout: compact on small (laptop) screens, full on big monitors ----------

    private readonly Grid _rightColumn = new() { RowDefinitions = new RowDefinitions("*,Auto,190") };
    private double _historyHeight = 190;
    private Action? _updateRightSide;
    private bool _compact;
    private bool _layoutApplied;

    private static readonly string[] LayoutChoices = { "Auto (by window size)", "Compact (small screens)", "Full (big screens)" };

    private void SetupLayout()
    {
        foreach (var choice in LayoutChoices) LayoutBox.Items.Add(choice);
        LayoutBox.SelectedIndex = Math.Clamp(_settings.LayoutMode, 0, 2);
        LayoutBox.SelectionChanged += (_, _) =>
        {
            _settings.LayoutMode = Math.Max(0, LayoutBox.SelectedIndex);
            _settings.Save();
            ApplyLayout();
        };
        ToolTip.SetTip(LayoutBox, "Auto picks Compact when the window is small (e.g. a laptop screen) and Full on a big monitor");

        // Auto follows the window: drag it from the laptop to the big screen and it switches
        SizeChanged += (_, _) => ApplyLayout();
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        var size = ClientSize;
        bool small = size.Height < 820 || size.Width < 1400;
        bool compact = _settings.LayoutMode switch { 1 => true, 2 => false, _ => small };

        LayoutInfo.Text = $"Now: {(compact ? "compact" : "full")} · window {size.Width:0} × {size.Height:0}";
        if (compact == _compact && _layoutApplied) return;
        _layoutApplied = true;
        _compact = compact;

        // Compact: narrower side panels and a lower History panel, so the drawing gets more room
        LeftPanel.Width = 230; // the size boxes need this width
        LayersHost.Width = compact ? 225 : 250;
        _historyHeight = compact ? 150 : 190;
        _updateRightSide?.Invoke();
    }

    // ---------- Pen and touch screen ----------

    private static readonly string[] FingerChoices = { "Finger: move and pinch-zoom", "Finger: draws (zoom outside the image)" };
    private string? _penText; // "Pen 64% → 6 px" while drawing with the pen

    private int _pinchStartZoom; // zoom when the two-finger pinch started (0 = no pinch going on)

    private void SetupPenAndTouch()
    {
        PenPressureBox.IsChecked = _settings.PenPressure;
        Surface.PenPressure = _settings.PenPressure;
        PenPressureBox.IsCheckedChanged += (_, _) =>
        {
            _settings.PenPressure = Surface.PenPressure = PenPressureBox.IsChecked == true;
            _settings.Save();
        };

        foreach (var choice in FingerChoices) FingerModeBox.Items.Add(choice);
        FingerModeBox.SelectedIndex = _settings.FingerDraws ? 1 : 0;
        Surface.FingerDraws = _settings.FingerDraws;
        FingerModeBox.SelectionChanged += (_, _) =>
        {
            _settings.FingerDraws = Surface.FingerDraws = FingerModeBox.SelectedIndex == 1;
            _settings.Save();
            UpdateTouchScrolling();
        };
        ToolTip.SetTip(FingerModeBox, "Move and pinch-zoom: one finger drags the image around, two fingers zoom. Draws: a finger on the image paints like the mouse; pinch on the grey area around the image to zoom.");

        Surface.PenInfo += text => { _penText = text; UpdateStatusBar(); };

        // Two fingers = zoom. Avalonia's built-in pinch gesture keeps track of the fingers for us.
        // One finger (in "move and pinch-zoom" mode) is handled by the ScrollViewer's own touch scrolling
        CanvasScroller.GestureRecognizers.Add(new PinchGestureRecognizer());
        // "Finger draws": a finger that lands on the image is kept away from the pinch zoom completely
        // (from press to release), so drawing can never turn into zooming. Pinch on the grey area instead
        var drawingFingers = new HashSet<int>();
        CanvasScroller.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type != PointerType.Touch || !Surface.FingerDraws) return;
            if (!new Rect(Surface.Bounds.Size).Contains(e.GetPosition(Surface))) return;
            drawingFingers.Add(e.Pointer.Id);
            e.PreventGestureRecognition();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        CanvasScroller.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (drawingFingers.Contains(e.Pointer.Id)) e.PreventGestureRecognition();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        CanvasScroller.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (drawingFingers.Remove(e.Pointer.Id)) e.PreventGestureRecognition();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        CanvasScroller.AddHandler(PointerCaptureLostEvent, (_, e) => drawingFingers.Remove(e.Pointer.Id),
            Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);

        CanvasScroller.AddHandler(PinchEvent, (_, e) =>
        {
            if (Surface.PenRecentlyUsed) return; // a hand resting on the screen while using the pen
            if (_pinchStartZoom == 0)
            {
                _pinchStartZoom = Surface.Zoom;
                Surface.CancelStroke(); // "Finger draws": the first finger was not drawing after all
            }

            int zoom = Math.Clamp((int)Math.Round(_pinchStartZoom * e.Scale), 1, 64);
            if (zoom != Surface.Zoom)
            {
                var onSurface = CanvasScroller.TranslatePoint(e.ScaleOrigin, Surface) ?? e.ScaleOrigin;
                ZoomAround(zoom, onSurface, e.ScaleOrigin); // the image stays under the fingers
            }
            e.Handled = true;
        });
        CanvasScroller.AddHandler(PinchEndedEvent, (_, _) =>
        {
            _pinchStartZoom = 0;
            Surface.ForgetAllFingers();
        });

        // The ScrollViewer's built-in one-finger scrolling would steal a finger that draws, so it is
        // only switched on in "move and pinch-zoom" mode
        CanvasScroller.TemplateApplied += (_, _) => Dispatcher.UIThread.Post(UpdateTouchScrolling);
        UpdateTouchScrolling();
    }

    private ScrollGestureRecognizer? _touchScroll;   // the ScrollViewer's own one-finger scrolling
    private ScrollContentPresenter? _touchScrollOwner;

    private void UpdateTouchScrolling()
    {
        if (_touchScroll == null)
        {
            _touchScrollOwner = CanvasScroller.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault();
            _touchScroll = _touchScrollOwner?.GestureRecognizers.OfType<ScrollGestureRecognizer>().FirstOrDefault();
            if (_touchScroll == null) return; // not built yet, TemplateApplied calls again
        }

        bool has = _touchScrollOwner!.GestureRecognizers.Contains(_touchScroll);
        if (Surface.FingerDraws && has) _touchScrollOwner.GestureRecognizers.Remove(_touchScroll);
        if (!Surface.FingerDraws && !has) _touchScrollOwner.GestureRecognizers.Add(_touchScroll);
    }

    // ---------- Commands: every action, its name and its keyboard shortcut ----------

    private readonly CommandRegistry _commands = new();

    private static Shortcut Key1(Key key) => new(key);
    private static Shortcut Ctrl(Key key) => new(key, KeyModifiers.Control);
    private static Shortcut CtrlShift(Key key) => new(key, KeyModifiers.Control | KeyModifiers.Shift);

    private void BuildCommands()
    {
        var c = _commands;
        var centre = () => (new Point(Surface.Bounds.Width / 2, Surface.Bounds.Height / 2),
                            new Point(CanvasScroller.Viewport.Width / 2, CanvasScroller.Viewport.Height / 2));

        // File
        c.Add("File", "file.new", "New image", NewDocumentAsync, "Uses the size under New Document", Ctrl(Key.N));
        c.Add("File", "file.open", "Open…", OpenAsync, "Images, PSD with layers, PDF pages", Ctrl(Key.O));
        c.Add("File", "file.save", "Save", async () => await SaveAsync(), "", Ctrl(Key.S));
        c.Add("File", "file.saveas", "Save As…", async () => await SaveAsAsync(), "Choose name and format", CtrlShift(Key.S));
        c.Add("File", "file.export", "Export…", SizeOrExportAsync, "Save a copy in any size and format", Ctrl(Key.E));
        c.Add("File", "file.batch", "Batch convert…", () => new BatchWindow(_settings.StartFolder).ShowDialog(this),
            "Convert many images at once");

        // Edit
        c.Add("Edit", "edit.undo", "Undo", Surface.Undo, "", Ctrl(Key.Z));
        c.Add("Edit", "edit.redo", "Redo", Surface.Redo, "", Ctrl(Key.Y), CtrlShift(Key.Z));
        c.Add("Edit", "edit.copy", "Copy", CopyAsync, "The selection, or the whole layer", Ctrl(Key.C));
        c.Add("Edit", "edit.cut", "Cut", CutAsync, "", Ctrl(Key.X));
        c.Add("Edit", "edit.paste", "Paste", PasteAsync, "Also screenshots from Windows", Ctrl(Key.V));
        c.Add("Edit", "edit.selectall", "Select all", () => { SetTool(ToolType.Select); Surface.SelectAll(); }, "", Ctrl(Key.A));
        c.Add("Edit", "edit.delete", "Delete selection", Surface.DeleteSelection, "Makes the selected area transparent", Key1(Key.Delete));
        c.Add("Edit", "edit.place", "Place / deselect", Surface.ClearSelection, "Drops a pasted or moved piece", Key1(Key.Enter));
        c.Add("Edit", "edit.escape", "Cancel", () => { ChangeColorButton.IsChecked = false; Surface.ClearSelection(); },
            "Closes the colour picker, removes the selection", Key1(Key.Escape));

        // Tools
        void Tool(string id, string name, ToolType tool, Key key, string description = "") =>
            c.Add("Tools", id, name, () => SetTool(tool), description, Key1(key));
        Tool("tool.pencil", "Pencil", ToolType.Pencil, Key.B, "Right mouse button erases");
        Tool("tool.eraser", "Eraser", ToolType.Eraser, Key.E);
        Tool("tool.fill", "Fill", ToolType.Fill, Key.G);
        Tool("tool.picker", "Colour picker", ToolType.Picker, Key.I);
        Tool("tool.text", "Text", ToolType.Text, Key.A);
        Tool("tool.zoom", "Zoom tool", ToolType.Zoom, Key.Z, "Drag a box to zoom in, right-click to zoom out");
        Tool("tool.select", "Select", ToolType.Select, Key.S, "Drag to select, drag inside to move");
        Tool("tool.line", "Line", ToolType.Line, Key.L, "Shift = straight angles");
        Tool("tool.rectangle", "Rectangle", ToolType.Rectangle, Key.R, "Shift = square");
        Tool("tool.ellipse", "Ellipse", ToolType.Ellipse, Key.O, "Shift = circle");
        Tool("tool.triangle", "Triangle", ToolType.Triangle, Key.T);

        // Image
        c.Add("Image", "image.size", "Size…", SizeOrExportAsync, "Screen, icon and sprite sizes, ×2 ×3 ×4", Ctrl(Key.W));
        c.Add("Image", "image.rotateleft", "Rotate left", () => TransformImage(ImageOps.RotateLeft, "Rotate left"));
        c.Add("Image", "image.rotateright", "Rotate right", () => TransformImage(ImageOps.RotateRight, "Rotate right"));
        c.Add("Image", "image.fliph", "Flip horizontal", () => TransformImage(ImageOps.FlipHorizontal, "Flip horizontal"));
        c.Add("Image", "image.flipv", "Flip vertical", () => TransformImage(ImageOps.FlipVertical, "Flip vertical"));
        c.Add("Image", "image.crop", "Crop to selection", CropToSelection, "", CtrlShift(Key.X));

        // Layers
        c.Add("Layers", "layer.new", "New layer", Surface.AddLayer, "", CtrlShift(Key.N));
        c.Add("Layers", "layer.duplicate", "Duplicate layer", Surface.DuplicateLayer, "", Ctrl(Key.J));
        c.Add("Layers", "layer.delete", "Delete layer", Surface.DeleteLayer);
        c.Add("Layers", "layer.up", "Move layer up", () => Surface.MoveLayer(+1));
        c.Add("Layers", "layer.down", "Move layer down", () => Surface.MoveLayer(-1));
        c.Add("Layers", "layer.merge", "Merge down", Surface.MergeDown);
        c.Add("Layers", "layer.flatten", "Flatten image", Surface.FlattenImage);

        // View
        c.Add("View", "view.fit", "Zoom to fit", ZoomToFit, "", Ctrl(Key.D0), Ctrl(Key.NumPad0));
        c.Add("View", "view.100", "Zoom 100%", () => { var (a, b) = centre(); ZoomAround(1, a, b); }, "", Ctrl(Key.D1), Ctrl(Key.NumPad1));
        c.Add("View", "view.grid", "Pixel grid on / off", () => GridBox.IsChecked = GridBox.IsChecked != true, "From zoom 4x", Ctrl(Key.G));
        c.Add("View", "view.layers", "Layers panel", () => LayersBox.IsChecked = LayersBox.IsChecked != true, "", Key1(Key.F7), CtrlShift(Key.L));
        c.Add("View", "view.history", "History panel", () => HistoryBox.IsChecked = HistoryBox.IsChecked != true, "", Key1(Key.F8), CtrlShift(Key.H));
        c.Add("View", "view.pressure", "Pen pressure on / off", () => PenPressureBox.IsChecked = PenPressureBox.IsChecked != true,
            "Harder press = bigger brush");
        c.Add("View", "view.finger", "Finger draws / moves the view", () => FingerModeBox.SelectedIndex = FingerModeBox.SelectedIndex == 1 ? 0 : 1,
            "Touch screen: draw with a finger, or drag and pinch-zoom");
        c.Add("View", "view.guide", "User guide", OpenUserGuide, "How every button works, and what the program can and cannot do",
            new Shortcut(Key.F1, KeyModifiers.Shift));
        c.Add("View", "view.shortcuts", "Keyboard shortcuts", () => new ShortcutsWindow(_commands).ShowDialog(this), "List of all shortcuts", Key1(Key.F1), CtrlShift(Key.K));

        // Buttons run the same commands, and their tooltips show the shortcut
        Bind(NewButton, "file.new");
        Bind(OpenButton, "file.open");
        Bind(SaveButton, "file.save");
        Bind(SaveAsButton, "file.saveas");
        Bind(ExportButton, "file.export");
        Bind(BatchButton, "file.batch");
        Bind(UndoButton, "edit.undo");
        Bind(RedoButton, "edit.redo");
        Bind(PencilButton, "tool.pencil");
        Bind(EraserButton, "tool.eraser");
        Bind(FillButton, "tool.fill");
        Bind(PickerButton, "tool.picker");
        Bind(TextButton, "tool.text");
        Bind(ZoomToolButton, "tool.zoom");
        Bind(SelectButton, "tool.select");
        Bind(LineButton, "tool.line");
        Bind(RectButton, "tool.rectangle");
        Bind(EllipseButton, "tool.ellipse");
        Bind(TriangleButton, "tool.triangle");
        Bind(ResizeButton, "image.size");
        Bind(RotateLeftButton, "image.rotateleft");
        Bind(RotateRightButton, "image.rotateright");
        Bind(FlipHButton, "image.fliph");
        Bind(FlipVButton, "image.flipv");
        Bind(CropButton, "image.crop");
        Bind(FitButton, "view.fit");
        Bind(ActualSizeButton, "view.100");
        Bind(ShortcutsButton, "view.shortcuts");
        Bind(GuideButton, "view.guide");

        // The user's own shortcuts: load them, and save + refresh tooltips when they change
        c.LoadCustomShortcuts(_settings.CustomShortcuts);
        UpdateTooltips();
        c.ShortcutsChanged += () =>
        {
            _settings.CustomShortcuts = c.CustomShortcuts();
            _settings.Save();
            UpdateTooltips();
        };
    }

    private readonly List<(Button Button, AppCommand Command, string BaseTip, string? BaseLabel)> _boundButtons = new();

    private void UpdateTooltips()
    {
        foreach (var (button, command, baseTip, baseLabel) in _boundButtons)
        {
            var shortcut = command.ShortcutText;
            ToolTip.SetTip(button, shortcut.Length > 0 ? $"{baseTip} ({shortcut})" : baseTip);

            // Labels like "Pencil (B)" show the first shortcut
            if (baseLabel != null)
                button.Content = command.Shortcuts.Length > 0 ? $"{baseLabel} ({command.Shortcuts[0]})" : baseLabel;
        }
    }

    // Opens the user guide in the web browser. The guide is shipped next to the program (works offline);
    // if it is missing, the online version on GitHub is opened instead
    private const string OnlineGuide = "https://github.com/ronhr0626/PaintShifter/blob/main/docs/UserGuide.md";

    private void OpenUserGuide()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "UserGuide.html");
        try
        {
            Process.Start(new ProcessStartInfo { FileName = File.Exists(local) ? local : OnlineGuide, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open the user guide: {ex.Message}";
        }
    }

    // Button click -> command, tooltip = "Name (shortcut)" or the existing tip + shortcut
    private void Bind(Button button, string id)
    {
        var command = _commands.Get(id);
        button.Click += async (_, _) => await command.Run();

        // Base tip without the shortcut (the shortcut is added by UpdateTooltips, it can change)
        var tip = (ToolTip.GetTip(button) as string)?.Trim();
        bool onlyShortcut = tip != null && command.DefaultShortcuts.Any(s => s.ToString() == tip);
        if (string.IsNullOrEmpty(tip) || onlyShortcut)
            tip = command.Description.Length > 0 ? $"{command.Name} – {command.Description}" : command.Name;
        foreach (var s in command.DefaultShortcuts) tip = tip.Replace($" ({s})", "");

        // A label that ends with the shortcut, e.g. "Pencil (B)": remember the part before it
        string? baseLabel = null;
        if (button.Content is string label)
            foreach (var s in command.DefaultShortcuts)
                if (label.EndsWith($" ({s})")) baseLabel = label[..^($" ({s})".Length)];

        _boundButtons.Add((button, command, tip, baseLabel));
    }
}
