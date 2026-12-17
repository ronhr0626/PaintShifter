using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaintShifter.Files;

// User settings that are remembered between runs.
// Stored as JSON in %AppData%\PaintShifter\settings.json
public class AppSettings
{
    // Default folder for Save / Open dialogs
    public string SaveFolder { get; set; } = DefaultSaveFolder;

    // Last folder the user actually saved to or opened from (null = use SaveFolder)
    public string? LastFolder { get; set; }

    // The user's own saved colours ("My colors"), as #AARRGGBB. Empty string = empty box
    public List<string> CustomColors { get; set; } = new();

    // The user's edits to the 27 palette colours, as #AARRGGBB. Empty string = default colour
    public List<string> PaletteOverrides { get; set; } = new();

    // Whether the "More colors" spectrum was open last time
    public bool MoreColorsOpen { get; set; }

    // Whether the Layers panel on the right is shown
    public bool LayersPanelOpen { get; set; } = true;

    // Keyboard shortcuts the user changed: command id -> keys ("Control, Shift|N")
    public Dictionary<string, string[]> CustomShortcuts { get; set; } = new();

    // Screen layout: 0 = Auto (by window size), 1 = Compact, 2 = Full
    public int LayoutMode { get; set; }

    // Whether the History panel (below Layers) is shown
    public bool HistoryPanelOpen { get; set; } = true;

    // Pen: pressing harder makes the brush bigger (up to Brush size)
    public bool PenPressure { get; set; } = true;

    // Touch screen: true = a finger draws, false = fingers move and pinch-zoom the view
    public bool FingerDraws { get; set; }

    // Selected undo memory preset (-1 = pick automatically from RAM)
    public int UndoPresetIndex { get; set; } = -1;

    // ---------- Paths ----------

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "PaintShifter");

    // PAINTSHIFTER_SETTINGS_DIR lets the tests use their own folder, so they never touch your real settings
    private static string SettingsFolder =>
        Environment.GetEnvironmentVariable("PAINTSHIFTER_SETTINGS_DIR") is { Length: > 0 } testFolder
            ? testFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PaintShifter");

    private static string SettingsFile => Path.Combine(SettingsFolder, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // Folder the next Save/Open dialog should start in (worked out, not saved in the file)
    [JsonIgnore]
    public string StartFolder
    {
        get
        {
            if (!string.IsNullOrEmpty(LastFolder) && Directory.Exists(LastFolder)) return LastFolder;

            Directory.CreateDirectory(SaveFolder); // creates Pictures\PaintShifter the first time
            return SaveFolder;
        }
    }

    // ---------- Load / save ----------

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                var json = File.ReadAllText(SettingsFile);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Broken or unreadable file -> fall back to defaults
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Settings are nice-to-have; never crash the app because of them
        }
    }
}
