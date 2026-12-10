using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintShifter.Drawing;

// How a layer mixes with the layers below it (like Photoshop's blend modes)
public enum BlendMode
{
    Normal,     // covers what is below
    Multiply,   // darkens: good for shadows
    Screen,     // lightens: good for light and glow
    Overlay,    // more contrast: darks darker, lights lighter
    Darken,     // keeps the darker colour
    Lighten,    // keeps the lighter colour
    Add,        // adds light (Linear Dodge): strong glow
    Difference  // inverts where colours are bright
}

// One layer: its own pixels plus name, visibility and opacity
public class Layer
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Layer";
    public bool Visible { get; set; } = true;
    public double Opacity { get; set; } = 1.0; // 0..1
    public BlendMode Blend { get; set; } = BlendMode.Normal;
    public PixelDocument Pixels { get; set; }

    public Layer(PixelDocument pixels) => Pixels = pixels;

    public Layer Clone(bool keepId = true) => new(CopyOf(Pixels))
    {
        Id = keepId ? Id : Guid.NewGuid(),
        Name = Name,
        Visible = Visible,
        Opacity = Opacity,
        Blend = Blend
    };

    public static PixelDocument CopyOfPixels(PixelDocument doc) => CopyOf(doc);

    internal static PixelDocument CopyOf(PixelDocument doc)
    {
        var copy = new PixelDocument(doc.Width, doc.Height) { Dpi = doc.Dpi };
        Array.Copy(doc.Pixels, copy.Pixels, doc.Pixels.Length);
        return copy;
    }
}

// An image made of layers. Layers[0] is the bottom layer, the last one is on top
public class LayeredImage
{
    public List<Layer> Layers { get; } = new();
    public int ActiveIndex { get; set; }

    public Layer Active => Layers[Math.Clamp(ActiveIndex, 0, Layers.Count - 1)];
    public int Width => Layers[0].Pixels.Width;
    public int Height => Layers[0].Pixels.Height;
    public int Dpi => Layers[0].Pixels.Dpi;

    public static LayeredImage FromDocument(PixelDocument doc, string name = "Background")
    {
        var image = new LayeredImage();
        image.Layers.Add(new Layer(doc) { Name = name });
        return image;
    }

    public Layer? Find(Guid id) => Layers.FirstOrDefault(l => l.Id == id);

    // "Layer 2", "Layer 3"… a name that isn't used yet
    public string NextLayerName()
    {
        for (int n = Layers.Count + 1; ; n++)
        {
            var name = $"Layer {n}";
            if (Layers.All(l => l.Name != name)) return name;
        }
    }

    // Runs the same operation on every layer (rotate, flip, crop, resize). Keeps names, ids and settings
    public LayeredImage Map(Func<PixelDocument, PixelDocument> op)
    {
        var result = new LayeredImage { ActiveIndex = ActiveIndex };
        foreach (var l in Layers)
            result.Layers.Add(new Layer(op(l.Pixels)) { Id = l.Id, Name = l.Name, Visible = l.Visible, Opacity = l.Opacity, Blend = l.Blend });
        return result;
    }

    // All visible layers merged into one picture (what you see on screen)
    public PixelDocument Flatten()
    {
        var result = new PixelDocument(Width, Height) { Dpi = Dpi };
        CompositeInto(result.Pixels);
        return result;
    }

    public void CompositeInto(byte[] target)
    {
        Array.Clear(target);
        foreach (var layer in Layers)
            if (layer.Visible && layer.Opacity > 0)
                BlendOver(target, layer.Pixels.Pixels, layer.Opacity, layer.Blend);
    }

    // Single visible layer at full opacity: the screen can show its pixels directly
    public byte[]? SingleVisiblePixels()
    {
        Layer? only = null;
        foreach (var l in Layers)
        {
            if (!l.Visible || l.Opacity <= 0) continue;
            if (only != null) return null;
            only = l;
        }
        return only != null && only.Opacity >= 1 ? only.Pixels.Pixels : null;
    }

    // Puts 'src' on top of 'dst' (both RGBA, not premultiplied) with a layer opacity and blend mode
    public static void BlendOver(byte[] dst, byte[] src, double opacity, BlendMode mode = BlendMode.Normal)
    {
        if (mode != BlendMode.Normal)
        {
            BlendOverMode(dst, src, opacity, mode);
            return;
        }

        int op = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        for (int i = 0; i < src.Length; i += 4)
        {
            int sa = src[i + 3] * op / 255;
            if (sa == 0) continue;

            int da = dst[i + 3];
            if (sa == 255 || da == 0)
            {
                dst[i] = src[i];
                dst[i + 1] = src[i + 1];
                dst[i + 2] = src[i + 2];
                dst[i + 3] = (byte)(sa == 255 ? 255 : sa);
                continue;
            }

            // Standard "over": out = src + dst × (1 − srcAlpha)
            int keep = da * (255 - sa) / 255;   // how much of dst still shows
            int outA = sa + keep;
            dst[i] = (byte)((src[i] * sa + dst[i] * keep) / outA);
            dst[i + 1] = (byte)((src[i + 1] * sa + dst[i + 1] * keep) / outA);
            dst[i + 2] = (byte)((src[i + 2] * sa + dst[i + 2] * keep) / outA);
            dst[i + 3] = (byte)outA;
        }
    }

    // Blend modes, the same way Photoshop and the W3C compositing spec do it:
    // first mix the colours with the mode, then put the result "over" what is below
    private static void BlendOverMode(byte[] dst, byte[] src, double opacity, BlendMode mode)
    {
        int op = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        for (int i = 0; i < src.Length; i += 4)
        {
            int sa = src[i + 3] * op / 255;
            if (sa == 0) continue;

            int da = dst[i + 3];
            int keep = da * (255 - sa) / 255;
            int outA = sa + keep;

            for (int c = 0; c < 3; c++)
            {
                int cs = src[i + c], cb = dst[i + c];
                // Where there is nothing below, the layer just shows its own colour
                int mixed = (cs * (255 - da) + Mix(mode, cb, cs) * da) / 255;
                dst[i + c] = (byte)((mixed * sa + cb * keep) / outA);
            }
            dst[i + 3] = (byte)outA;
        }
    }

    // One colour channel: cb = below (backdrop), cs = this layer (source), both 0..255
    private static int Mix(BlendMode mode, int cb, int cs) => mode switch
    {
        BlendMode.Multiply => cs * cb / 255,
        BlendMode.Screen => cs + cb - cs * cb / 255,
        BlendMode.Overlay => cb < 128 ? 2 * cs * cb / 255 : 255 - 2 * (255 - cs) * (255 - cb) / 255,
        BlendMode.Darken => Math.Min(cs, cb),
        BlendMode.Lighten => Math.Max(cs, cb),
        BlendMode.Add => Math.Min(255, cs + cb),
        BlendMode.Difference => Math.Abs(cs - cb),
        _ => cs
    };
}
