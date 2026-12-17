using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PaintShifter.Files;

// Installs a .ttf / .otf font for the current Windows user (no administrator needed)
public static class FontInstaller
{
    public static string Install(string fontFile)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Installing fonts is only supported on Windows.");

        // Per-user font folder: %LocalAppData%\Microsoft\Windows\Fonts
        var fontsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Fonts");
        Directory.CreateDirectory(fontsDir);

        var target = Path.Combine(fontsDir, Path.GetFileName(fontFile));
        File.Copy(fontFile, target, overwrite: true);

        // Register it so Windows and other programs find it
        var kind = Path.GetExtension(fontFile).Equals(".otf", StringComparison.OrdinalIgnoreCase)
            ? "OpenType" : "TrueType";
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts");
        key.SetValue($"{Path.GetFileNameWithoutExtension(fontFile)} ({kind})", target);

        return target;
    }

    // Opens a web page in the default browser
    public static void OpenLink(string url)
    {
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
        catch { /* no browser: ignore */ }
    }
}
