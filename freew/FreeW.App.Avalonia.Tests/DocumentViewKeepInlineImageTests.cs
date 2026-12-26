using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewKeepInlineImageTests
{
    [Fact]
    public async Task Keep_with_next_moves_heading_with_inline_image_at_page_boundary()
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
                var image = new Paragraph();
                image.Runs.Add(new Run(string.Empty) { Image = new InlineImage([1], 60, 60) });
                doc.Blocks.Add(image);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var gap = view.InlineImageRects.Single().Y - view.GetPlacedForBlock(heading).Max(p => p.Y);
                if (keep) Assert.True(gap < 80, $"Heading separated from image: {gap}");
                else unkeptSplit |= gap > 80;
            }
            Assert.True(unkeptSplit);
        });
        Assert.True(ran);
    }
}
