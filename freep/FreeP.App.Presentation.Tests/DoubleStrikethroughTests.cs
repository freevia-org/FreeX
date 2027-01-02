using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class DoubleStrikethroughTests
{
    [Theory]
    [InlineData("dblStrike", true)]
    [InlineData("sngStrike", false)]
    [InlineData(null, false)]
    public void Compose_PreservesAuthoredStrikeStyle(string? token, bool isDouble)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Shapes.Clear();
        var body = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "Example", Strikethrough = true, StrikeStyleToken = token });
        body.Paragraphs.Add(paragraph);
        presentation.Slides[0].Shapes.Add(new SlideShape
        {
            Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 4000000, ExtentCyEmu = 2000000, TextBody = body
        });

        var run = SlideCompositor.Compose(presentation, presentation.Slides[0])
            .OfType<DrawOp.Shape>().Single().Text!.Paragraphs.Single().Runs.Single();
        run.Strikethrough.Should().BeTrue();
        run.DoubleStrikethrough.Should().Be(isDouble);
        run.WithText("fragment").DoubleStrikethrough.Should().Be(isDouble);
    }

    [Theory]
    [InlineData("FreeP.App.Rendering.Wpf")]
    [InlineData("FreeP.App.Rendering.Avalonia")]
    public void Renderer_UsesOffsetDecorationForDoubleStrike(string project)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freep", project, "SlideCanvas.cs"));
        source.Should().Contain("TextRunDecorationPlanner.Plan(run)");
        var offsetProperty = project.EndsWith(".Avalonia", StringComparison.Ordinal)
            ? "StrokeOffsetUnit" : "PenOffsetUnit";
        source.Should().Contain($"{offsetProperty} = TextDecorationUnit.FontRenderingEmSize");
    }
}
