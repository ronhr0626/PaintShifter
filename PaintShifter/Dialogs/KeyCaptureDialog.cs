using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using PaintShifter.Commands;

namespace PaintShifter.Dialogs;

// "Press the new shortcut for …": shows the keys you press, warns if they are taken, then saves
public class KeyCaptureDialog : Window
{
    private readonly CommandRegistry _commands;
    private readonly AppCommand _command;
    private readonly TextBlock _keys = new()
    {
        Text = "Press keys…", FontSize = 22, FontWeight = FontWeight.Bold,
        HorizontalAlignment = HorizontalAlignment.Center, FontFamily = new FontFamily("Consolas, Menlo, monospace")
    };
    private readonly TextBlock _warning = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap, MinHeight = 18 };
    private readonly Button _save, _add;
    private Shortcut? _pressed;

    public KeyCaptureDialog(CommandRegistry commands, AppCommand command)
    {
        _commands = commands;
        _command = command;

        Title = "Change shortcut";
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        Button Make(string text, bool primary = false)
        {
            var b = new Button { Content = text, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (primary) { b.Background = new SolidColorBrush(Color.Parse("#0E639C")); b.Foreground = Brushes.White; }
            b.Focusable = false; // so Enter/Space are read as shortcut keys, not as button clicks
            return b;
        }

        _save = Make("Save", primary: true);
        _add = Make("Add as extra");
        var none = Make("No shortcut");
        var cancel = Make("Cancel");
        _save.IsEnabled = _add.IsEnabled = false;
        ToolTip.SetTip(_save, "Use only this key for the command");
        ToolTip.SetTip(_add, "Keep the old key(s) and add this one too");
        ToolTip.SetTip(none, "Remove all keys from this command");

        _save.Click += (_, _) => Apply(replace: true);
        _add.Click += (_, _) => Apply(replace: false);
        none.Click += (_, _) => { _commands.SetShortcuts(_command.Id, System.Array.Empty<Shortcut>()); Close(true); };
        cancel.Click += (_, _) => Close(false);

        var now = command.Shortcuts.Length > 0 ? command.ShortcutText : "none";

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = $"Press the new shortcut for \"{command.Name}\"", FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = $"Now: {now}", Foreground = Brushes.Gray },
                new Border
                {
                    Background = new SolidColorBrush(Color.Parse("#2A2A2A")),
                    BorderBrush = new SolidColorBrush(Color.Parse("#4FA3E0")), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 16), Child = _keys
                },
                _warning,
                new TextBlock
                {
                    Text = "Hold Ctrl, Shift or Alt and press a key – or just a letter for a tool. Press again to try another.",
                    FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { _save, _add, none, cancel }
                }
            }
        };

        // Tunnel: we get every key before anything else in the window
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (Shortcut.IsModifierKey(e.Key))
        {
            // Show "Ctrl+…" while only Ctrl is held
            var held = new Shortcut(Key.None, e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt)).ToString();
            _keys.Text = held.Replace("None", "…");
            return;
        }

        _pressed = new Shortcut(e.Key, e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt));
        _keys.Text = _pressed.ToString();
        _save.IsEnabled = _add.IsEnabled = true;

        var other = _commands.FindUser(_pressed, _command.Id);
        _warning.Text = other != null
            ? $"{_pressed} is used by \"{other.Name}\". If you save, it moves here and \"{other.Name}\" loses it."
            : _command.Shortcuts.Contains(_pressed) ? "This command already has this key." : "";
    }

    private void Apply(bool replace)
    {
        if (_pressed == null) return;

        // Take the key from the other command first
        var other = _commands.FindUser(_pressed, _command.Id);
        if (other != null) _commands.SetShortcuts(other.Id, other.Shortcuts.Where(s => s != _pressed));

        var keys = replace ? new[] { _pressed } : _command.Shortcuts.Append(_pressed);
        _commands.SetShortcuts(_command.Id, keys);
        Close(true);
    }
}
