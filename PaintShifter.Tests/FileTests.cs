using Avalonia.Media;
using PaintShifter.Drawing;
using PaintShifter.Files;
using Xunit;
using static PaintShifter.Tests.TestHelpers;

namespace PaintShifter.Tests;

public class FileTests
{
    [Fact]
    public async Task Png_round_trip_keeps_every_pixel()
    {
        var doc = new PixelDocument(8, 8);
        doc.SetPixel(1, 2, Color.FromArgb(255, 200, 100, 50));
        doc.SetPixel(3, 4, Color.FromArgb(128, 10, 20, 30)); // half transparent

        using var ms = new MemoryStream();
        await ImageFiles.SaveAsync(doc, ms, ImageFiles.FormatFromPath("x.png"));
        ms.Position = 0;
        var loaded = await ImageFiles.LoadAsync(ms, "x.png");

        Assert.Equal(doc.Pixels, loaded.Pixels);
    }

    [Fact]
    public async Task Psd_keeps_layers_blend_modes_and_hidden_layers()
    {
        var image = LayeredImage.FromDocument(Filled(16, 16, Colors.White));
        image.Layers.Add(new Layer(Filled(16, 16, Colors.Red)) { Name = "Shadow", Blend = BlendMode.Multiply, Visible = false });
        image.Layers.Add(new Layer(Filled(16, 16, Colors.Blue)) { Name = "Glow", Blend = BlendMode.Difference, Opacity = 0.5 });

        using var ms = new MemoryStream();
        await ImageFiles.SaveAsync(image, ms, ImageFiles.FormatFromPath("x.psd"));
        ms.Position = 0;
        var loaded = await ImageFiles.LoadLayeredAsync(ms, "x.psd");

        Assert.Equal(3, loaded.Layers.Count);
        var shadow = loaded.Layers.Single(l => l.Name == "Shadow");
        var glow = loaded.Layers.Single(l => l.Name == "Glow");
        Assert.Equal(BlendMode.Multiply, shadow.Blend);
        Assert.False(shadow.Visible);
        Assert.Equal(BlendMode.Difference, glow.Blend);
        Assert.InRange(glow.Opacity, 0.45, 0.55);
    }

    [Fact]
    public void Fit_keeps_the_shape_and_adds_transparent_edges()
    {
        var wide = Filled(40, 20, Colors.Red);
        var result = SizeConvert.ToSize(wide, 20, 20, FitMode.Fit, smooth: false, wholeSteps: false);

        Assert.Equal(20, result.Width);
        Assert.Equal(20, result.Height);
        Assert.Equal(0, result.GetPixel(10, 0).A);   // top edge is empty
        Assert.Equal(255, result.GetPixel(10, 10).A); // middle has the image
    }

    [Fact]
    public void Stretch_fills_the_whole_size()
    {
        var wide = Filled(40, 20, Colors.Red);
        var result = SizeConvert.ToSize(wide, 20, 20, FitMode.Stretch, smooth: false, wholeSteps: false);
        Assert.Equal(20 * 20, Painted(result));
    }
}
