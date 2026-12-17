using Avalonia.Media;
using PaintShifter.Drawing;
using PaintShifter.Files;
using Xunit;
using static PaintShifter.Tests.TestHelpers;

namespace PaintShifter.Tests;

// The command line: PaintShifter convert <files> --to <format> …
public class CliTests
{
    private static async Task<string> MakePng(string folder, string name, int w, int h)
    {
        var path = Path.Combine(folder, name);
        await using var fs = File.Create(path);
        await ImageFiles.SaveAsync(Filled(w, h, Colors.Orange), fs, ImageFiles.FormatFromPath(path));
        return path;
    }

    private static async Task<PixelDocument> Load(string path)
    {
        await using var fs = File.OpenRead(path);
        return await ImageFiles.LoadAsync(fs, path);
    }

    [Fact]
    public async Task Convert_with_scale_makes_a_bigger_file_in_converted()
    {
        var folder = TempFolder();
        var input = await MakePng(folder, "sprite.png", 16, 8);

        int code = Cli.Run(new[] { "convert", input, "--to", "bmp", "--scale", "4" });

        Assert.Equal(0, code);
        var output = Path.Combine(folder, "converted", "sprite.bmp");
        Assert.True(File.Exists(output));
        var result = await Load(output);
        Assert.Equal(64, result.Width);
        Assert.Equal(32, result.Height);
    }

    [Fact]
    public async Task Convert_with_size_and_out_folder()
    {
        var folder = TempFolder();
        var outFolder = Path.Combine(folder, "icons");
        var input = await MakePng(folder, "logo.png", 100, 50);

        int code = Cli.Run(new[] { "convert", input, "--to", "png", "--size", "32x32", "--out", outFolder });

        Assert.Equal(0, code);
        var result = await Load(Path.Combine(outFolder, "logo.png"));
        Assert.Equal(32, result.Width);
        Assert.Equal(32, result.Height);
    }

    [Fact]
    public void Missing_format_gives_an_error_code()
    {
        Assert.NotEqual(0, Cli.Run(new[] { "convert", "does-not-exist.png" }));
    }

    [Fact]
    public void Help_and_convert_are_cli_commands_but_a_file_is_not()
    {
        Assert.True(Cli.IsCliCommand(new[] { "--help" }));
        Assert.True(Cli.IsCliCommand(new[] { "convert", "a.png" }));
        Assert.False(Cli.IsCliCommand(new[] { "picture.png" })); // opens the picture in the program
    }
}
