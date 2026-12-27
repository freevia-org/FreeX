using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewKeepInlineDrawingTests
{
    [Theory]
    [InlineData("shape")]
    [InlineData("chart")]
    [InlineData("wordart")]
    [InlineData("smartart")]
    public async Task Keep_with_next_reserves_inline_drawing_flow(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var unkeptSplit = false;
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
                var heading = doc.Blocks.Count;
                doc.Blocks.Add(new Paragraph("Heading")
                {
                    Formatting = ParagraphFormatting.Default with { KeepWithNext = keep }
                });
                var drawing = new Paragraph();
                var run = new Run(string.Empty);
                switch (kind)
                {
                    case "shape": run.Shape = new Shape(ShapeKind.Rectangle, 60, 60); break;
                    case "chart":
                        run.Chart = Chart.Create(ChartKind.Column, new[] { "A" }, new[] { 1.0 }, "Series", null);
                        run.Chart.WidthPt = run.Chart.HeightPt = 60;
                        break;
                    case "wordart": run.WordArt = new WordArt("Text", WordArtStyle.FillBlue, 28); break;
                    case "smartart":
                        run.SmartArt = SmartArt.Create(SmartArtKind.Process, new[] { "A" });
                        run.SmartArt.WidthPt = run.SmartArt.HeightPt = 60;
                        break;
                }
                drawing.Runs.Add(run);
                doc.Blocks.Add(drawing);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var gap = view.GetPlacedForBlock(heading + 1).Min(p => p.Y)
                    - view.GetPlacedForBlock(heading).Max(p => p.Y);
                if (keep) Assert.True(gap < 80, $"{kind} separated from heading: {gap}");
                else unkeptSplit |= gap > 80;
            }
            Assert.True(unkeptSplit);
        });
        Assert.True(ran);
    }
}
