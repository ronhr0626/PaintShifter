using Avalonia.Headless.XUnit;
using Avalonia.Media;
using PaintShifter.Drawing;
using PaintShifter.History;
using Xunit;
using static PaintShifter.Tests.TestHelpers;

namespace PaintShifter.Tests;

public class UndoTests
{
    [AvaloniaFact]
    public void Undo_and_redo_give_back_the_exact_pixels()
    {
        var (window, surface, _) = OpenWindow();
        surface.PenColor = Colors.Red;
        surface.BrushSize = 2;

        var before = (byte[])surface.Document!.Pixels.Clone();
        MouseDraw(window, surface, (5, 5), (20, 5), (20, 20));
        var after = (byte[])surface.Document!.Pixels.Clone();
        Assert.NotEqual(before, after);

        surface.Undo();
        Assert.Equal(before, surface.Document!.Pixels);

        surface.Redo();
        Assert.Equal(after, surface.Document!.Pixels);
        window.Close();
    }

    [AvaloniaFact]
    public void A_small_stroke_only_stores_the_changed_area()
    {
        var (window, surface, _) = OpenWindow(imageSize: 512, zoom: 1);
        surface.PenColor = Colors.Blue;

        MouseDraw(window, surface, (10, 10), (12, 10));

        // The whole image is 512 × 512 × 4 bytes = 1 MB; one short stroke must be far smaller
        Assert.True(surface.History.UsedBytes < 10_000, $"Used {surface.History.UsedBytes} bytes");
        window.Close();
    }

    [AvaloniaFact]
    public void Drawing_the_same_colour_again_makes_no_undo_step()
    {
        var (window, surface, _) = OpenWindow();
        surface.PenColor = Colors.Black;
        MouseDraw(window, surface, (3, 3));
        int steps = surface.History.UndoCount;

        MouseDraw(window, surface, (3, 3)); // same pixel, same colour: nothing changes
        Assert.Equal(steps, surface.History.UndoCount);
        window.Close();
    }

    [AvaloniaFact]
    public void History_steps_have_names_and_jumping_back_works()
    {
        var (window, surface, _) = OpenWindow();
        surface.PenColor = Colors.Green;
        MouseDraw(window, surface, (1, 1));
        surface.AddLayer();
        surface.SetLayerBlend(BlendMode.Multiply);

        var names = surface.History.UndoNames.ToList();
        Assert.Equal(3, names.Count);
        Assert.Contains(names, n => n.Contains("Pencil"));

        surface.GoToHistory(0); // back to the start
        Assert.Single(surface.Image!.Layers);
        Assert.Equal(3, surface.History.RedoCount);
        window.Close();
    }

    [Fact]
    public void Memory_limit_removes_the_oldest_steps()
    {
        const long oneMb = 1024 * 1024; // the smallest limit allowed
        var stack = new UndoStack { MaxBytes = oneMb };
        for (int i = 0; i < 10; i++)
            stack.PushSnapshot(new LayerPixelsSnapshot(Guid.NewGuid(), new byte[300_000]) { Name = $"Step {i}" });

        Assert.True(stack.UsedBytes <= oneMb);
        Assert.True(stack.UndoCount < 10);
        Assert.True(stack.LostOldSteps);
        Assert.Equal("Step 9", stack.UndoNames.Last());
    }
}
