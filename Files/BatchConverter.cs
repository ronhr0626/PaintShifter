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
    int ScaleFactor = 2,
    bool CombinePdf = false,   // all pictures as pages in one PDF
    int PdfDpi = 150);         // resolution for PDF pages that are read

// Converts many images at once (e.g. a folder of PSD files to PNG), optionally resizing them
public static class BatchConverter
{
    // Name of the folder results go to by default (next to the originals)
    public const string OutputFolderName = "converted";

    // All images in a folder that PaintShifter can open
    public static List<string> FindImages(string folder, bool includeSubfolders)
    {
        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        return Directory.EnumerateFiles(folder, "*.*", option)
            .Where(f => ImageFiles.OpenExtensions.Contains(Path.GetExtension(f).TrimStart('.').ToLowerInvariant()))
            // Skip our own output folders, so results are not converted again
            .Where(f => !Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .SkipLast(1).Any(part => part.Equals(OutputFolderName, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f)
            .ToList();
    }

    public static async Task<(int Converted, int Skipped, int Failed)> RunAsync(
        BatchOptions options, IProgress<string> log, IProgress<double> progress, CancellationToken cancel)
    {
        int converted = 0, skipped = 0, failed = 0;
        Directory.CreateDirectory(options.OutputFolder);
        var combined = new List<PixelDocument>(); // pages for "combine into one PDF"

        for (int i = 0; i < options.Files.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var file = options.Files[i];

            // Keep the same sub-folder structure in the output folder
            var relative = Path.GetRelativePath(options.SourceRoot, file);
            if (relative.StartsWith("..")) relative = Path.GetFileName(file);

            try
            {
                // A PDF gives one picture per page, other files one picture
                var pictures = new List<(PixelDocument Doc, string Relative, string Display)>();
                if (Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    var bytes = await File.ReadAllBytesAsync(file, cancel);
                    int count = PdfFiles.GetPages(bytes).Count;
                    for (int p = 0; p < count; p++)
                    {
                        var page = PdfFiles.RenderPage(bytes, p, options.PdfDpi, transparent: false);
                        var name = count == 1 ? relative : Path.Combine(Path.GetDirectoryName(relative) ?? "",
                            $"{Path.GetFileNameWithoutExtension(relative)}_page{p + 1}{Path.GetExtension(relative)}");
                        pictures.Add((page, name, count == 1 ? relative : $"{relative}, page {p + 1}"));
                    }
                }
                else
                {
                    await using var input = File.OpenRead(file);
                    pictures.Add((await ImageFiles.LoadAsync(input, file), relative, relative));
                }

                foreach (var (picture, rel, display) in pictures)
                {
                    var doc = Resize(picture, options);

                    if (options.CombinePdf)
                    {
                        combined.Add(doc);
                        converted++;
                        log.Report($"Added page: {display} ({doc.Width}×{doc.Height})");
                        continue;
                    }

                    var target = Path.Combine(options.OutputFolder, Path.ChangeExtension(rel, options.Format.Extensions[0]));
                    if (File.Exists(target) && !options.Overwrite)
                    {
                        skipped++;
                        log.Report($"Skipped (already exists): {display}");
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using (var output = File.Create(target))
                        await ImageFiles.SaveAsync(doc, output, options.Format);

                    converted++;
                    log.Report($"OK: {display} → {Path.GetFileName(target)} ({doc.Width}×{doc.Height})");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                log.Report($"FAILED: {relative} – {ex.Message}");
            }

            progress.Report((i + 1) * 100.0 / options.Files.Count);
        }

        // Combine: write all collected pages into one PDF
        if (options.CombinePdf && combined.Count > 0)
        {
            var target = Path.Combine(options.OutputFolder, "combined.pdf");
            for (int n = 2; File.Exists(target) && !options.Overwrite; n++)
                target = Path.Combine(options.OutputFolder, $"combined ({n}).pdf");

            await using var output = File.Create(target);
            await ImageFiles.SavePdfPagesAsync(combined, output);
            log.Report($"Saved {combined.Count} pages in {Path.GetFileName(target)}");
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
