using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using PaintShifter.Drawing;

namespace PaintShifter.Controls;

// The History panel: every undo step by name. Click a step to jump there
public class HistoryPanel : UserControl
{
    // Position = how many undo steps are kept when you jump to this row (0 = start)
    private record Row(int Position, string Text, bool IsFuture, bool IsStart);

    private readonly DrawingSurface _surface;
    private readonly ListBox _list = new();
    private readonly TextBlock _count = new() { Foreground = Brushes.Gray, FontSize = 11 };
    private bool _updating;
    private bool _rebuildQueued;

    public event Action? CloseRequested;

    public HistoryPanel(DrawingSurface surface)
    {
        _surface = surface;

        // Compact rows so many steps fit
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(8, 3)),
                new Setter(ListBoxItem.MinHeightProperty, 0.0)
            }
        });

        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) =>
        {
            if (row == null) return new TextBlock();
            return new TextBlock
            {
                Text = row.Text,
                FontSize = 12,
                Foreground = row.IsFuture ? Brushes.Gray : Brushes.White,
                FontStyle = row.IsFuture || row.IsStart ? FontStyle.Italic : FontStyle.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (_updating || _list.SelectedItem is not Row row) return;
            _surface.GoToHistory(row.Position);
        };

        var close = new Button { Content = "✕", Padding = new Thickness(6, 0), Background = Brushes.Transparent };
        ToolTip.SetTip(close, "Hide the History panel (F8)");
        close.Click += (_, _) => CloseRequested?.Invoke();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "History", FontWeight = FontWeight.Bold, FontSize = 14 },
                _count
            }
        });

        var hint = new TextBlock
        {
            Text = "Click a step to go back to it. Grey steps can be redone.",
            FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        };

        var root = new DockPanel { Margin = new Thickness(10, 6, 10, 10) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(hint);
        root.Children.Add(_list);
        Content = root;

        _surface.HistoryChanged += QueueRebuild;
        Rebuild();
    }

    // Many steps can change at once (jumping), so rebuild only once afterwards
    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        Dispatcher.UIThread.Post(Rebuild, DispatcherPriority.Background);
    }

    public void Rebuild()
    {
        _rebuildQueued = false;
        var history = _surface.History;

        var rows = new List<Row>
        {
            new(0, history.LostOldSteps ? "Start (older steps removed)" : "Start", false, true)
        };
        int position = 0;
        foreach (var name in history.UndoNames)
            rows.Add(new Row(++position, name, false, false));
        foreach (var name in history.RedoNames)
            rows.Add(new Row(++position, name, true, false));

        int current = history.UndoCount; // row index of where we are now
        _count.Text = $"{history.UndoCount} {(history.UndoCount == 1 ? "step" : "steps")}" +
                      (history.RedoCount > 0 ? $" · {history.RedoCount} to redo" : "");

        _updating = true;
        _list.ItemsSource = rows;
        _list.SelectedIndex = current;
        _updating = false;

        if (current >= 0 && current < rows.Count)
            Dispatcher.UIThread.Post(() => _list.ScrollIntoView(current), DispatcherPriority.Background);
    }
}
