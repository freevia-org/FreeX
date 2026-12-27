using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class StorySelectionImeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Ime_maps_only_the_selected_header_or_shape_story(bool reverse, bool shapeStory)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var body = new Paragraph("private body");
            doc.Blocks.Add(body);
            var shape = new Shape(ShapeKind.TextBox, 200, 100)
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            if (shapeStory)
            {
                foreach (var value in new[] { "alpha", "beta", "gamma" })
                    shape.TextParagraphs.Add(new Paragraph(value));
                body.Runs.Add(new Run("") { Shape = shape });
            }
            else
            {
                var header = new HeaderFooter("alpha");
                header.Paragraphs.Add(new Paragraph("beta"));
                header.Paragraphs.Add(new Paragraph("gamma"));
                doc.FinalSectionHeadersFooters.Header = header;
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 3000));
            if (shapeStory)
            {
                view.SelectFloating(0, 1);
                view.EnterSelectedShapeTextEditing().Should().BeTrue();
                if (reverse) view.SetShapeParagraphSelectionForTest(2, 2, 0, 1);
                else view.SetShapeParagraphSelectionForTest(0, 1, 2, 2);
            }
            else if (reverse) view.SetHeaderSelectionForTest(2, 2, 0, 1);
            else view.SetHeaderSelectionForTest(0, 1, 2, 2);
            view.ImeContextForTest()!.Value.Should().Be(reverse
                ? ("alpha\nbeta\ngamma", 13, 1) : ("alpha\nbeta\ngamma", 1, 13));
            view.SetImeSelectionForTest(3, 8);
            view.ImeContextForTest()!.Value.Should().Be(("alpha\nbeta", 3, 8));
            view.InsertText("X");
            body.PlainText.Should().StartWith("private body");
            var result = shapeStory ? ((Paragraph)doc.Blocks[0]).Runs.Last(r => r.Shape is not null).Shape!.TextParagraphs
                : doc.FinalSectionHeadersFooters.Header!.Paragraphs;
            result.Select(p => p.PlainText).Should().Equal("alpXta", "gamma");
        });
        ran.Should().BeTrue();
    }
}
