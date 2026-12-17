using Avalonia;
using Avalonia.Headless;
using PaintShifter.Tests;

// Every [AvaloniaFact] test runs inside this app, with real rendering but no window on screen
[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace PaintShifter.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // Settings go to a temporary folder, so the tests never change your own PaintShifter settings
        var settings = Path.Combine(Path.GetTempPath(), "PaintShifter.Tests", "settings");
        Directory.CreateDirectory(settings);
        Environment.SetEnvironmentVariable("PAINTSHIFTER_SETTINGS_DIR", settings);

        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
