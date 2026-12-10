using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PaintShifter.Drawing;

namespace PaintShifter.Files;

public enum BatchResize
{
    None,
    Percent,
    FitInside,   // max width × height, only makes images smaller
    ExactSize,   // exact width × height (screen, icon…) with Fit / Fill / Stretch
    PixelScale   // ×2, ×3… with sharp pixels
}

// Everything the batch converter needs to know
public record BatchOptions(
    IReadOnlyList<string> Files,
    string SourceRoot,
    string OutputFolder,
    ImageFiles.SaveFormat Format,
    BatchResize Resize,
    int Percent,
    int MaxWidth,
    int MaxHeight,
    bool SmoothResize,
    bool Overwrite,
    FitMode Mode = FitMode.Fit,
    bool WholeSteps = true,
    int ScaleFactor = 2);

// Converts many images at once (e.g. a folder of PSD files to PNG), optionally resizing them
public static class BatchConverter
{
    // All images in a folder that PaintShifter can open
    public static List<string> FindImages(string folder, bool includeSubfolders)
    {
        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.EnumerateFiles(folder, "*.*", option)
            .Where(f => ImageFiles.OpenExtensions.Contains(Path.GetExtension(f).TrimStart('.').ToLowerInvariant()))
            .OrderBy(f => f)
            .ToList();
    }

    public static async Task<(int Converted, int Skipped, int Failed)> RunAsync(
        BatchOptions options, IProgress<string> log, IProgress<double> progress, CancellationToken cancel)
    {
        int converted = 0, skipped = 0, failed = 0;
        Directory.CreateDirectory(options.OutputFolder);

        for (int i = 0; i < options.Files.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var file = options.Files[i];

            // Keep the same sub-folder structure in the output folder
            var relative = Path.GetRelativePath(options.SourceRoot, file);
            if (relative.StartsWith("..")) relative = Path.GetFileName(file);
            var target = Path.Combine(options.OutputFolder,
                Path.ChangeExtension(relative, options.Format.Extensions[0]));

            try
            {
                if (File.Exists(target) && !options.Overwrite)
                {
                    skipped++;
                    log.Report($"Skipped (already exists): {relative}");
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                    PixelDocument doc;
                    await using (var input = File.OpenRead(file))
                        doc = await ImageFiles.LoadAsync(input, file);

                    doc = Resize(doc, options);

                    await using (var output = File.Create(target))
                        await ImageFiles.SaveAsync(doc, output, options.Format);

                    converted++;
                    log.Report($"OK: {relative} → {Path.GetFileName(target)} ({doc.Width}×{doc.Height})");
                }
            }
            catch (Exception ex)
            {
                failed++;
                log.Report($"FAILED: {relative} – {ex.Message}");
            }

            progress.Report((i + 1) * 100.0 / options.Files.Count);
        }

        return (converted, skipped, failed);
    }

    private static PixelDocument Resize(PixelDocument doc, BatchOptions o)
    {
        int w = doc.Width, h = doc.Height;

        switch (o.Resize)
        {
            case BatchResize.Percent:
                w = Math.Max(1, (int)Math.Round(doc.Width * o.Percent / 100.0));
                h = Math.Max(1, (int)Math.Round(doc.Height * o.Percent / 100.0));
                break;

            case BatchResize.FitInside:
                double scale = Math.Min((double)o.MaxWidth / doc.Width, (double)o.MaxHeight / doc.Height);
                if (scale >= 1) return doc; // already small enough: never make images bigger here
                w = Math.Max(1, (int)Math.Round(doc.Width * scale));
                h = Math.Max(1, (int)Math.Round(doc.Height * scale));
                break;

            case BatchResize.ExactSize:
                return SizeConvert.ToSize(doc, o.MaxWidth, o.MaxHeight, o.Mode, o.SmoothResize, o.WholeSteps);

            case BatchResize.PixelScale:
                return ImageOps.ResizeSharp(doc, doc.Width * o.ScaleFactor, doc.Height * o.ScaleFactor);

            default:
                return doc;
        }

        if (w == doc.Width && h == doc.Height) return doc;
        return o.SmoothResize ? ImageFiles.ResizeSmooth(doc, w, h) : ImageOps.ResizeSharp(doc, w, h);
    }
}
