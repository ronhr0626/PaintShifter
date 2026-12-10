using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PaintShifter.Files;

namespace PaintShifter.Dialogs;

public record PdfImportResult(int PageIndex, int Dpi, bool AllPagesAsLayers, bool Transparent);

// Open PDF: choose page, resolution and background, with a small preview
public class PdfImportDialog : Window
{
    private static readonly (string Label, int Dpi)[] DpiChoices =
    {
        ("72 DPI – small", 72),
        ("96 DPI – screen", 96),
        ("150 DPI – good", 150),
        ("300 DPI – print quality", 300)
    };

    private readonly byte[] _pdf;
    private readonly List<PdfFiles.PageInfo> _pages;
    private readonly NumericUpDown _page;
    private readonly ComboBox _dpi = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _allLayers = new() { Content = "All pages as layers" };
    private readonly CheckBox _transparent = new() { Content = "Transparent background (no white paper)" };
    private readonly TextBlock _sizeText = new() { Foreground = Brushes.LightGray };
    private readonly Image _preview = new() { Width = 220, Height = 220, Stretch = Stretch.Uniform };
    private int _previewVersion;

    public PdfImportDialog(string fileName, byte[] pdf, List<PdfFiles.PageInfo> pages)
    {
        _pdf = pdf;
        _pages = pages;

        Title = "Open PDF";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        _page = new NumericUpDown
        {
            Minimum = 1, Maximum = pages.Count, Value = 1, Increment = 1, FormatString = "0", Width = 130
        };
        foreach (var d in DpiChoices) _dpi.Items.Add(d.Label);
        _dpi.SelectedIndex = 2;

        _allLayers.IsVisible = pages.Count > 1;
        ToolTip.SetTip(_allLayers, "Every page becomes its own layer – handy for comparing pages or making a sprite sheet");

        _page.ValueChanged += (_, _) => UpdateInfo(refreshPreview: true);
        _dpi.SelectionChanged += (_, _) => UpdateInfo(refreshPreview: false);
        _allLayers.IsCheckedChanged += (_, _) => { _page.IsEnabled = _allLayers.IsChecked != true; UpdateInfo(false); };
        _transparent.IsCheckedChanged += (_, _) => UpdateInfo(refreshPreview: true);

        var open = new Button
        {
            Content = "Open", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#0E639C")), Foreground = Brushes.White
        };
        open.Click += (_, _) => Close(new PdfImportResult(
            (int)(_page.Value ?? 1) - 1, DpiChoices[Math.Max(0, _dpi.SelectedIndex)].Dpi,
            _allLayers.IsChecked == true, _transparent.IsChecked == true));
        var cancel = new Button { Content = "Cancel", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close(null);

        Grid Row(string label, Control control)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        var options = new StackPanel
        {
            Spacing = 10,
            Width = 240,
            Children =
            {
                new TextBlock { Text = fileName, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = pages.Count == 1 ? "1 page" : $"{pages.Count} pages", Foreground = Brushes.Gray },
                Row("Page", _page),
                new TextBlock { Text = "Resolution" },
                _dpi,
                _allLayers,
                _transparent,
                _sizeText
            }
        };

        var previewBox = new Border
        {
            Width = 230, Height = 230,
            BorderBrush = new SolidColorBrush(Color.Parse("#555555")), BorderThickness = new Thickness(1),
            Child = new Grid { Children = { new Drawing.CheckerCanvas { CellSize = 8 }, _preview } }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { options, previewBox } },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { open, cancel }
                }
            }
        };

        UpdateInfo(refreshPreview: true);
    }

    private void UpdateInfo(bool refreshPreview)
    {
        int index = (int)(_page.Value ?? 1) - 1;
        if (index < 0 || index >= _pages.Count) return;
        int dpi = DpiChoices[Math.Max(0, _dpi.SelectedIndex)].Dpi;
        var page = _pages[index];

        double inchW = page.WidthPt / 72, inchH = page.HeightPt / 72;
        string paper = $"{inchW * 2.54:0.#} × {inchH * 2.54:0.#} cm";
        _sizeText.Text = _allLayers.IsChecked == true
            ? $"{_pages.Count} layers · {WidestPage(dpi)} × {TallestPage(dpi)} px"
            : $"Page {index + 1}: {paper}\nImage: {page.PixelWidth(dpi)} × {page.PixelHeight(dpi)} px";

        if (refreshPreview) _ = RefreshPreviewAsync(index);
    }

    private int WidestPage(int dpi) { int m = 1; foreach (var p in _pages) m = Math.Max(m, p.PixelWidth(dpi)); return m; }
    private int TallestPage(int dpi) { int m = 1; foreach (var p in _pages) m = Math.Max(m, p.PixelHeight(dpi)); return m; }

    // Small picture of the chosen page (rendered in the background so the dialog stays quick)
    private async Task RefreshPreviewAsync(int index)
    {
        int version = ++_previewVersion;
        var page = _pages[index];
        int dpi = Math.Max(10, (int)(220 * 72 / Math.Max(page.WidthPt, page.HeightPt)));
        bool transparent = _transparent.IsChecked == true;

        try
        {
            var doc = await Task.Run(() => PdfFiles.RenderPage(_pdf, index, dpi, transparent));
            if (version != _previewVersion) return; // user already picked another page

            var bmp = new WriteableBitmap(new PixelSize(doc.Width, doc.Height), new Vector(96, 96),
                PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using (var fb = bmp.Lock())
                for (int y = 0; y < doc.Height; y++)
                    Marshal.Copy(doc.Pixels, y * doc.Width * 4, fb.Address + y * fb.RowBytes, doc.Width * 4);
            _preview.Source = bmp;
        }
        catch
        {
            _preview.Source = null;
        }
    }
}
