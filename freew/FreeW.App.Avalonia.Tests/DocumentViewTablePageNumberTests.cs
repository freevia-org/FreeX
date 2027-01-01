using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTablePageNumberTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_number_from_cell_uses_its_section_and_restores_caret_on_history(bool nested)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.InsertPageNumberAtCaret();

            Assert.Same(table, document.Blocks[1]);
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            var field = Assert.Single(inserted.Runs);
            Assert.Equal(RunFieldKind.PageNumber, field.FieldKind);
            Assert.Equal("iv", field.Text);
            using var stream = new System.IO.MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            var reopenedField = Assert.Single(Assert.IsType<Paragraph>(reopened.Blocks[2]).Runs,
                run => run.FieldKind == RunFieldKind.PageNumber);
            Assert.Equal("iv", reopenedField.Text);

            view.Undo();
            Assert.Equal(4, document.Blocks.Count);
            view.InsertText("X");
            var cell = table.Rows[0].Cells[0];
            Assert.Equal("Xtarget", nested ? cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : cell.Paragraphs[0].PlainText);

            var (redoDocument, redoTable, redoView) = CreateTableDocument(nested);
            PlaceInTable(redoView, nested);
            redoView.InsertPageNumberAtCaret();
            var redoParagraph = Assert.IsType<Paragraph>(redoDocument.Blocks[2]);
            redoView.Undo();
            redoView.Redo();
            Assert.False(redoView.IsCaretInTable());
            // A field-only paragraph is not a plain-text editing target. A
            // subsequent block insertion verifies the caret's body block.
            redoView.InsertHorizontalRule();
            Assert.Same(redoParagraph, redoDocument.Blocks[2]);
            Assert.IsType<Paragraph>(redoDocument.Blocks[3]);
            Assert.Equal(6, redoDocument.Blocks.Count);
            var redoCell = redoTable.Rows[0].Cells[0];
            Assert.Equal("target", nested ? redoCell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : redoCell.Paragraphs[0].PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_number_uses_the_table_section_when_body_caret_is_elsewhere(bool nested)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell(nested ? "outer" : "target");
            if (nested)
            {
                var inner = Table.Create(1, 1);
                inner.Rows[0].Cells[0] = new TableCell("target");
                table.Rows[0].Cells[0].NestedTables.Add(inner);
            }
            var document = TextDocument.CreateEmpty();
            document.Page.PageNumberStartAt = 12;
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("First section")
            {
                SectionBreak = new Section(new PageSettings { PageNumberStartAt = 4 }, SectionBreakKind.NextPage)
            });
            document.Blocks.Add(table);
            document.Blocks.Add(new Paragraph("Second section end")
            {
                SectionBreak = new Section(new PageSettings
                {
                    PageNumberFormat = PageNumberFormat.LowerRoman,
                    PageNumberStartAt = 7
                }, SectionBreakKind.NextPage)
            });
            document.Blocks.Add(new Paragraph("Final section"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            PlaceInTable(view, nested);
            view.InsertPageNumberAtCaret();

            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            var field = Assert.Single(inserted.Runs);
            Assert.Equal(RunFieldKind.PageNumber, field.FieldKind);
            Assert.Equal("vii", field.Text);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_number_respects_protection_and_tracking(bool nested)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.InsertPageNumberAtCaret();
            Assert.Equal(4, document.Blocks.Count);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.InsertPageNumberAtCaret();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            Assert.Equal(RevisionKind.Inserted, inserted.MarkRevision);
            Assert.Equal(RevisionKind.Inserted, Assert.Single(inserted.Runs).Revision);
            Assert.False(string.IsNullOrEmpty(inserted.MarkRevisionDateXml));
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.RejectAllRevisions());
            Assert.Equal(4, document.Blocks.Count);
            Assert.Same(table, document.Blocks[1]);
        }));
    }

    private static (TextDocument Document, Table Table, DocumentView View) CreateTableDocument(bool nested)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0] = new TableCell(nested ? "outer" : "target");
        if (nested)
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("target");
            table.Rows[0].Cells[0].NestedTables.Add(inner);
        }
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Page.PageNumberStartAt = 12;
        document.Blocks.Add(new Paragraph("preceding"));
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("Section end")
        {
            SectionBreak = new Section(new PageSettings
            {
                PageNumberFormat = PageNumberFormat.LowerRoman,
                PageNumberStartAt = 4
            }, SectionBreakKind.NextPage)
        });
        document.Blocks.Add(new Paragraph("following"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 4000));
        return (document, table, view);
    }

    private static void PlaceInTable(DocumentView view, bool nested)
    {
        if (nested)
        {
            var stop = view.NestedCaretStopsForTest.First(item => item.Text == "target" && item.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
        }
        else
            view.PlaceCaretInCell(1, 0, 0, 0, 0);
    }
}
