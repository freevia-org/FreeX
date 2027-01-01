using Avalonia.Media;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class RunDecorationTests
{
    [Fact]
    public void DoubleStrike_AddsOffsetStrikeAlongsideUnderline()
    {
        var decorations = SlideCanvas.RunDecorations(new ResolvedRun
        {
            Underline = true, Strikethrough = true, DoubleStrikethrough = true
        })!;

        decorations.Count.Should().Be(3);
        decorations[0].Location.Should().Be(TextDecorationLocation.Underline);
        decorations[1].Location.Should().Be(TextDecorationLocation.Strikethrough);
        decorations[2].Location.Should().Be(TextDecorationLocation.Strikethrough);
        decorations[2].StrokeOffset.Should().Be(0.12);
        decorations[2].StrokeOffsetUnit.Should().Be(TextDecorationUnit.FontRenderingEmSize);
    }

    [Fact]
    public void SingleStrike_DoesNotAddSecondLine()
    {
        SlideCanvas.RunDecorations(new ResolvedRun { Strikethrough = true })!
            .Should().ContainSingle().Which.Location.Should().Be(TextDecorationLocation.Strikethrough);
        SlideCanvas.RunDecorations(new ResolvedRun { DoubleStrikethrough = true }).Should().BeNull();
    }
}
