using Avalonia;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellRubyLayoutTests
{
    [Theory]
    [InlineData(CellTextDirection.Horizontal)]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Cell_ruby_is_exported_with_its_text_direction(CellTextDirection direction)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 10 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじ", RunFormatting.Default));
            var cell = new TableCell { TextDirection = direction };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromRuby(ruby));
            cell.Paragraphs.Add(paragraph);
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));

            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).ToArray();
            var guide = Flatten(ops).OfType<PdfText>().Single(op => op.Text == "かんじ");
            guide.FontSize.Should().Be(5);
            if (direction != CellTextDirection.Horizontal)
                ops.OfType<PdfRotationGroup>().Should().Contain(group =>
                    Flatten(group.Ops).OfType<PdfText>().Any(op => op.Text == "かんじ"));
            cell.Paragraphs.Last().PlainText.Should().Be("漢字");
        });
        Assert.True(ran);
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            var children = op switch
            {
                PdfRotationGroup rotation => rotation.Ops,
                PdfClipGroup clip => clip.Ops,
                _ => []
            };
            foreach (var child in Flatten(children))
                yield return child;
        }
    }
}
