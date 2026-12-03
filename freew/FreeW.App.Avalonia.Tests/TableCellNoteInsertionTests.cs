using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class TableCellNoteInsertionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public Task InsertionUsesTheSelectedCellParagraphAndKeepsOneUndoableReference(
        bool endnote, bool hasBody, bool precedingCellSpansColumns) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var body = new Paragraph("BODY_STAYS");
        if (hasBody) document.Blocks.Add(body);
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 432;
        table.Rows[0].Cells[0].GridSpan = precedingCellSpansColumns ? 2 : 1;
        table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("LEFT_STAYS"));
        table.ColumnWidthsPt.Clear();
        for (var index = 0; index < (precedingCellSpansColumns ? 3 : 2); index++) table.ColumnWidthsPt.Add(144);
        var target = table.Rows[0].Cells[1];
        target.Paragraphs.Clear(); target.Paragraphs.Add(new Paragraph("FIRST_PARAGRAPH_STAYS"));
        var paragraph = new Paragraph(); paragraph.Runs.Clear();
        var formatting = RunFormatting.Default with { Italic = true, ColorHex = "#235F91" };
        paragraph.Runs.Add(new Run("before after", formatting)); target.Paragraphs.Add(paragraph);
        var originalRuns = paragraph.Runs.ToArray();
        var tableIndex = document.Blocks.Count; document.Blocks.Add(table);
        var roots = document.Blocks.ToArray();
        var gridColumn = precedingCellSpansColumns ? 2 : 1;
        using var view = new DocumentView(); view.LoadDocument(document);
        if (hasBody) view.SetSelectionRangePublic(0, 0, 0, 0);
        view.PlaceCaretInCell(tableIndex, 0, gridColumn, 1, 7);
        view.CellCaretInfo.Should().Be((tableIndex, 0, gridColumn, 1, 7),
            "the regression must enter the real cell-caret path before insertion");
        view.CaretTableCell()!.Value.ColumnIndex.Should().Be(1,
            "a grid column after a spanned neighbor is not a model cell index");

        if (endnote) view.InsertEndnote("authored note");
        else view.InsertFootnote("authored note");

        AssertInserted();
        view.CellCaretInfo.Should().Be((tableIndex, 0, gridColumn, 1, 8),
            "insertion must retain the selected cell and leave its caret after the reference");
        using var output = new MemoryStream(); DocxWriter.Write(document, output);
        output.Position = 0; var reopened = DocxReader.Read(output);
        var savedTable = reopened.Blocks.OfType<Table>().Should().ContainSingle().Which;
        var savedParagraph = savedTable.Rows[0].Cells[1].Paragraphs[1];
        savedParagraph.Runs.Select(run => run.Text).Should().Equal("before ", "1", "after");
        IsReference(savedParagraph.Runs[1], endnote).Should().BeTrue();
        savedParagraph.Runs[0].Formatting.Italic.Should().BeTrue();
        savedParagraph.Runs[2].Formatting.Italic.Should().BeTrue();
        NoteText(reopened, endnote).Should().Be("authored note");
        AssertInserted();

        view.Undo();
        paragraph.Runs.Should().Equal(originalRuns);
        document.Footnotes.Should().BeEmpty(); document.Endnotes.Should().BeEmpty();
        AssertUnrelatedSource();
        view.CanUndo.Should().BeFalse("the note store and reference insertion form one edit");
        view.CanRedo.Should().BeTrue();
        view.Redo(); AssertInserted();

        void AssertInserted()
        {
            paragraph.Runs.Select(run => run.Text).Should().Equal("before ", "1", "after");
            IsReference(paragraph.Runs[1], endnote).Should().BeTrue();
            paragraph.Runs[0].Formatting.Should().Be(formatting);
            paragraph.Runs[2].Formatting.Should().Be(formatting);
            NoteText(document, endnote).Should().Be("authored note");
            if (endnote) document.Footnotes.Should().BeEmpty();
            else document.Endnotes.Should().BeEmpty();
            AssertUnrelatedSource();
        }

        void AssertUnrelatedSource()
        {
            document.Blocks.Should().Equal(roots, "a cell insertion must not append or retarget a body paragraph");
            table.Rows[0].Cells[1].Should().BeSameAs(target);
            target.Paragraphs[1].Should().BeSameAs(paragraph);
            target.Paragraphs[0].PlainText.Should().Be("FIRST_PARAGRAPH_STAYS");
            table.Rows[0].Cells[0].PlainText.Should().Be("LEFT_STAYS");
            body.PlainText.Should().Be("BODY_STAYS");
            body.Runs.Should().NotContain(run => run.FootnoteId != null || run.EndnoteId != null);
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrdinaryBodyInsertionKeepsItsExistingCaretAndUndoBehavior(bool endnote) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var paragraph = new Paragraph("before after"); document.Blocks.Add(paragraph);
        var originalRuns = paragraph.Runs.ToArray();
        using var view = new DocumentView(); view.LoadDocument(document);
        view.SetSelectionRangePublic(0, 7, 0, 7); view.CellCaretInfo.Should().BeNull();
        if (endnote) view.InsertEndnote("body note"); else view.InsertFootnote("body note");
        paragraph.Runs.Select(run => run.Text).Should().Equal("before ", "1", "after");
        IsReference(paragraph.Runs[1], endnote).Should().BeTrue();
        NoteText(document, endnote).Should().Be("body note");
        view.CellCaretInfo.Should().BeNull();
        view.Undo(); paragraph.Runs.Should().Equal(originalRuns);
        document.Footnotes.Should().BeEmpty(); document.Endnotes.Should().BeEmpty();
        view.Redo(); IsReference(paragraph.Runs[1], endnote).Should().BeTrue();
        NoteText(document, endnote).Should().Be("body note");
    }, CancellationToken.None);

    private static bool IsReference(Run run, bool endnote) => endnote
        ? run.EndnoteId == 1 && run.FootnoteId == null
        : run.FootnoteId == 1 && run.EndnoteId == null;

    private static string NoteText(TextDocument document, bool endnote) => endnote
        ? document.Endnotes.Should().ContainSingle().Which.Value.PlainText
        : document.Footnotes.Should().ContainSingle().Which.Value.PlainText;
}
