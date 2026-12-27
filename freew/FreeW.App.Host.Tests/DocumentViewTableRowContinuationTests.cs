using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class DocumentViewTableRowContinuationTests
{
    [StaFact]
    public void CommitToModel_PreservesParagraphOrderAndRunFormattingAcrossRotatedCellFragments()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();

        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.TextDirection = CellTextDirection.Rotate90;
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(ParagraphWithRuns(
            new Run("First "),
            new Run("bold", RunFormatting.Default with { Bold = true })));
        cell.Paragraphs.Add(ParagraphWithRuns(
            new Run("Second "),
            new Run("italic", RunFormatting.Default with { Italic = true })));
        cell.Paragraphs.Add(ParagraphWithRuns(
            new Run("Third "),
            new Run("underlined", RunFormatting.Default with { Underline = true })));
        document.Blocks.Add(table);

        var view = new DocumentView();
        view.LoadModel(document);
        view.CommitToModel();

        var recoveredCell = view.Model.Blocks.OfType<Table>().Single()
            .Rows.Single().Cells.Single();
        recoveredCell.Paragraphs.Should().HaveCount(3);
        recoveredCell.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal("First bold", "Second italic", "Third underlined");

        recoveredCell.Paragraphs[0].Runs.Single(run => run.Text == "bold").Formatting.Bold.Should().BeTrue();
        recoveredCell.Paragraphs[1].Runs.Single(run => run.Text == "italic").Formatting.Italic.Should().BeTrue();
        recoveredCell.Paragraphs[2].Runs.Single(run => run.Text == "underlined").Formatting.Underline.Should().BeTrue();
    }

    private static Paragraph ParagraphWithRuns(params Run[] runs)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.AddRange(runs);
        return paragraph;
    }
}
