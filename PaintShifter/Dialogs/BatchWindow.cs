using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PaintShifter.Files;

namespace PaintShifter.Dialogs;

// Batch convert: many images to another format in one go, with optional resizing
public class BatchWindow : Window
{
    private readonly TextBlock _sourceText = new() { Text = "No folder or files chosen", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _subfolders = new() { Content = "Include sub-folders", IsChecked = true };
    private readonly ComboBox _format = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _outputText = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _resize = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _percent = new() { Minimum = 1, Maximum = 1000, Value = 50, FormatString = "0", Width = 140 };
    private readonly NumericUpDown _maxW = new() { Minimum = 1, Maximum = 16384, Value = 256, FormatString = "0", Width = 140 };
    private readonly NumericUpDown _maxH = new() { Minimum = 1, Maximum = 16384, Value = 256, FormatString = "0", Width = 140 };
    private readonly CheckBox _smooth = new() { Content = "Smooth resize (photos)", IsChecked = false };
    private readonly CheckBox _overwrite = new() { Content = "Overwrite existing files", IsChecked = false };
    private readonly CheckBox _combinePdf = new() { Content = "Combine everything into one PDF (one page per picture)", IsVisible = false };
    private readonly Button _convert = new() { Content = "Convert", MinWidth = 110, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _stop = new() { Content = "Stop", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = false };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, Height = 8 };
    private readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, Height = 160, FontSize = 12, TextWrapping = TextWrapping.NoWrap };
    private readonly ComboBox _preset = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 400 };
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _wholeSteps = new() { Content = "Whole steps only (crisp sprites)", IsChecked = true };
    private readonly NumericUpDown _factor = new() { Minimum = 2, Maximum = 16, Value = 2, FormatString = "0", Width = 140 };
    private readonly StackPanel _percentRow, _fitRow, _exactPanel, _factorRow;

    private List<string> _files = new();
    private string _sourceRoot = "";
    private string _outputFolder = "";
    private CancellationTokenSource? _cancel;

    public BatchWindow(string startFolder)
    {
        Title = "Batch convert – PaintShifter";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        foreach (var f in ImageFiles.SaveFormats) _format.Items.Add($"{f.Name} (.{f.Extensions[0]})");
        _format.SelectedIndex = 0;
        _format.SelectionChanged += (_, _) =>
            _combinePdf.IsVisible = ImageFiles.SaveFormats[Math.Max(0, _format.SelectedIndex)].Format == ImageMagick.MagickFormat.Pdf;

        _resize.Items.Add("Keep size");
        _resize.Items.Add("Scale by percent");
        _resize.Items.Add("Max size (only makes big images smaller)");
        _resize.Items.Add("Exact size (screen, phone, icon…)");
        _resize.Items.Add("Pixel scale ×2, ×3… (sprites)");
        _resize.SelectedIndex = 0;

        // Exact size: preset or own width × height, and how to fit a different shape
        _preset.Items.Add("Own size (width × height below)");
        foreach (var p in SizeConvert.Presets) _preset.Items.Add(p.ToString());
        _preset.SelectedIndex = 0;
        _preset.SelectionChanged += (_, _) =>
        {
            if (_preset.SelectedIndex <= 0) return;
            var p = SizeConvert.Presets[_preset.SelectedIndex - 1];
            _maxW.Value = p.Width;
            _maxH.Value = p.Height;
        };
        _mode.Items.Add("Fit – whole image, transparent edges");
        _mode.Items.Add("Fill – fill everything, cut the edges");
        _mode.Items.Add("Stretch – exact size, may look squeezed");
        _mode.SelectedIndex = 0;
        _mode.SelectionChanged += (_, _) => _wholeSteps.IsVisible = _mode.SelectedIndex != 2 && _smooth.IsChecked != true;
        _smooth.IsCheckedChanged += (_, _) => _wholeSteps.IsVisible = _mode.SelectedIndex != 2 && _smooth.IsChecked != true;

        _percentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false,
            Children = { _percent, new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center } } };
        _fitRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false,
            Children = { _maxW, new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center }, _maxH,
                         new TextBlock { Text = "px", VerticalAlignment = VerticalAlignment.Center } } };
        _exactPanel = new StackPanel { Spacing = 6, IsVisible = false, Children = { _preset, _mode, _wholeSteps } };
        _factorRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = false,
            Children = { new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center }, _factor } };

        _resize.SelectionChanged += (_, _) =>
        {
            int i = _resize.SelectedIndex;
            _percentRow.IsVisible = i == 1;
            _fitRow.IsVisible = i == 2 || i == 3;
            _exactPanel.IsVisible = i == 3;
            _factorRow.IsVisible = i == 4;
            _smooth.IsVisible = i is 1 or 2 or 3; // pixel scale is always sharp
        };
        _smooth.IsVisible = false;

        var chooseFolder = new Button { Content = "Choose folder…" };
        var chooseFiles = new Button { Content = "Choose files…" };
        var chooseOutput = new Button { Content = "Change…" };
        chooseFolder.Click += async (_, _) => await ChooseFolderAsync(startFolder);
        chooseFiles.Click += async (_, _) => await ChooseFilesAsync(startFolder);
        chooseOutput.Click += async (_, _) => await ChooseOutputAsync();
        _subfolders.IsCheckedChanged += (_, _) => { if (Directory.Exists(_sourceRoot) && _files.Count > 0) LoadFolder(_sourceRoot); };

        _convert.Background = new SolidColorBrush(Color.Parse("#0E639C"));
        _convert.Foreground = Brushes.White;
        _convert.IsEnabled = false;
        _convert.Click += async (_, _) => await ConvertAsync();
        _stop.Click += (_, _) => _cancel?.Cancel();

        TextBlock Heading(string t) => new() { Text = t, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 6, 0, 0) };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 8,
            Children =
            {
                Heading("1. Images to convert"),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { chooseFolder, chooseFiles } },
                _subfolders,
                _sourceText,

                Heading("2. Convert to"),
                _format,
                _combinePdf,

                Heading("3. Size"),
                _resize, _exactPanel, _percentRow, _fitRow, _factorRow, _smooth,

                Heading("4. Save in"),
                new DockPanel { Children = { chooseOutput, _outputText } },
                _overwrite,

                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0),
                                 HorizontalAlignment = HorizontalAlignment.Right, Children = { _convert, _stop } },
                _progress,
                _log
            }
        };
        DockPanel.SetDock(chooseOutput, Dock.Right);
    }

    private async Task<IStorageFolder?> Folder(string path) =>
        Directory.Exists(path) ? await StorageProvider.TryGetFolderFromPathAsync(path) : null;

    private async Task ChooseFolderAsync(string startFolder)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder with images", AllowMultiple = false, SuggestedStartLocation = await Folder(startFolder)
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) LoadFolder(path);
    }

    private void LoadFolder(string path)
    {
        _sourceRoot = path;
        _files = BatchConverter.FindImages(path, _subfolders.IsChecked == true);
        _sourceText.Text = $"{_files.Count} images in {path}";
        SetOutput(Path.Combine(path, BatchConverter.OutputFolderName));
    }

    private async Task ChooseFilesAsync(string startFolder)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Images to convert",
            AllowMultiple = true,
            SuggestedStartLocation = await Folder(startFolder),
            FileTypeFilter = new List<FilePickerFileType>
            {
                new("All images") { Patterns = ImageFiles.OpenExtensions.Select(e => "*." + e).ToList() }
            }
        });

        _files = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Select(p => p!).ToList();
        if (_files.Count == 0) return;

        _sourceRoot = Path.GetDirectoryName(_files[0])!;
        _sourceText.Text = $"{_files.Count} files chosen";
        SetOutput(Path.Combine(_sourceRoot, BatchConverter.OutputFolderName));
    }

    private async Task ChooseOutputAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Save converted images in", AllowMultiple = false, SuggestedStartLocation = await Folder(_sourceRoot)
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) SetOutput(path);
    }

    private void SetOutput(string path)
    {
        _outputFolder = path;
        _outputText.Text = path;
        _convert.IsEnabled = _files.Count > 0;
    }

    private async Task ConvertAsync()
    {
        if (_files.Count == 0) return;

        var options = new BatchOptions(
            _files, _sourceRoot, _outputFolder,
            ImageFiles.SaveFormats[_format.SelectedIndex],
            (BatchResize)_resize.SelectedIndex,
            (int)(_percent.Value ?? 100), (int)(_maxW.Value ?? 256), (int)(_maxH.Value ?? 256),
            _smooth.IsChecked == true, _overwrite.IsChecked == true,
            (FitMode)_mode.SelectedIndex, _wholeSteps.IsChecked == true, (int)(_factor.Value ?? 2),
            _combinePdf.IsVisible && _combinePdf.IsChecked == true);

        _log.Text = "";
        _progress.Value = 0;
        _convert.IsEnabled = false;
        _stop.IsEnabled = true;
        _cancel = new CancellationTokenSource();

        var log = new Progress<string>(line => { _log.Text += line + Environment.NewLine; _log.CaretIndex = _log.Text.Length; });
        var progress = new Progress<double>(p => _progress.Value = p);

        try
        {
            // Run on a background thread so the window stays responsive
            var (ok, skipped, failed) = await Task.Run(() => BatchConverter.RunAsync(options, log, progress, _cancel.Token));
            _log.Text += $"{Environment.NewLine}Done: {ok} converted, {skipped} skipped, {failed} failed.{Environment.NewLine}";
        }
        catch (OperationCanceledException)
        {
            _log.Text += $"{Environment.NewLine}Stopped.{Environment.NewLine}";
        }
        finally
        {
            _convert.IsEnabled = true;
            _stop.IsEnabled = false;
        }
    }
}
