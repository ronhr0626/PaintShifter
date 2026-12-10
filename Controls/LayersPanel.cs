using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PaintShifter.Drawing;

namespace PaintShifter.Controls;

// The Layers panel on the right: list of layers (top layer first), buttons and opacity
public class LayersPanel : UserControl
{
    private const int ThumbSize = 40;

    private readonly DrawingSurface _surface;
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 100, Value = 100, Margin = new Thickness(0, -8, 0, -8) };
    private readonly TextBlock _opacityText = new() { Text = "Opacity 100%", Foreground = Brushes.LightGray };
    private readonly Button _new, _duplicate, _delete, _up, _down, _merge, _flatten;
    private readonly Dictionary<Guid, Image> _thumbs = new();
    private bool _updating;
    private bool _renaming;

    public event Action? CloseRequested;

    public LayersPanel(DrawingSurface surface)
    {
        _surface = surface;

        Button Small(string text, string tip, Action click)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 12,
                Padding = new Thickness(4, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }

        _new = Small("+ New", "New empty layer above the selected one (Ctrl+Shift+N)", _surface.AddLayer);
        _duplicate = Small("Duplicate", "Copy of the selected layer (Ctrl+J)", _surface.DuplicateLayer);
        _delete = Small("Delete", "Delete the selected layer", _surface.DeleteLayer);
        _up = Small("▲ Up", "Move the layer up (in front)", () => _surface.MoveLayer(+1));
        _down = Small("▼ Down", "Move the layer down (behind)", () => _surface.MoveLayer(-1));
        _merge = Small("Merge ↓", "Merge this layer into the layer below", _surface.MergeDown);
        _flatten = Small("Flatten image", "Merge all visible layers into one", _surface.FlattenImage);

        var buttons = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = 4,
            RowSpacing = 4
        };
        void Put(Control c, int row, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); buttons.Children.Add(c); }
        Put(_new, 0, 0); Put(_duplicate, 0, 1); Put(_delete, 0, 2);
        Put(_up, 1, 0); Put(_down, 1, 1); Put(_merge, 1, 2);

        _opacity.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty || _updating) return;
            _opacityText.Text = $"Opacity {(int)_opacity.Value}%";
            _surface.SetLayerOpacity(_opacity.Value / 100.0);
        };

        var close = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent };
        ToolTip.SetTip(close, "Hide the Layers panel (F7)");
        close.Click += (_, _) => CloseRequested?.Invoke();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock
        {
            Text = "Layers", FontWeight = FontWeight.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center
        });

        var bottom = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                _opacityText,
                _opacity,
                _flatten,
                new TextBlock
                {
                    Text = "Click = select · double-click = rename · tick = show/hide · right-click = more",
                    FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap
                }
            }
        };

        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(buttons);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = _list, Margin = new Thickness(0, 8, 0, 0) });
        Content = root;

        _surface.LayersChanged += Rebuild;

        // Keep the thumbnail of the layer you draw on up to date
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => UpdateActiveThumb();
        timer.Start();

        Rebuild();
    }

    // Builds the list again (top layer first)
    public void Rebuild()
    {
        if (_renaming) return;
        var image = _surface.Image;
        _list.Children.Clear();
        _thumbs.Clear();
        if (image == null) return;

        for (int i = image.Layers.Count - 1; i >= 0; i--)
            _list.Children.Add(MakeRow(image, i));

        int a = image.ActiveIndex;
        _delete.IsEnabled = image.Layers.Count > 1;
        _up.IsEnabled = a < image.Layers.Count - 1;
        _down.IsEnabled = a > 0;
        _merge.IsEnabled = a > 0;
        _flatten.IsEnabled = image.Layers.Count > 1;

        _updating = true;
        _opacity.Value = Math.Round(image.Active.Opacity * 100);
        _opacityText.Text = $"Opacity {(int)_opacity.Value}%";
        _updating = false;
    }

    private Control MakeRow(LayeredImage image, int index)
    {
        var layer = image.Layers[index];
        bool active = index == image.ActiveIndex;

        var visible = new CheckBox { IsChecked = layer.Visible, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
        ToolTip.SetTip(visible, "Show / hide this layer");
        visible.IsCheckedChanged += (_, _) => _surface.SetLayerVisible(index, visible.IsChecked == true);

        // Thumbnail on a small checkerboard so transparency shows
        var thumb = new Image { Source = MakeThumb(layer.Pixels), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(thumb, BitmapInterpolationMode.None);
        _thumbs[layer.Id] = thumb;
        var thumbBox = new Border
        {
            Width = ThumbSize, Height = ThumbSize,
            BorderBrush = new SolidColorBrush(Color.Parse("#555555")), BorderThickness = new Thickness(1),
            Child = new Grid { Children = { new CheckerCanvas { CellSize = 4 }, thumb } }
        };

        var info = layer.Opacity < 1 ? $"{(int)Math.Round(layer.Opacity * 100)}%" : "";
        if (!layer.Visible) info = info.Length > 0 ? info + " · hidden" : "hidden";

        var name = new TextBlock
        {
            Text = layer.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = active ? FontWeight.Bold : FontWeight.Normal,
            Foreground = layer.Visible ? Brushes.White : Brushes.Gray
        };
        var nameCell = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { name }
        };
        if (info.Length > 0)
            nameCell.Children.Add(new TextBlock { Text = info, FontSize = 11, Foreground = Brushes.Gray });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 6 };
        Grid.SetColumn(thumbBox, 1);
        Grid.SetColumn(nameCell, 2);
        grid.Children.Add(visible);
        grid.Children.Add(thumbBox);
        grid.Children.Add(nameCell);

        var row = new Border
        {
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(3),
            Background = active ? new SolidColorBrush(Color.Parse("#094771")) : Brushes.Transparent,
            BorderBrush = active ? new SolidColorBrush(Color.Parse("#2F8FDF")) : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = grid
        };

        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
                StartRename(index, nameCell, name);
            else
                _surface.SetActiveLayer(index);
        };

        // Right-click menu
        MenuItem Item(string header, Action click, bool enabled = true)
        {
            var m = new MenuItem { Header = header, IsEnabled = enabled };
            m.Click += (_, _) => click();
            return m;
        }
        row.ContextMenu = new ContextMenu
        {
            Items =
            {
                Item("Rename", () => StartRename(index, nameCell, name)),
                Item("New layer", () => { _surface.SetActiveLayer(index); _surface.AddLayer(); }),
                Item("Duplicate", () => { _surface.SetActiveLayer(index); _surface.DuplicateLayer(); }),
                Item("Merge down", () => { _surface.SetActiveLayer(index); _surface.MergeDown(); }, index > 0),
                Item("Delete", () => { _surface.SetActiveLayer(index); _surface.DeleteLayer(); }, image.Layers.Count > 1),
                new Separator(),
                Item("Flatten image", _surface.FlattenImage, image.Layers.Count > 1)
            }
        };
        row.ContextRequested += (_, _) => _surface.SetActiveLayer(index);

        return row;
    }

    // Swap the name for a text box. Enter or clicking away saves, Esc cancels
    private void StartRename(int index, StackPanel cell, TextBlock name)
    {
        var box = new TextBox { Text = name.Text, MinWidth = 60, Padding = new Thickness(4, 2) };
        bool done = false;

        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            _renaming = false;
            if (keep) _surface.RenameLayer(index, box.Text ?? "");
            Rebuild();
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Finish(true);

        _renaming = true;
        cell.Children.Clear();
        cell.Children.Add(box);
        box.Focus();
        box.SelectAll();
    }

    private void UpdateActiveThumb()
    {
        if (!IsVisible || _renaming) return;
        var image = _surface.Image;
        if (image == null) return;
        if (_thumbs.TryGetValue(image.Active.Id, out var thumb))
            thumb.Source = MakeThumb(image.Active.Pixels);
    }

    // Small copy of a layer (nearest neighbour, max 40 px)
    private static WriteableBitmap MakeThumb(PixelDocument doc)
    {
        double scale = Math.Min((double)ThumbSize / doc.Width, (double)ThumbSize / doc.Height);
        int w = Math.Max(1, (int)Math.Round(doc.Width * scale));
        int h = Math.Max(1, (int)Math.Round(doc.Height * scale));

        var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        var row = new byte[w * 4];
        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(doc.Height - 1, (int)(y / scale));
            for (int x = 0; x < w; x++)
            {
                int sx = Math.Min(doc.Width - 1, (int)(x / scale));
                Array.Copy(doc.Pixels, (sy * doc.Width + sx) * 4, row, x * 4, 4);
            }
            Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, w * 4);
        }
        return bmp;
    }
}
