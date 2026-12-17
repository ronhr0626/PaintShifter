using Avalonia.Input;
using PaintShifter.Commands;
using Xunit;

namespace PaintShifter.Tests;

public class ShortcutTests
{
    private static CommandRegistry Registry()
    {
        var r = new CommandRegistry();
        r.Add("Tools", "tool.pencil", "Pencil", () => { }, "", new Shortcut(Key.B));
        r.Add("Tools", "tool.fill", "Fill", () => { }, "", new Shortcut(Key.G));
        r.Add("Edit", "edit.undo", "Undo", () => { }, "", new Shortcut(Key.Z, KeyModifiers.Control));
        return r;
    }

    [Fact]
    public void Shortcut_saves_and_loads_as_text()
    {
        var s = new Shortcut(Key.Z, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal(s, Shortcut.Parse(s.Serialize()));
    }

    [Fact]
    public void Finds_which_command_already_uses_a_shortcut()
    {
        var r = Registry();
        Assert.Equal("tool.fill", r.FindUser(new Shortcut(Key.G))!.Id);
        Assert.Null(r.FindUser(new Shortcut(Key.G), exceptId: "tool.fill"));
        Assert.Null(r.FindUser(new Shortcut(Key.Q)));
    }

    [Fact]
    public void Changed_shortcuts_are_saved_and_reset()
    {
        var r = Registry();
        r.SetShortcuts("tool.pencil", new[] { new Shortcut(Key.P) });
        Assert.True(r.Get("tool.pencil").IsCustom);

        // Only changed ones are saved, and they load into a fresh registry
        var saved = r.CustomShortcuts();
        Assert.Single(saved);
        var fresh = Registry();
        fresh.LoadCustomShortcuts(saved);
        Assert.Equal(new Shortcut(Key.P), fresh.Get("tool.pencil").Shortcuts.Single());

        fresh.ResetAll();
        Assert.False(fresh.Get("tool.pencil").IsCustom);
        Assert.Equal(new Shortcut(Key.B), fresh.Get("tool.pencil").Shortcuts.Single());
    }
}
