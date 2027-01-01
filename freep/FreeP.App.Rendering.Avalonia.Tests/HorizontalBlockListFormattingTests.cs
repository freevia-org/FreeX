using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class HorizontalBlockListFormattingTests
{
    [Fact]
    public void HorizontalBlockList_ComposesAuthoredRunAndParagraphFormatting()
    {
        var data = new SmartArtData
        {
            Family = SmartArtFamily.List,
            LayoutUniqueId = "urn:microsoft.com/office/officeart/2005/8/layout/horizontalBlockList"
        };
        var body = new TextBody();
        body.Paragraphs.Add(new Paragraph
        {
            Align = TextAlign.Left,
            Runs = { new Run { Text = "Plan", Bold = false, BoldSet = true },
                     new Run { Text = " now", Italic = true } }
        });
        body.Paragraphs.Add(new Paragraph { Align = TextAlign.Right, Runs = { new Run { Text = "Note" } } });
        data.Nodes.Add(new SmartArtNode
        {
            Text = "Plan now\nNote",
            FormattedText = new SmartArtFormattedText("Plan now\nNote", body)
        });
        var pres = Presentation.CreateEmpty();
        pres.Slides[0].Shapes.Clear();
        pres.Slides[0].Shapes.Add(new SlideShape
        {
            Kind = SlideShapeKind.SmartArt,
            ExtentCxEmu = 4_000_000,
            ExtentCyEmu = 2_000_000,
            SmartArt = new SmartArtShape { Data = data }
        });
        var shape = SlideCompositor.Compose(pres, pres.Slides[0], includeTemplateShapes: false)
            .OfType<DrawOp.Shape>().Single();
        shape.Text!.Paragraphs.Select(p => p.Align).Should().Equal(TextAlign.Left, TextAlign.Right);
        shape.Text.Paragraphs[0].Runs[0].Bold.Should().BeFalse();
        shape.Text.Paragraphs[0].Runs[1].Italic.Should().BeTrue();
    }
}
