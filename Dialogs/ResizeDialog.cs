using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintShifter.Dialogs;

public record ResizeResult(int Width, int Height, bool Smooth);

// Asks for a new image size (pixels or percent, keep proportions, sharp or smooth)
public class ResizeDialog : Window
{
    private readonly int _origW, _origH;
    private readonly NumericUpDown _width, _height, _percent;
    private readonly CheckBox _keep, _smooth;
    private bool _updating;

    public ResizeDialog(int width, int height)
    {
        _origW = width;
        _origH = height;

        Title = "Resize image";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        NumericUpDown Box(double value, double max) => new()
        {
            Minimum = 1, Maximum = (decimal)max, Value = (decimal)value, Increment = 1,
            FormatString = "0", Width = 120
        };

        _percent = Box(100, 10000);
        _width = Box(width, 16384);
        _height = Box(height, 16384);
        _keep = new CheckBox { Content = "Keep proportions", IsChecked = true };
        _smooth = new CheckBox
        {
            Content = "Smooth (photos)",
            IsChecked = false
        };
        ToolTip.SetTip(_smooth, "Off = sharp pixels, best for sprites. On = smooth, best for photos");

        // Keep the three boxes in step with each other
        _percent.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            _updating = true;
            double p = (double)(_percent.Value ?? 100) / 100.0;
            _width.Value = Math.Max(1, (int)Math.Round(_origW * p));
            _height.Value = Math.Max(1, (int)Math.Round(_origH * p));
            _updating = false;
        };
        _width.ValueChanged += (_, _) =>
        {
            if (_updating || _keep.IsChecked != true) return;
            _updating = true;
            double p = (double)(_width.Value ?? 1) / _origW;
            _height.Value = Math.Max(1, (int)Math.Round(_origH * p));
            _percent.Value = (decimal)Math.Round(p * 100);
            _updating = false;
        };
        _height.ValueChanged += (_, _) =>
        {
            if (_updating || _keep.IsChecked != true) return;
            _updating = true;
            double p = (double)(_height.Value ?? 1) / _origH;
            _width.Value = Math.Max(1, (int)Math.Round(_origW * p));
            _percent.Value = (decimal)Math.Round(p * 100);
            _updating = false;
        };

        var ok = new Button
        {
            Content = "Resize", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#0E639C")), Foreground = Brushes.White
        };
        ok.Click += (_, _) => Close(new ResizeResult(
            (int)(_width.Value ?? _origW), (int)(_height.Value ?? _origH), _smooth.IsChecked == true));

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

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"Now: {width} × {height} px", Foreground = Brushes.Gray },
                Row("Percent", _percent),
                Row("Width", _width),
                Row("Height", _height),
                _keep,
                _smooth,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { ok, cancel }
                }
            }
        };
    }
}
