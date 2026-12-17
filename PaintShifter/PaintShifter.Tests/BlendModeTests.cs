using PaintShifter.Drawing;
using Xunit;

namespace PaintShifter.Tests;

// Red (255, 0, 0) on top of grey (128, 128, 128), both fully opaque
public class BlendModeTests
{
    private static (int R, int G, int B) Blend(BlendMode mode, double opacity = 1)
    {
        var dst = new byte[] { 128, 128, 128, 255 };
        var src = new byte[] { 255, 0, 0, 255 };
        LayeredImage.BlendOver(dst, src, opacity, mode);
        return (dst[0], dst[1], dst[2]);
    }

    [Theory]
    [InlineData(BlendMode.Normal, 255, 0, 0)]
    [InlineData(BlendMode.Multiply, 128, 0, 0)]
    [InlineData(BlendMode.Screen, 255, 128, 128)]
    [InlineData(BlendMode.Darken, 128, 0, 0)]
    [InlineData(BlendMode.Lighten, 255, 128, 128)]
    [InlineData(BlendMode.Add, 255, 128, 128)]
    [InlineData(BlendMode.Difference, 127, 128, 128)]
    public void Red_on_grey(BlendMode mode, int r, int g, int b)
    {
        var (R, G, B) = Blend(mode);
        Assert.InRange(R, r - 1, r + 1);
        Assert.InRange(G, g - 1, g + 1);
        Assert.InRange(B, b - 1, b + 1);
    }

    [Fact]
    public void Half_opacity_mixes_halfway()
    {
        var (R, G, B) = Blend(BlendMode.Normal, 0.5);
        Assert.InRange(R, 190, 193); // halfway between 128 and 255
        Assert.InRange(G, 63, 65);   // halfway between 128 and 0
        Assert.InRange(B, 63, 65);
    }

    [Fact]
    public void Nothing_below_shows_the_layer_itself()
    {
        var dst = new byte[4]; // transparent
        var src = new byte[] { 10, 20, 30, 255 };
        LayeredImage.BlendOver(dst, src, 1, BlendMode.Multiply);
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, dst);
    }
}
