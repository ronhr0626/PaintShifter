using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PaintShifter.Drawing;
using PaintShifter.Files;
using PaintShifter.Tools;

namespace PaintShifter;

public partial class MainWindow : Window
{
    // Classic 16-colour palette
    private static readonly string[] PaletteColors =
    {
        "#000000", "#FFFFFF", "#7F7F7F", "#C3C3C3",
        "#880015", "#ED1C24", "#FF7F27", "#FFF200",
        "#22B14C", "#B5E61D", "#00A2E8", "#99D9EA",
        "#3F48CC", "#7092BE", "#A349A4", "#C8BFE7"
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

    private const int CustomColorSlots = 16;
    private bool _settingColor; // stops SetColor <-> ColorPicker from calling each other forever

    private bool _applyingPreset; // stops the size boxes from switching the preset to "Custom" while we fill them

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
        ColorPick.ColorChanged += (_, e) => SetColor(e.NewColor);
        SetColor(Colors.Black);
        SetupUndoMemory();
        SetupNewImagePresets();
        SetDocument(new PixelDocument(64, 64), null);
        UpdateSaveFolderText();

        // File buttons
        NewButton.Click += (_, _) => NewDocument();
        OpenButton.Click += async (_, _) => await OpenAsync();
        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveAsButton.Click += async (_, _) => await SaveAsAsync();

        // Settings buttons
        ChangeFolderButton.Click += async (_, _) => await ChangeSaveFolderAsync();
        OpenFolderButton.Click += (_, _) => OpenInExplorer(_settings.SaveFolder);

        // Tool buttons
        PencilButton.Click += (_, _) => SetTool(ToolType.Pencil);
        EraserButton.Click += (_, _) => SetTool(ToolType.Eraser);
        FillButton.Click += (_, _) => SetTool(ToolType.Fill);
        PickerButton.Click += (_, _) => SetTool(ToolType.Picker);

        // Picker tool sends the colour back here
        Surface.ColorPicked += SetColor;

        // Any change to the pixels marks the document as unsaved
        Surface.DocumentChanged += () => SetDirty(true);

        // Undo / redo buttons
        UndoButton.Click += (_, _) => Surface.Undo();
        RedoButton.Click += (_, _) => Surface.Redo();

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
        };

        // Ctrl + mouse wheel = zoom in/out (like Photoshop and Paint). Without Ctrl the wheel scrolls.
        CanvasScroller.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;

