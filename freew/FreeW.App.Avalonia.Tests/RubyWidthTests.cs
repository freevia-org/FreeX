using Avalonia;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class RubyWidthTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wide_guide_reserves_space_before_the_following_text(bool inCell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            double FollowingX(string guide)
            {
                var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 16 };
                ruby.BaseFragments.Add(new RubyTextFragment("x", RunFormatting.Default));
                ruby.PhoneticFragments.Add(new RubyTextFragment(guide, RunFormatting.Default));
                var paragraph = new Paragraph();
                paragraph.Runs.Add(Run.FromRuby(ruby));
                paragraph.Runs.Add(new Run("Z", RunFormatting.Default with { Bold = true }));
                var doc = TextDocument.CreateEmpty();
                doc.Blocks.Clear();
                if (inCell)
                {
                    var cell = new TableCell();
                    cell.Paragraphs.Add(paragraph);
                    var row = new TableRow();
                    row.Cells.Add(cell);
                    var table = new Table();
                    table.Rows.Add(row);
                    doc.Blocks.Add(table);
                }
                else doc.Blocks.Add(paragraph);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(800, 2000));
                return view.BuildPdfContent().Pages.SelectMany(page => page.Ops)
                    .OfType<PdfText>().Single(op => op.Text == "Z").X;
            }

            FollowingX("a long phonetic guide").Should().BeGreaterThan(FollowingX("x") + 5);
        });
        Assert.True(ran);
    }
}
