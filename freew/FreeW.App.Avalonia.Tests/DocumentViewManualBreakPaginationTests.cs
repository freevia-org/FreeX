using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewManualBreakPaginationTests
{
    [Theory]
    [InlineData("\n", true)]
    [InlineData("\r\n", true)]
    [InlineData("\n", false)]
    [InlineData("\r\n", false)]
    public async Task Manual_lines_participate_in_keep_and_widow_planning(string separator, bool keepTogether)
    {
        var exercised = false;
        var ran = await HeadlessUiThread.Run(() =>
        {
            int[] LinesPerPage(int filler, bool protect)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                doc.Page.WidthPt = 360;
                doc.Page.HeightPt = 216;
                doc.Page.MarginLeftPt = doc.Page.MarginRightPt = 36;
                doc.Page.MarginTopPt = doc.Page.MarginBottomPt = 36;
                for (var index = 0; index < filler; index++)
                    doc.Blocks.Add(new Paragraph("Filler"));
                doc.Blocks.Add(new Paragraph(string.Join(separator, "One", "Two", "Three", "Four"))
                {
                    Formatting = ParagraphFormatting.Default with
                    {
                        KeepLinesTogether = protect && keepTogether,
                        WidowControl = protect && !keepTogether,
                        WidowControlIsSet = true
                    }
                });
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(600, 3000));
                var ys = view.GetPlacedForBlock(filler).Where(g => char.IsLetter(g.Ch))
                    .Select(g => g.Y).Distinct().OrderBy(y => y).ToArray();
                var groups = new List<int>();
                for (var index = 0; index < ys.Length; index++)
                {
                    if (index == 0 || ys[index] - ys[index - 1] > 60)
                        groups.Add(1);
                    else
                        groups[^1]++;
                }
                return [.. groups];
            }

            for (var filler = 1; filler < 16; filler++)
            {
                var unprotected = LinesPerPage(filler, false);
                if (unprotected.Length < 2 || !unprotected.Contains(1)) continue;
                exercised = true;
                var protectedLines = LinesPerPage(filler, true);
                Assert.Equal(4, protectedLines.Sum());
                Assert.All(protectedLines, count => Assert.True(count >= 2));
                if (keepTogether) Assert.Single(protectedLines);
                break;
            }
        });
        Assert.True(ran);
        Assert.True(exercised, "The fixture must exercise a stranded manual line.");
    }
}
