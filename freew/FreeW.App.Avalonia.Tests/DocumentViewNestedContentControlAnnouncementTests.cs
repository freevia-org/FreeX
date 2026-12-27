using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedContentControlAnnouncementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_control_announcements_follow_the_nested_caret_and_its_boundaries(bool locked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var innerField = Run.PlainTextControl("Bob", alias: "Inner");
            if (locked)
                innerField.Control = innerField.Control! with { LockMode = ContentControlLockMode.ContentLocked };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(innerField);
            paragraph.Runs.Add(new Run(" tail"));
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var body = new Paragraph();
            body.Runs.Add(Run.PlainTextControl("Body", alias: "Outer"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(body);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));

            void Place(int offset)
            {
                var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Name: Bob tail" && s.Offset == offset);
                Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            }

            Assert.True(view.MoveCaretToDocumentEdge(toEnd: false));
            Assert.StartsWith("Outer,", view.AutomationSelectionStatus());
            Place(7);
            var status = view.AutomationSelectionStatus();
            Assert.StartsWith(locked
                ? "Inner, plain-text field, Plain-text field, locked; "
                : "Inner, plain-text field, Plain-text field; ", status);
            Assert.DoesNotContain("Outer,", status);

            Place(6);
            Assert.StartsWith("Inner,", view.AutomationSelectionStatus());
            view.SimulateKeyForTest(Key.Left, shift: true);
            Assert.DoesNotContain("Inner,", view.AutomationSelectionStatus());
            Place(9);
            Assert.DoesNotContain("Inner,", view.AutomationSelectionStatus());
            Assert.DoesNotContain("Outer,", view.AutomationSelectionStatus());
            Place(10);
            Assert.DoesNotContain("Inner,", view.AutomationSelectionStatus());
            Assert.DoesNotContain("Outer,", view.AutomationSelectionStatus());

            Assert.True(view.MoveCaretToDocumentEdge(toEnd: false));
            Assert.StartsWith("Outer,", view.AutomationSelectionStatus());
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Ordinary_table_cell_control_announcements_are_preserved()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(Run.PlainTextControl("Bob", alias: "Cell"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 7, 0, 0, 0, 7);
            Assert.StartsWith("Cell,", view.AutomationSelectionStatus());
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 1);
            Assert.DoesNotContain("Cell,", view.AutomationSelectionStatus());
        });
        Assert.True(ran);
    }
}
