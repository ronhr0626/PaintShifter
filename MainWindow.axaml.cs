using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PaintShifter.Drawing;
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

    // Total RAM in this machine, read from .NET
    private readonly double _ramGb =
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);

    public MainWindow()
    {
        InitializeComponent();

        // Start with an empty transparent 64x64 sprite
        Surface.Document = new PixelDocument(64, 64);
        Surface.Zoom = 8;
        Surface.BrushSize = 1;

        BuildPalette();
        SetColor(Colors.Black);
        SetupUndoMemory();

        // Tool buttons
        PencilButton.Click += (_, _) => SetTool(ToolType.Pencil);
        EraserButton.Click += (_, _) => SetTool(ToolType.Eraser);
        FillButton.Click += (_, _) => SetTool(ToolType.Fill);
        PickerButton.Click += (_, _) => SetTool(ToolType.Picker);

        // Picker tool sends the colour back here
        Surface.ColorPicked += SetColor;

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

        // Hex colour: type e.g. #FF8800 and press Enter
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Color.TryParse(HexBox.Text, out var c))
                SetColor(c);
        };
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

        // Pick the biggest preset this PC can handle (10 % slack because Windows reports a bit less)
        int best = 0;
        for (int i = 0; i < UndoPresets.Length; i++)
            if (UndoPresets[i].RamGb <= _ramGb * 1.1) best = i;

        UndoMemoryBox.SelectionChanged += (_, _) => ApplyUndoPreset();
        UndoMemoryBox.SelectedIndex = best; // triggers ApplyUndoPreset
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
        Surface.PenColor = c;
        ColorSwatch.Background = new SolidColorBrush(c);
        HexBox.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        // Picking a colour switches back to a painting tool (keep Fill if it is active)
        if (Surface.Tool != ToolType.Fill)
            SetTool(ToolType.Pencil);
    }

    private void SetTool(ToolType tool)
    {
        Surface.Tool = tool;
        PencilButton.IsChecked = tool == ToolType.Pencil;
        EraserButton.IsChecked = tool == ToolType.Eraser;
        FillButton.IsChecked = tool == ToolType.Fill;
        PickerButton.IsChecked = tool == ToolType.Picker;
    }

    // Keyboard shortcuts
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Source is TextBox) return; // don't trigger while typing in a text field

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (ctrl && e.Key == Key.Z) { Surface.Undo(); return; }
        if (ctrl && e.Key == Key.Y) { Surface.Redo(); return; }

        if (e.Key == Key.B) SetTool(ToolType.Pencil);
        if (e.Key == Key.E) SetTool(ToolType.Eraser);
        if (e.Key == Key.G) SetTool(ToolType.Fill);
        if (e.Key == Key.I) SetTool(ToolType.Picker);
    }
}