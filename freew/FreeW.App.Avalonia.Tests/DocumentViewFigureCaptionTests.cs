using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewFigureCaptionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Figure_keeps_caption_on_page_when_requested(bool shape)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var splitWithoutKeep = false;
            foreach (var keep in new[] { false, true })
            for (var fillers = 3; fillers <= 9; fillers++)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
                for (var i = 0; i < fillers; i++) doc.Blocks.Add(new Paragraph($"Filler {i}."));
                var figureIndex = doc.Blocks.Count;
                var figure = new Paragraph
                {
                    Formatting = ParagraphFormatting.Default with { KeepWithNext = keep }
                };
                var run = new Run(string.Empty);
                if (shape) run.Shape = new Shape(ShapeKind.Rectangle, 60, 60);
                else run.Image = new InlineImage([1], 60, 60);
                figure.Runs.Add(run);
                doc.Blocks.Add(figure);
                doc.Blocks.Add(new Paragraph("Caption"));
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var figureY = shape ? view.GetPlacedForBlock(figureIndex).Min(p => p.Y)
                    : view.InlineImageRects.Single().Y;
                var gap = view.GetPlacedForBlock(figureIndex + 1).Min(p => p.Y) - figureY;
                if (keep) Assert.True(gap < 130, $"Caption separated from figure: {gap}");
                else splitWithoutKeep |= gap > 130;
            }
            Assert.True(splitWithoutKeep);
        });
        Assert.True(ran);
    }
}