            int step = e.Delta.Y > 0 ? 1 : -1;
            ZoomSlider.Value = Math.Clamp(ZoomSlider.Value + step, ZoomSlider.Minimum, ZoomSlider.Maximum);
            e.Handled = true; // don't scroll at the same time
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Hex colour: type e.g. #FF8800 and press Enter
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Color.TryParse(HexBox.Text, out var c))
                SetColor(c);
        };
    }

    // ---------- Document ----------

    // Puts a new image on the canvas and picks a zoom that fits the window
    private void SetDocument(PixelDocument doc, string? file)
    {
        Surface.Document = doc; // also clears undo history
        GC.Collect(); // free memory from the previous image right away

        int fitZoom = Math.Clamp(640 / Math.Max(doc.Width, doc.Height), 1, 32);
        ZoomSlider.Value = fitZoom;
        Surface.Zoom = fitZoom;

        _currentFile = file;
        SetDirty(false);
        ApplyUndoPreset(); // step counts depend on image size
        StatusText.Text = $"{doc.Width} × {doc.Height} px · {doc.Dpi} DPI";
    }

    private void NewDocument()
    {
        int w = (int)(NewWidthBox.Value ?? 64);
        int h = (int)(NewHeightBox.Value ?? 64);
        SetDocument(new PixelDocument(w, h) { Dpi = SelectedDpi }, null);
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

        var file = files.FirstOrDefault();
        if (file == null) return;

        try
        {
            StatusText.Text = "Opening…";
            await using var stream = await file.OpenReadAsync();
            var doc = await ImageFiles.LoadAsync(stream, file.Name);

            var path = file.TryGetLocalPath();
            SetDocument(doc, path);
            RememberFolder(path);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not open: {ex.Message}";
        }
    }

    // Ctrl+S: save to the current file, or ask for a name the first time
    private async Task SaveAsync()
    {
        if (_currentFile == null)
        {
            await SaveAsAsync();
            return;
        }

        await SaveToPathAsync(_currentFile);
    }

    // Ctrl+Shift+S: always ask for name, folder and format
    private async Task SaveAsAsync()
    {
        var types = ImageFiles.SaveFormats
            .Select(f => new FilePickerFileType(f.Name) { Patterns = f.Extensions.Select(e => "*." + e).ToList() })
            .ToList();

        var suggestedName = _currentFile != null
            ? Path.GetFileNameWithoutExtension(_currentFile)
            : "sprite";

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
        if (path == null) return;

        // If the user typed no extension, use PNG
        if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";

        await SaveToPathAsync(path);
    }

    private async Task SaveToPathAsync(string path)
    {
        var doc = Surface.Document;
        if (doc == null) return;

        try
        {
            var format = ImageFiles.FormatFromPath(path);
            StatusText.Text = "Saving…";

            await using (var stream = File.Create(path))
                await ImageFiles.SaveAsync(doc, stream, format);

            _currentFile = path;
            SetDirty(false);
            RememberFolder(path);

            StatusText.Text = format.SupportsAlpha
                ? $"Saved {Path.GetFileName(path)}"
                : $"Saved {Path.GetFileName(path)} (no transparency in {format.Name}, white background used)";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not save: {ex.Message}";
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

        // Steps for the current image + hints for common image sizes
        long current = StepsFor(preset.Bytes, doc.Width, doc.Height);
        long fullHd = StepsFor(preset.Bytes, 1920, 1080);
        long uhd4k = StepsFor(preset.Bytes, 3840, 2160);
        long photo = StepsFor(preset.Bytes, 4000, 3000);

        UndoInfo.Text =
            $"This PC: {_ramGb:0} GB RAM\n" +
            $"This image ({doc.Width}×{doc.Height}): ≈ {current:N0} steps\n" +
            $"Full HD: ≈ {fullHd:N0} · 4K: ≈ {uhd4k:N0} · Photo 12 MP: ≈ {photo:N0}" +
            (tooMuch ? "\nWarning: more than this PC is made for" : "");

        UndoInfo.Foreground = tooMuch ? Brushes.Orange : new SolidColorBrush(Color.Parse("#AAAAAA"));
    }

    // ---------- Palette and tools ----------

    private void BuildPalette()
    {
        foreach (var hex in PaletteColors)
        {
            var color = Color.Parse(hex);
            var swatch = new Border
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(2),
                Background = new SolidColorBrush(color),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            swatch.PointerPressed += (_, _) => SetColor(color);
            Palette.Children.Add(swatch);
        }
    }

    private void SetColor(Color c)
    {
        if (_settingColor) return;
        _settingColor = true;

        Surface.PenColor = c;
        ColorSwatch.Background = new SolidColorBrush(c);
        ColorPick.Color = c;
        HexBox.Text = ToHex(c);

        // Picking a colour switches back to a painting tool (keep Fill if it is active)
        if (Surface.Tool != ToolType.Fill)
            SetTool(ToolType.Pencil);

        _settingColor = false;
    }

    // #RRGGBB, or #AARRGGBB when the colour is semi-transparent
    private static string ToHex(Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------- My colors (custom colour boxes) ----------

    private void BuildCustomPalette()
    {
        // Make sure the saved list always has one entry per box
        while (_settings.CustomColors.Count < CustomColorSlots) _settings.CustomColors.Add("");

        CustomPalette.Children.Clear();
        for (int i = 0; i < CustomColorSlots; i++)
        {
            int slot = i; // capture for the lambda
            var box = new Border
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(2),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            box.PointerPressed += (_, e) => OnCustomColorPressed(slot, e);
            CustomPalette.Children.Add(box);
            DrawCustomSlot(slot);
        }
    }

    private void DrawCustomSlot(int slot)
    {
        var box = (Border)CustomPalette.Children[slot];
        var hex = _settings.CustomColors[slot];

        if (Color.TryParse(hex, out var color))
        {
            box.Background = new SolidColorBrush(color);
            box.Child = null;
            ToolTip.SetTip(box, ToHex(color));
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
            ToolTip.SetTip(box, "Empty: click to save the current colour here");
        }
    }

    private void OnCustomColorPressed(int slot, PointerPressedEventArgs e)
    {
        bool right = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
        bool empty = !Color.TryParse(_settings.CustomColors[slot], out var saved);

        if (right || empty)
        {
            // Save the current colour into this box
            var c = Surface.PenColor;
            _settings.CustomColors[slot] = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
            _settings.Save();
            DrawCustomSlot(slot);
        }
        else
        {
            SetColor(saved);
        }

        e.Handled = true;
    }

    private void SetTool(ToolType tool)
    {
        Surface.Tool = tool;
        PencilButton.IsChecked = tool == ToolType.Pencil;
        EraserButton.IsChecked = tool == ToolType.Eraser;
        FillButton.IsChecked = tool == ToolType.Fill;
        PickerButton.IsChecked = tool == ToolType.Picker;
    }

    // ---------- Keyboard shortcuts ----------

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Source is TextBox) return; // don't trigger while typing in a text field

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z: Surface.Undo(); break;
                case Key.Y: Surface.Redo(); break;
                case Key.N: NewDocument(); break;
                case Key.O: await OpenAsync(); break;
                case Key.S when shift: await SaveAsAsync(); break;
                case Key.S: await SaveAsync(); break;
            }
            return;
        }

        if (e.Key == Key.B) SetTool(ToolType.Pencil);
        if (e.Key == Key.E) SetTool(ToolType.Eraser);
        if (e.Key == Key.G) SetTool(ToolType.Fill);
        if (e.Key == Key.I) SetTool(ToolType.Picker);
    }
}
