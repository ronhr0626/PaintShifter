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
        new("TIFF image", new[] { "tif", "tiff" }, MagickFormat.Tiff, true),
        new("PDF document", new[] { "pdf" }, MagickFormat.Pdf, true)
    };

    // Extensions we can open (everything we save + a few extras)
    public static readonly string[] OpenExtensions =
    {
        "png", "psd", "jpg", "jpeg", "webp", "bmp", "gif", "tga", "tif", "tiff", "ico", "dds", "psb", "pdf"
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

        // PDF: first page at 150 DPI on white paper (Open shows a dialog with more choices)
        if (ext == "pdf")
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            return PdfFiles.RenderPage(ms.ToArray(), 0, 150, transparent: false);
        }
        if (ext == "tga") settings.Format = MagickFormat.Tga;

        using var images = new MagickImageCollection();
        await images.ReadAsync(stream, settings);

        if (images.Count == 0)
            throw new InvalidDataException("The file contains no images.");

        using var image = (MagickImage)images[0].Clone();
        return ToDocument(image);
    }

    // Reads an image with its layers. PSD files keep their layers, all other formats give one layer
    public static async Task<LayeredImage> LoadLayeredAsync(Stream stream, string? fileName = null)
    {
        var settings = new MagickReadSettings();
        var ext = Path.GetExtension(fileName ?? "").TrimStart('.').ToLowerInvariant();
        if (ext == "tga") settings.Format = MagickFormat.Tga;

        // Keep the bytes: for PSD we read the blend modes straight from the file
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var fileBytes = buffer.ToArray();

        using var images = new MagickImageCollection();
        images.Read(fileBytes, settings);
        if (images.Count == 0)
            throw new InvalidDataException("The file contains no images.");

        PixelDocument composite;
        using (var first = (MagickImage)images[0].Clone())
            composite = ToDocument(first);

        // In a PSD file images[0] is the merged picture and the rest are the layers (bottom first)
        if (images[0].Format != MagickFormat.Psd || images.Count < 2)
            return LayeredImage.FromDocument(composite);

        var blendKeys = PsdLayerRecords.ReadBlendKeys(fileBytes);
        bool keysMatch = blendKeys.Count == images.Count - 1;

        var result = new LayeredImage();
        for (int i = 1; i < images.Count; i++)
        {
            using var layerImage = (MagickImage)images[i].Clone();
            var layer = ReadPsdLayer(layerImage, composite.Width, composite.Height, composite.Dpi, i);
            if (layer == null) continue;
            if (keysMatch) layer.Blend = FromBlendKey(blendKeys[i - 1]); // also right for hidden layers
            result.Layers.Add(layer);
        }

        if (result.Layers.Count == 0) return LayeredImage.FromDocument(composite);
        // Select the top visible layer (a hidden layer can't be drawn on)
        result.ActiveIndex = result.Layers.FindLastIndex(l => l.Visible);
        if (result.ActiveIndex < 0) result.ActiveIndex = result.Layers.Count - 1;
        return result;
    }

    private static Layer? ReadPsdLayer(MagickImage image, int width, int height, int dpi, int number)
    {
        if (image.Width == 0 || image.Height == 0) return null;

        // Opacity 0..255. ImageMagick has already multiplied it into the alpha channel, so undo that
        int opacity = int.TryParse(image.GetArtifact("psd:layer.opacity"), out var o) ? Math.Clamp(o, 0, 255) : 255;
        bool visible = image.GetArtifact("psd:layer.visible") != "0" && image.Compose != CompositeOperator.No;

        var piece = ToDocument(image);
        if (opacity is > 0 and < 255)
        {
            var px = piece.Pixels;
            for (int i = 3; i < px.Length; i += 4)
                px[i] = (byte)Math.Min(255, (px[i] * 255 + opacity / 2) / opacity);
        }

        // Layers can be smaller than the canvas: place them at their position
        var full = new PixelDocument(width, height) { Dpi = dpi };
        ImageOps.Stamp(full, piece, (int)image.Page.X, (int)image.Page.Y);

        return new Layer(full)
        {
            Name = string.IsNullOrWhiteSpace(image.Label) ? $"Layer {number}" : image.Label!,
            Visible = visible,
            Opacity = opacity / 255.0,
            Blend = FromComposite(image.Compose)
        };
    }

    private static CompositeOperator ToComposite(BlendMode mode) => mode switch
    {
        BlendMode.Multiply => CompositeOperator.Multiply,
        BlendMode.Screen => CompositeOperator.Screen,
        BlendMode.Overlay => CompositeOperator.Overlay,
        BlendMode.Darken => CompositeOperator.Darken,
        BlendMode.Lighten => CompositeOperator.Lighten,
        BlendMode.Add => CompositeOperator.LinearDodge,
        BlendMode.Difference => CompositeOperator.Difference,
        _ => CompositeOperator.Over
    };

    // The 4-letter codes PSD uses for blend modes
    private static string BlendKey(BlendMode mode) => mode switch
    {
        BlendMode.Multiply => "mul ",
        BlendMode.Screen => "scrn",
        BlendMode.Overlay => "over",
        BlendMode.Darken => "dark",
        BlendMode.Lighten => "lite",
        BlendMode.Add => "lddg",
        BlendMode.Difference => "diff",
        _ => "norm"
    };

    private static BlendMode FromBlendKey(string key) => key switch
    {
        "mul " => BlendMode.Multiply,
        "scrn" => BlendMode.Screen,
        "over" => BlendMode.Overlay,
        "dark" => BlendMode.Darken,
        "lite" => BlendMode.Lighten,
        "lddg" => BlendMode.Add,
        "diff" => BlendMode.Difference,
        _ => BlendMode.Normal
    };

    // Modes we don't have yet (Soft Light, Color Dodge…) open as Normal
    private static BlendMode FromComposite(CompositeOperator op) => op switch
    {
        CompositeOperator.Multiply => BlendMode.Multiply,
        CompositeOperator.Screen => BlendMode.Screen,
        CompositeOperator.Overlay => BlendMode.Overlay,
        CompositeOperator.Darken => BlendMode.Darken,
        CompositeOperator.Lighten => BlendMode.Lighten,
        CompositeOperator.LinearDodge => BlendMode.Add,
        CompositeOperator.Difference => BlendMode.Difference,
        _ => BlendMode.Normal
    };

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

        if (format.Format == MagickFormat.Pdf)
        {
            // One page; the DPI decides the paper size (e.g. 2480 × 3508 px at 300 DPI = A4)
            await image.WriteAsync(stream, MagickFormat.Pdf);
            return;
        }

        if (format.Format == MagickFormat.WebP)
            image.Settings.SetDefine(MagickFormat.WebP, "lossless", "true"); // keep pixel art sharp

        await image.WriteAsync(stream, format.Format);
    }

    // Saves an image with layers. PSD keeps the layers, other formats get all visible layers merged
    public static async Task SaveAsync(LayeredImage image, Stream stream, SaveFormat format)
    {
        if (format.Format != MagickFormat.Psd)
        {
            await SaveAsync(image.Flatten(), stream, format);
            return;
        }

        using var psd = new MagickImageCollection();

        // First the merged picture (programs without layer support show this one)
        psd.Add(FromDocument(image.Flatten()));

        // Then every layer, bottom first, with name, visibility and opacity
        foreach (var layer in image.Layers)
        {
            var copy = Layer.CopyOfPixels(layer.Pixels);
            int opacity = (int)Math.Round(layer.Opacity * 255);

            // ImageMagick divides the alpha by the opacity when it writes, so multiply it in first
            if (opacity < 255)
            {
                opacity = Math.Max(opacity, 1);
                var px = copy.Pixels;
                for (int i = 3; i < px.Length; i += 4)
                    px[i] = (byte)((px[i] * opacity + 127) / 255);
            }

            var magick = FromDocument(copy);
            magick.Label = layer.Name;
            magick.SetArtifact("psd:layer.opacity", opacity.ToString());
            // ImageMagick keeps the blend mode in Compose, but uses the same field for "hidden".
            // The real blend keys are written into the file afterwards (see below)
            magick.Compose = layer.Visible ? ToComposite(layer.Blend) : CompositeOperator.No;
            psd.Add(magick);
        }

        // ImageMagick writes hidden layers as "Normal": put the real blend modes back into the file
        var bytes = psd.ToByteArray(MagickFormat.Psd);
        PsdLayerRecords.WriteBlendKeys(bytes, image.Layers.ConvertAll(l => BlendKey(l.Blend)));
        await stream.WriteAsync(bytes);
    }

    // Many pictures in one PDF, one page each (used by Batch "combine into one PDF")
    public static async Task SavePdfPagesAsync(IEnumerable<PixelDocument> pages, Stream stream)
    {
        using var pdf = new MagickImageCollection();
        foreach (var page in pages) pdf.Add(FromDocument(page));
        await pdf.WriteAsync(stream, MagickFormat.Pdf);
    }

    // PSD with one layer (used when a plain picture is saved as PSD)
    private static async Task SavePsdAsync(MagickImage image, Stream stream)
    {
        using var psd = new MagickImageCollection();
        psd.Add(image.Clone());
        var layer = image.Clone();
        layer.Label = "Background";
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
