using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;

namespace PaintShifter.Commands;

// One key combination, e.g. Ctrl+Shift+N
public record Shortcut(Key Key, KeyModifiers Modifiers = KeyModifiers.None)
{
    public bool Matches(KeyEventArgs e)
    {
        // Only Ctrl, Shift and Alt count (ignore e.g. the Windows key)
        var mods = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt);
        return e.Key == Key && mods == Modifiers;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    // For the settings file, e.g. "Control, Shift|N"
    public string Serialize() => $"{Modifiers}|{Key}";

    public static Shortcut? Parse(string text)
    {
        var parts = text.Split('|');
        if (parts.Length != 2) return null;
        if (!Enum.TryParse<KeyModifiers>(parts[0], out var mods) || !Enum.TryParse<Key>(parts[1], out var key)) return null;
        return new Shortcut(key, mods);
    }

    // Keys that can't be a shortcut on their own (Ctrl, Shift…)
    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.None;

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + ((int)key - (int)Key.NumPad0),
        Key.Escape => "Esc",
        Key.Delete => "Delete",
        Key.Enter => "Enter",
        _ => key.ToString()
    };
}

// Something the user can do: from a button, a menu or the keyboard - always the same code
public class AppCommand
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public Shortcut[] DefaultShortcuts { get; init; } = Array.Empty<Shortcut>();
    public Shortcut[] Shortcuts { get; set; } = Array.Empty<Shortcut>();
    public required Func<Task> Run { get; init; }

    public string ShortcutText => string.Join(" / ", Shortcuts.Select(s => s.ToString()));
    public bool IsCustom => !Shortcuts.SequenceEqual(DefaultShortcuts);
}

// All commands in one place. The window, the F1 list and (later) the command line use it
public class CommandRegistry
{
    private readonly List<AppCommand> _commands = new();

    public IReadOnlyList<AppCommand> All => _commands;

    public void Add(string group, string id, string name, Func<Task> run, string description = "", params Shortcut[] shortcuts)
    {
        _commands.Add(new AppCommand
        {
            Id = id, Group = group, Name = name, Description = description,
            DefaultShortcuts = shortcuts, Shortcuts = shortcuts, Run = run
        });
    }

    // Raised when a shortcut was changed (save settings, update tooltips)
    public event Action? ShortcutsChanged;

    // The command that already uses this key (other than 'exceptId'), or null
    public AppCommand? FindUser(Shortcut shortcut, string? exceptId = null) =>
        _commands.FirstOrDefault(c => c.Id != exceptId && c.Shortcuts.Contains(shortcut));

    public void SetShortcuts(string id, IEnumerable<Shortcut> shortcuts)
    {
        Get(id).Shortcuts = shortcuts.Distinct().ToArray();
        ShortcutsChanged?.Invoke();
    }

    public void ResetToDefault(string id) => SetShortcuts(id, Get(id).DefaultShortcuts);

    public void ResetAll()
    {
        foreach (var c in _commands) c.Shortcuts = c.DefaultShortcuts;
        ShortcutsChanged?.Invoke();
    }

    // Only the changed commands, for the settings file
    public Dictionary<string, string[]> CustomShortcuts() =>
        _commands.Where(c => c.IsCustom).ToDictionary(c => c.Id, c => c.Shortcuts.Select(s => s.Serialize()).ToArray());

    public void LoadCustomShortcuts(Dictionary<string, string[]>? saved)
    {
        if (saved == null) return;
        foreach (var (id, keys) in saved)
        {
            var command = _commands.FirstOrDefault(c => c.Id == id);
            if (command == null) continue; // a command that no longer exists
            command.Shortcuts = keys.Select(Shortcut.Parse).Where(s => s != null).Select(s => s!).ToArray();
        }
    }

    // Same, for commands that finish at once
    public void Add(string group, string id, string name, Action run, string description = "", params Shortcut[] shortcuts) =>
        Add(group, id, name, () => { run(); return Task.CompletedTask; }, description, shortcuts);

    public AppCommand Get(string id) =>
        _commands.FirstOrDefault(c => c.Id == id) ?? throw new KeyNotFoundException($"No command '{id}'");

    // Runs the command that has this key, if any. Returns true if one was found
    public async Task<bool> TryHandleAsync(KeyEventArgs e)
    {
        var command = _commands.FirstOrDefault(c => c.Shortcuts.Any(s => s.Matches(e)));
        if (command == null) return false;
        e.Handled = true;
        await command.Run();
        return true;
    }
}
