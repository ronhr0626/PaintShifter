using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using PaintShifter.Files;

namespace PaintShifter;

// PaintShifter from the terminal:  PaintShifter convert <files or folders> --to png [options]
// Uses the same BatchConverter as the Batch window, so the results are the same.
public static class Cli
{
    public static bool IsCliCommand(string[] args) =>
        args.Length > 0 && (args[0].Equals("convert", StringComparison.OrdinalIgnoreCase) || IsHelp(args[0]));

    private static bool IsHelp(string a) => a is "--help" or "-h" or "/?" or "help" or "-?";

    public static int Run(string[] args)
    {
        AttachToTerminal();
        try
        {
            if (IsHelp(args[0]) || args.Length == 1)
            {
                PrintHelp();
                return 0;
            }
            return Convert(args.Skip(1).ToArray());
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.Out.Flush();
        }
    }

    private static int Convert(string[] args)
    {
        // ---------- Read the options ----------
        var inputs = new List<string>();
        string? to = null, outFolder = null, fit = "fit";
        int? width = null, height = null, maxW = null, maxH = null, percent = null, scale = null;
        int dpi = 150;
        bool smooth = false, overwrite = false, recursive = false, combine = false, crispFree = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} needs a value");

            switch (a.ToLowerInvariant())
            {
                case "--to": case "-t": to = Next().TrimStart('.').ToLowerInvariant(); break;
                case "--out": case "-o": outFolder = Next(); break;
                case "--size": (width, height) = ParseSize(Next()); break;
                case "--max": (maxW, maxH) = ParseSize(Next()); break;
                case "--percent": percent = ParseInt(Next(), 1, 10000); break;
                case "--scale": scale = ParseInt(Next().TrimStart('x', 'X'), 2, 16); break;
                case "--fit": fit = Next().ToLowerInvariant(); break;
                case "--dpi": dpi = ParseInt(Next(), 36, 1200); break;
                case "--smooth": smooth = true; break;
                case "--any-step": crispFree = true; break;
                case "--overwrite": overwrite = true; break;
                case "--recursive": case "-r": recursive = true; break;
                case "--combine": combine = true; break;
                default:
                    if (a.StartsWith('-')) throw new ArgumentException($"Unknown option {a}. Try: PaintShifterCli --help");
                    inputs.Add(a);
                    break;
            }
        }

        if (to == null) throw new ArgumentException("Say which format to make, e.g. --to png");
        if (inputs.Count == 0) throw new ArgumentException("Say which files or folders to convert");

        var format = ImageFiles.SaveFormats.FirstOrDefault(f => f.Extensions.Contains(to))
            ?? throw new ArgumentException($"Unknown format '{to}'. Use one of: " +
                string.Join(", ", ImageFiles.SaveFormats.Select(f => f.Extensions[0])));

        var fitMode = fit switch
        {
            "fit" => FitMode.Fit,
            "fill" => FitMode.Fill,
            "stretch" => FitMode.Stretch,
            _ => throw new ArgumentException("--fit must be fit, fill or stretch")
        };

        // Only one kind of resize at a time
        var resize = BatchResize.None;
        if (width != null) resize = BatchResize.ExactSize;
        else if (maxW != null) resize = BatchResize.FitInside;
        else if (percent != null) resize = BatchResize.Percent;
        else if (scale != null) resize = BatchResize.PixelScale;
        int chosen = new[] { width != null, maxW != null, percent != null, scale != null }.Count(x => x);
        if (chosen > 1) throw new ArgumentException("Use only one of --size, --max, --percent or --scale");
        if (combine && format.Format != ImageMagick.MagickFormat.Pdf)
            throw new ArgumentException("--combine only works with --to pdf");

        // ---------- Find the files (folders, single files and patterns like *.psd) ----------
        var groups = new List<(string Root, List<string> Files)>();
        foreach (var input in inputs)
        {
            var full = Path.GetFullPath(input);
            if (Directory.Exists(full))
            {
                groups.Add((full, BatchConverter.FindImages(full, recursive)));
            }
            else if (File.Exists(full))
            {
                groups.Add((Path.GetDirectoryName(full)!, new List<string> { full }));
            }
            else if (input.Contains('*') || input.Contains('?'))
            {
                var dir = Path.GetDirectoryName(full)!;
                var pattern = Path.GetFileName(full);
                var found = Directory.Exists(dir)
                    ? Directory.GetFiles(dir, pattern, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).OrderBy(f => f).ToList()
                    : new List<string>();
                groups.Add((dir, found));
            }
            else
            {
                Console.Error.WriteLine($"Not found: {input}");
            }
        }

        int total = groups.Sum(g => g.Files.Count);
        if (total == 0)
        {
            Console.Error.WriteLine("No images found.");
            return 1;
        }

        Console.WriteLine($"PaintShifter: {total} {(total == 1 ? "file" : "files")} → {format.Name}");

        // ---------- Convert, one group (folder) at a time ----------
        int ok = 0, skipped = 0, failed = 0;
        var log = new ConsoleLog();
        foreach (var (root, files) in groups.Where(g => g.Files.Count > 0))
        {
            var output = outFolder != null ? Path.GetFullPath(outFolder) : Path.Combine(root, BatchConverter.OutputFolderName);
            var options = new BatchOptions(files, root, output, format, resize,
                percent ?? 100, width ?? maxW ?? 0, height ?? maxH ?? 0, smooth, overwrite,
                fitMode, !crispFree, scale ?? 2, combine, dpi);

            var (o, s, f) = BatchConverter.RunAsync(options, log, new Progress<double>(), CancellationToken.None)
                .GetAwaiter().GetResult();
            ok += o; skipped += s; failed += f;
            Console.WriteLine($"Saved in: {output}");
        }

        Console.WriteLine($"Done: {ok} converted, {skipped} skipped, {failed} failed.");
        return failed > 0 ? 1 : 0;
    }

    private static (int, int) ParseSize(string text)
    {
        var parts = text.ToLowerInvariant().Replace('×', 'x').Split('x');
        if (parts.Length != 2) throw new ArgumentException($"Size must look like 1920x1080, not '{text}'");
        return (ParseInt(parts[0], 1, 16384), ParseInt(parts[1], 1, 16384));
    }

    private static int ParseInt(string text, int min, int max)
    {
        if (!int.TryParse(text, out var value) || value < min || value > max)
            throw new ArgumentException($"'{text}' must be a number from {min} to {max}");
        return value;
    }

    private static void PrintHelp()
    {
        var formats = string.Join(", ", ImageFiles.SaveFormats.Select(f => f.Extensions[0]));
        Console.WriteLine($$"""

        PaintShifter – drawing program and image converter

          PaintShifter                         open the program
          PaintShifter <file>                  open the program with this image (PSD, PNG, PDF…)
          PaintShifterCli convert <in…> --to <format> [options]
          PaintShifterCli --help               show this help

        In a terminal, use PaintShifterCli: it waits until the work is done and shows everything.
        (While developing: dotnet run -- convert …)

        <in> can be files, folders or patterns like *.psd. Results go to a "converted" folder
        next to the originals, unless you use --out.

        Formats: {{formats}}

        Options:
          --to <format>       format to make (required)
          --out <folder>      where to save
          --size 1920x1080    exact size (with --fit)
          --fit fit|fill|stretch   fit = whole image + transparent edges (default),
                              fill = fill and cut edges, stretch = squeeze to size
          --max 512x512       make big images smaller, never bigger
          --percent 50        scale in percent
          --scale 4           pixel scale x2…x16, sharp pixels (sprites)
          --smooth            soft scaling (photos) instead of sharp pixels
          --any-step          with --size: don't limit to whole steps (x2, x3…)
          --dpi 300           resolution for PDF pages that are read (default 150)
          --combine           with --to pdf: all images as pages in one PDF
          -r, --recursive     also look in sub-folders
          --overwrite         replace files that already exist

        Examples:
          PaintShifterCli convert D:\Sprites --to png
          PaintShifterCli convert D:\Sprites\*.psd --to png --scale 4
          PaintShifterCli convert hero.psd --to png --size 1920x1080 --fit fit
          PaintShifterCli convert rapport.pdf --to png --dpi 300
          PaintShifterCli convert D:\Comic --to pdf --combine --out D:\Done

        """);
    }

    private class ConsoleLog : IProgress<string>
    {
        public void Report(string value) => Console.WriteLine("  " + value);
    }

    // A Windows "GUI" program has no console. Borrow the terminal it was started from,
    // so the text shows up in PowerShell / cmd.
    private static void AttachToTerminal()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (AttachConsole(-1))
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(stdout);
            Console.SetError(stdout);
            Console.WriteLine();
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
