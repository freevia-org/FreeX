using System.Windows;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Wpf;

namespace FreeP.App.Host.Tests;

public sealed class RunDecorationTests
{
    [StaFact]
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
        decorations[2].PenOffset.Should().Be(0.12);
        decorations[2].PenOffsetUnit.Should().Be(TextDecorationUnit.FontRenderingEmSize);
    }

    [StaFact]
    public void SingleStrike_DoesNotAddSecondLine()
    {
        SlideCanvas.RunDecorations(new ResolvedRun { Strikethrough = true })!
            .Count.Should().Be(1);
        SlideCanvas.RunDecorations(new ResolvedRun { DoubleStrikethrough = true }).Should().BeNull();
    }
}
