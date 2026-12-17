using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PaintShifter.Files;

namespace PaintShifter.Dialogs;

public enum SizeAction
{
    Apply,  // change the image on screen
    Export  // save the result as a new file, the image on screen stays as it is
}

public record SizeResult(int Width, int Height, FitMode Mode, bool Smooth, bool WholeSteps, SizeAction Action);

// Change size / convert to a screen size, icon size or pixel scale.
// Works on the whole image, or on the selection if something is selected.
public class SizeDialog : Window
{
    private readonly int _srcW, _srcH;
    private readonly ComboBox _preset = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 420 };
    private readonly NumericUpDown _width, _height, _percent;
    private readonly CheckBox _keep = new() { Content = "Keep proportions", IsChecked = true };
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _smooth = new() { Content = "Smooth (photos)", IsChecked = false };
    private readonly CheckBox _wholeSteps = new() { Content = "Whole steps only (crisp sprites)", IsChecked = true };
    private readonly TextBlock _resultText = new() { Foreground = Brushes.LightGray };
    private readonly StackPanel _modePanel;
    private bool _updating;

    public SizeDialog(int width, int height, string sourceText, bool isSelection)
    {
        _srcW = width;
        _srcH = height;

        Title = "Size / Export";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        NumericUpDown Box(double value, double max) => new()
        {
            Minimum = 1, Maximum = (decimal)max, Value = (decimal)value, Increment = 1,
            FormatString = "0", Width = 130
        };
        _percent = Box(100, 10000);
        _width = Box(width, 16384);
        _height = Box(height, 16384);

        // Presets
        _preset.Items.Add("Custom size");
        foreach (var p in SizeConvert.Presets) _preset.Items.Add(p.ToString());
        _preset.SelectedIndex = 0;
        _preset.SelectionChanged += (_, _) =>
        {
            if (_updating || _preset.SelectedIndex <= 0) return;
            var p = SizeConvert.Presets[_preset.SelectedIndex - 1];
            _updating = true;
            _keep.IsChecked = false; // a preset has its own shape
            _width.Value = p.Width;
            _height.Value = p.Height;
            _percent.Value = (decimal)Math.Round(100.0 * p.Width / _srcW);
            _updating = false;
            UpdateState();
        };

        // Fit mode, only matters when the new shape differs from the old one
        _mode.Items.Add("Fit – whole image, transparent edges");
        _mode.Items.Add("Fill – fill everything, cut the edges");
        _mode.Items.Add("Stretch – exact size, may look squeezed");
        _mode.SelectedIndex = 0;
        _modePanel = new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = "The shape is different – how should it fit?" }, _mode, _wholeSteps }
        };
        ToolTip.SetTip(_wholeSteps, "Scales by ×2, ×3… or ½, ⅓… so every pixel stays the same size. Turn off to fill as much as possible.");
        ToolTip.SetTip(_smooth, "Off = sharp pixels, best for sprites. On = soft, best for photos");

        // Keep the boxes in step with each other
        _percent.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            double p = (double)(_percent.Value ?? 100) / 100.0;
            SetSize((int)Math.Round(_srcW * p), (int)Math.Round(_srcH * p));
        };
        _width.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            Custom();
            if (_keep.IsChecked == true)
                SetSize((int)(_width.Value ?? 1), (int)Math.Round(_srcH * (double)(_width.Value ?? 1) / _srcW));
            UpdateState();
        };
        _height.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            Custom();
            if (_keep.IsChecked == true)
                SetSize((int)Math.Round(_srcW * (double)(_height.Value ?? 1) / _srcH), (int)(_height.Value ?? 1));
            UpdateState();
        };
        _keep.IsCheckedChanged += (_, _) =>
        {
            if (_keep.IsChecked == true && !_updating)
                SetSize((int)(_width.Value ?? 1), (int)Math.Round(_srcH * (double)(_width.Value ?? 1) / _srcW));
            UpdateState();
        };
        _mode.SelectionChanged += (_, _) => UpdateState();
        _smooth.IsCheckedChanged += (_, _) => UpdateState();
        _wholeSteps.IsCheckedChanged += (_, _) => UpdateState();

        // Quick scale buttons: pixel-perfect for sprites
        var scaleRow = new WrapPanel();
        foreach (var (label, factor) in new[] { ("½", 0.5), ("×2", 2.0), ("×3", 3.0), ("×4", 4.0), ("×8", 8.0) })
        {
            var b = new Button { Content = label, MinWidth = 44, Margin = new Thickness(0, 0, 6, 0),
                                 HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(b, $"Scale {label} with sharp pixels");
            b.Click += (_, _) =>
            {
                _smooth.IsChecked = false;
                _keep.IsChecked = true;
                Custom();
                SetSize((int)Math.Round(_srcW * factor), (int)Math.Round(_srcH * factor));
            };
            scaleRow.Children.Add(b);
        }

        // Buttons
        var apply = new Button
        {
            Content = isSelection ? "Apply (crop to area)" : "Apply",
            MinWidth = 90,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#0E639C")), Foreground = Brushes.White
        };
        ToolTip.SetTip(apply, "Change the image on the screen (Ctrl+Z undoes it)");
        apply.Click += (_, _) => Close(Result(SizeAction.Apply));

        var export = new Button { Content = "Export…", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(export, "Save the result as a new file. The image on the screen is not changed");
        export.Click += (_, _) => Close(Result(SizeAction.Export));

        var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close(null);

        Grid Row(string label, Control control)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("80,*") };
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        TextBlock Heading(string t) => new() { Text = t, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 6, 0, 0) };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = sourceText, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap },

                Heading("Convert to"),
                _preset,
                scaleRow,

                Heading("Size"),
                Row("Percent", _percent),
                Row("Width", _width),
                Row("Height", _height),
                _keep,
                _modePanel,
                _smooth,

                _resultText,

                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { apply, export, cancel }
                }
            }
        };

        UpdateState();
    }

    private void Custom()
    {
        if (_updating) return;
        _updating = true;
        _preset.SelectedIndex = 0;
        _updating = false;
    }

    private void SetSize(int w, int h)
    {
        _updating = true;
        _width.Value = Math.Clamp(w, 1, 16384);
        _height.Value = Math.Clamp(h, 1, 16384);
        _percent.Value = (decimal)Math.Max(1, Math.Round(100.0 * (double)_width.Value / _srcW));
        _updating = false;
        UpdateState();
    }

    // Shape differs from the original -> show the fit options
    private bool ShapeDiffers()
    {
        int w = (int)(_width.Value ?? 1), h = (int)(_height.Value ?? 1);
        return Math.Abs((double)w / h - (double)_srcW / _srcH) > 0.01;
    }

    private FitMode Mode => ShapeDiffers() ? (FitMode)_mode.SelectedIndex : FitMode.Stretch;

    private void UpdateState()
    {
        if (_resultText == null || _modePanel == null) return;

        bool differs = ShapeDiffers();
        _modePanel.IsVisible = differs;
        _wholeSteps.IsVisible = differs && _mode.SelectedIndex != 2 && _smooth.IsChecked != true;

        int w = (int)(_width.Value ?? 1), h = (int)(_height.Value ?? 1);
        string how = !differs ? "" : _mode.SelectedIndex switch
        {
            0 => ", image fitted inside",
            1 => ", edges cut off",
            _ => ", stretched"
        };
        _resultText.Text = $"Result: {w} × {h} px{how}";
    }

    private SizeResult Result(SizeAction action) => new(
        (int)(_width.Value ?? _srcW), (int)(_height.Value ?? _srcH),
        Mode, _smooth.IsChecked == true, _wholeSteps.IsChecked == true, action);
}
