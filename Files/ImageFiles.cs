using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ImageMagick;
using PaintShifter.Drawing;

namespace PaintShifter.Files;

// Loading and saving images with Magick.NET (ImageMagick): PNG, PSD, JPG, BMP, GIF, WebP, TGA, TIFF ...
public static class ImageFiles
{
    // Formats we offer in the Save dialog: name, extensions, Magick format
    public record SaveFormat(string Name, string[] Extensions, MagickFormat Format, bool SupportsAlpha);

    public static readonly SaveFormat[] SaveFormats =
    {
        new("PNG image", new[] { "png" }, MagickFormat.Png32, true),
        new("Photoshop document", new[] { "psd" }, MagickFormat.Psd, true),
        new("JPEG image", new[] { "jpg", "jpeg" }, MagickFormat.Jpeg, false),
        new("WebP image", new[] { "webp" }, MagickFormat.WebP, true),
        new("BMP image", new[] { "bmp" }, MagickFormat.Bmp, true),
        new("GIF image", new[] { "gif" }, MagickFormat.Gif, true),
        new("TGA image", new[] { "tga" }, MagickFormat.Tga, true),
        new("TIFF image", new[] { "tif", "tiff" }, MagickFormat.Tiff, true)
    };

    // Extensions we can open (everything we save + a few extras)
    public static readonly string[] OpenExtensions =
    {
        "png", "psd", "jpg", "jpeg", "webp", "bmp", "gif", "tga", "tif", "tiff", "ico", "dds", "psb"
    };

    // Finds the save format from a file name, e.g. "player.psd" -> PSD. Falls back to PNG.
    public static SaveFormat FormatFromPath(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        foreach (var f in SaveFormats)
            if (Array.IndexOf(f.Extensions, ext) >= 0) return f;
        return SaveFormats[0];
    }

    // ---------- Load ----------

    // Reads an image into a PixelDocument.
    // For PSD the first image in the file is the flattened composite ("Maximize compatibility").
    // For animated GIF/WebP we take the first frame.
    // fileName is used as a hint for formats that have no signature in the file (TGA).
    public static async Task<PixelDocument> LoadAsync(Stream stream, string? fileName = null)
    {
        var settings = new MagickReadSettings();
        var ext = Path.GetExtension(fileName ?? "").TrimStart('.').ToLowerInvariant();
        if (ext == "tga") settings.Format = MagickFormat.Tga;

        using var images = new MagickImageCollection();
        await images.ReadAsync(stream, settings);

        if (images.Count == 0)
            throw new InvalidDataException("The file contains no images.");

        using var image = (MagickImage)images[0].Clone();
        return ToDocument(image);
    }

    internal static PixelDocument ToDocument(MagickImage image)
    {
        image.Depth = 8;
        if (!image.HasAlpha) image.Alpha(AlphaAction.Opaque); // make sure we always get 4 channels

        int width = (int)image.Width;
        int height = (int)image.Height;

        var doc = new PixelDocument(width, height) { Dpi = ReadDpi(image) };
        var bytes = image.ToByteArray(MagickFormat.Rgba); // raw R,G,B,A bytes - same order as our document
        Array.Copy(bytes, doc.Pixels, Math.Min(bytes.Length, doc.Pixels.Length));
        return doc;
    }

    // DPI stored in the file (falls back to 96 when the file has none)
    private static int ReadDpi(MagickImage image)
    {
        var density = image.Density;
        if (density.X <= 0) return 96;

        double dpi = density.Units == DensityUnit.PixelsPerCentimeter
            ? density.X * 2.54
            : density.X;

        int rounded = (int)Math.Round(dpi);
        return rounded is >= 1 and <= 10000 ? rounded : 96;
    }

    // ---------- Save ----------

    public static async Task SaveAsync(PixelDocument doc, Stream stream, SaveFormat format)
    {
        using var image = FromDocument(doc);

        if (format.Format == MagickFormat.Psd)
        {
            await SavePsdAsync(image, stream);
            return;
        }

        if (!format.SupportsAlpha)
        {
            // JPEG has no transparency: put the picture on a white background
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        if (format.Format == MagickFormat.WebP)
            image.Settings.SetDefine(MagickFormat.WebP, "lossless", "true"); // keep pixel art sharp

        await image.WriteAsync(stream, format.Format);
    }

    // PSD: first the flattened composite (for other programs), then one real layer for Photoshop
    private static async Task SavePsdAsync(MagickImage image, Stream stream)
    {
        using var psd = new MagickImageCollection();

        var composite = image.Clone();
        psd.Add(composite);

        var layer = image.Clone();
        layer.Label = "Layer 1";
        psd.Add(layer);

        await psd.WriteAsync(stream, MagickFormat.Psd);
    }

    internal static MagickImage FromDocument(PixelDocument doc)
    {
        var settings = new MagickReadSettings
        {
            Width = (uint)doc.Width,
            Height = (uint)doc.Height,
            Format = MagickFormat.Rgba,
            Depth = 8
        };
        var image = new MagickImage(doc.Pixels, settings);

        // Store DPI in the file so printers / Word / Photoshop know the physical size (e.g. A4)
        image.Density = new Density(doc.Dpi, doc.Dpi, DensityUnit.PixelsPerInch);
        return image;
    }

    // ---------- Helpers for resize and the clipboard ----------

    // Smooth resize (good for photos). For sprites use ImageOps.ResizeSharp instead
    public static PixelDocument ResizeSmooth(PixelDocument doc, int width, int height)
    {
        using var image = FromDocument(doc);
        image.FilterType = FilterType.Lanczos;
        image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
        var result = ToDocument(image);
        result.Dpi = doc.Dpi;
        return result;
    }

    // PNG bytes of a document (used to put pixels on the Windows clipboard)
    public static async Task<byte[]> ToPngBytesAsync(PixelDocument doc)
    {
        using var ms = new MemoryStream();
        await SaveAsync(doc, ms, SaveFormats[0]);
        return ms.ToArray();
    }
}
