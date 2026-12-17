using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PaintShifter.Commands;

namespace PaintShifter.Dialogs;

// Every command with its keyboard shortcut. Search, run (double-click) and change keys (Change… on each line)
public class ShortcutsWindow : Window
{
    private static readonly IBrush KeyBackground = new SolidColorBrush(Color.Parse("#3A3A3A"));
    private static readonly IBrush KeyBorder = new SolidColorBrush(Color.Parse("#5A5A5A"));
    private static readonly IBrush Blue = new SolidColorBrush(Color.Parse("#4FA3E0"));

    private readonly CommandRegistry _commands;
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly TextBox _search = new() { PlaceholderText = "Search, e.g. layer, zoom, save…" };

    public ShortcutsWindow(CommandRegistry commands)
    {
        _commands = commands;

        Title = "Keyboard shortcuts – PaintShifter";
        Width = 640;
        Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        _search.TextChanged += (_, _) => Fill();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var resetAll = new Button { Content = "↺ Reset all" };
        ToolTip.SetTip(resetAll, "Put every shortcut back to how it was from the start");
        resetAll.Click += async (_, _) =>
        {
            var yes = await new QuestionDialog("Reset all shortcuts?",
                "Every command gets its original keyboard shortcut back. Your own changes are removed.",
                "Reset all", "Cancel").ShowDialog<bool>(this);
            if (!yes) return;
            _commands.ResetAll();
            Fill();
        };

        var topRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(resetAll, 1);
        topRow.Children.Add(_search);
        topRow.Children.Add(resetAll);

        var top = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                new TextBlock { Text = "Keyboard shortcuts", FontSize = 18, FontWeight = FontWeight.Bold },
                topRow,
                new TextBlock
                {
                    Text = "Change… = give a command a new key. ↺ = back to the original. Blue = changed by you. " +
                           "Double-click a line to do it now. On many laptops F-keys need Fn (or Fn Lock: Fn+Esc).",
                    FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap
                }
            }
        };

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(new ScrollViewer { Content = _list });
        Content = root;

        Fill();
        Opened += (_, _) => _search.Focus();
    }

    private void Fill()
    {
        _list.Children.Clear();
        var term = (_search.Text ?? "").Trim();

        var matches = _commands.All.Where(c => term.Length == 0
            || c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.Group.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
            || c.ShortcutText.Contains(term, StringComparison.OrdinalIgnoreCase));

        foreach (var group in matches.GroupBy(c => c.Group))
        {
            _list.Children.Add(new TextBlock
            {
                Text = group.Key, FontWeight = FontWeight.Bold, Foreground = Blue, Margin = new Thickness(0, 10, 0, 2)
            });
            foreach (var command in group) _list.Children.Add(MakeRow(command));
        }

        if (_list.Children.Count == 0)
            _list.Children.Add(new TextBlock { Text = "Nothing found.", Foreground = Brushes.Gray });
    }

    private Control MakeRow(AppCommand command)
    {
        // The keys
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var s in command.Shortcuts)
        {
            keys.Children.Add(new Border
            {
                Background = KeyBackground, BorderBrush = command.IsCustom ? Blue : KeyBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1),
                Child = new TextBlock
                {
                    Text = s.ToString(), FontSize = 12, FontFamily = new FontFamily("Consolas, Menlo, monospace"),
                    Foreground = command.IsCustom ? Blue : Brushes.White
                }
            });
        }
        if (command.Shortcuts.Length == 0)
            keys.Children.Add(new TextBlock { Text = "–", Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });

        // Buttons: Change… and (if changed) ↺
        var change = new Button { Content = "Change…", Padding = new Thickness(8, 1), FontSize = 12 };
        ToolTip.SetTip(change, $"Give \"{command.Name}\" a new keyboard shortcut");
        change.Click += async (_, _) => await ChangeAsync(command);

        var reset = new Button { Content = "↺", Padding = new Thickness(6, 1), FontSize = 12, IsVisible = command.IsCustom };
        ToolTip.SetTip(reset, "Back to the original shortcut" +
            (command.DefaultShortcuts.Length > 0 ? $" ({string.Join(" / ", command.DefaultShortcuts.Select(d => d.ToString()))})" : " (none)"));
        reset.Click += (_, _) => { _commands.ResetToDefault(command.Id); Fill(); };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                                       Children = { change, reset } };

        // Name + description
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = command.Name } } };
        if (command.Description.Length > 0)
            name.Children.Add(new TextBlock { Text = command.Description, FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(keys, 1);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(name);
        grid.Children.Add(keys);
        grid.Children.Add(buttons);

        var row = new Border { Padding = new Thickness(6, 4), CornerRadius = new CornerRadius(3), Child = grid, Background = Brushes.Transparent };
        row.PointerEntered += (_, _) => row.Background = new SolidColorBrush(Color.Parse("#2A2D2E"));
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.DoubleTapped += async (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>() != null) return; // not when double-clicking a button
            Close();
            await command.Run();
        };

        // Right-click menu
        var changeItem = new MenuItem { Header = "Change shortcut…" };
        changeItem.Click += async (_, _) => await ChangeAsync(command);
        var resetItem = new MenuItem { Header = "Reset to default", IsEnabled = command.IsCustom };
        resetItem.Click += (_, _) => { _commands.ResetToDefault(command.Id); Fill(); };
        var runItem = new MenuItem { Header = $"Do it now: {command.Name}" };
        runItem.Click += async (_, _) => { Close(); await command.Run(); };
        row.ContextMenu = new ContextMenu { Items = { changeItem, resetItem, new Separator(), runItem } };

        return row;
    }

    private async System.Threading.Tasks.Task ChangeAsync(AppCommand command)
    {
        await new KeyCaptureDialog(_commands, command).ShowDialog<bool?>(this);
        Fill();
    }
}
