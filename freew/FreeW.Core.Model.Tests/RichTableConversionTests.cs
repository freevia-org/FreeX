using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class RichTableConversionTests
{
    [Fact]
    public void DelimitersInsideFieldResultsDoNotSplitTheField()
    {
        var paragraph = new Paragraph();
        var field = new ComplexField(" CITATION Smith ");
        paragraph.Runs.Add(new Run("Smith, Jones") { ComplexField = field });
        paragraph.Runs.Add(new Run(",next"));

        var table = TextTableConvert.TextToTable([paragraph], ',');

        Assert.Equal(2, table.Rows[0].Cells.Count);
        var first = table.Rows[0].Cells[0].Paragraphs[0];
        Assert.Equal("Smith, Jones", first.PlainText);
        Assert.Equal(field, Assert.Single(first.Runs).ComplexField);
        Assert.Equal("next", table.Rows[0].Cells[1].PlainText);
    }

    [Fact]
    public void TextTableRoundTripPreservesRunFormattingAndParagraphStyle()
    {
        var paragraph = new Paragraph { StyleId = "Heading1" };
        paragraph.Runs.Add(new Run("ab,", RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new Run("cd,,ef", RunFormatting.Default with { Italic = true }));
        var table = TextTableConvert.TextToTable([paragraph], ',');
        Assert.Equal(4, table.Rows[0].Cells.Count);
        Assert.Equal("ab", table.Rows[0].Cells[0].PlainText);
        Assert.True(table.Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting.Bold);
        Assert.True(table.Rows[0].Cells[1].Paragraphs[0].Runs[0].Formatting.Italic);
        Assert.Equal("", table.Rows[0].Cells[2].PlainText);

        var restored = Assert.Single(TextTableConvert.TableToText(table, ','));
        Assert.Equal("ab,cd,,ef", restored.PlainText);
        Assert.Equal("Heading1", restored.StyleId);
        Assert.True(restored.Runs[0].Formatting.Bold);
        Assert.Contains(restored.Runs, r => r.Text == "cd" && r.Formatting.Italic);
        Assert.Contains(restored.Runs, r => r.Text == "ef" && r.Formatting.Italic);
    }

    [Fact]
    public void TableToTextKeepsRunsAcrossCellParagraphs()
    {
        var table = Table.Create(1, 2);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear();
        var first = new Paragraph();
        first.Runs.Add(new Run("one", RunFormatting.Default with { Bold = true }));
        cell.Paragraphs.Add(first);
        cell.Paragraphs.Add(new Paragraph("two"));
        table.Rows[0].Cells[1] = new TableCell("three");
        var line = Assert.Single(TextTableConvert.TableToText(table, '\t'));
        Assert.Equal("one\ntwo\tthree", line.PlainText);
        Assert.True(line.Runs[0].Formatting.Bold);
    }
}
