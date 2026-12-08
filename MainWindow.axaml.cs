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

    public MainWindow()
    {
        InitializeComponent();

        // Start with an empty transparent 64x64 sprite
        Surface.Document = new PixelDocument(64, 64);
        Surface.Zoom = 8;
        Surface.BrushSize = 1;

        BuildPalette();
        SetColor(Colors.Black);

        // Tool buttons
        PencilButton.Click += (_, _) => SetTool(ToolType.Pencil);
        EraserButton.Click += (_, _) => SetTool(ToolType.Eraser);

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
        SetTool(ToolType.Pencil); // picking a colour switches back to pencil
    }

    private void SetTool(ToolType tool)
    {
        Surface.Tool = tool;
        PencilButton.IsChecked = tool == ToolType.Pencil;
        EraserButton.IsChecked = tool == ToolType.Eraser;
    }

    // Keyboard shortcuts: B = pencil, E = eraser
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Source is TextBox) return; // don't trigger while typing in a text field

        if (e.Key == Key.B) SetTool(ToolType.Pencil);
        if (e.Key == Key.E) SetTool(ToolType.Eraser);
    }
}