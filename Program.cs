using Avalonia;
using System;
using System.IO;

namespace PaintShifter;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // "PaintShifter convert …" or "--help": work in the terminal, no window
        if (Cli.IsCliCommand(args))
            return Cli.Run(args);

        // "PaintShifter picture.psd" (also "Open with" and dropping a file on the .exe): open it in the window
        if (args.Length > 0 && File.Exists(args[0]))
            App.StartupFile = Path.GetFullPath(args[0]);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
