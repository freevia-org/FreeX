using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ProtectedFormImeTests
{
    [Fact]
    public async Task Ime_can_replace_only_the_field_inside_a_protected_table_cell()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = new Table();
            var row = new TableRow();
            var cell = new TableCell();
            cell.Paragraphs.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(Run.PlainTextControl("Bob", tag: "Name"));
            paragraph.Runs.Add(new Run(" (staff)"));
            cell.Paragraphs.Add(paragraph);
            row.Cells.Add(cell);
            table.Rows.Add(row);
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.FillingForms);
            view.PlaceCaretInCell(0, 0, 0, 0, 7);

            view.ImeContextForTest()!.Value.Should().Be(("Bob", 1, 1));
            view.SetImeSelectionForTest(0, 99);
            view.ImeContextForTest()!.Value.Should().Be(("Bob", 0, 3));
            view.InsertText("李");
            paragraph.PlainText.Should().Be("Name: 李 (staff)");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Ime_surrounding_text_and_selection_are_limited_to_the_editable_field()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(Run.PlainTextControl("Bob", tag: "Name"));
            paragraph.Runs.Add(new Run(" (staff)"));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.FillingForms);
            view.MoveCaretToBlockForTest(0, 7);

            var context = view.ImeContextForTest();
            context.Should().NotBeNull();
            context!.Value.Should().Be(("Bob", 1, 1));

            view.SetImeSelectionForTest(99, -1);
            view.ImeContextForTest()!.Value.Should().Be(("Bob", 0, 3));
            view.InsertText("李");
            view.PlainText.Should().Be("Name: 李 (staff)");

            view.SetProtection(ProtectionMode.ReadOnly);
            view.ImeContextForTest().Should().BeNull("read-only text must not be exposed to the IME");
        });
        ran.Should().BeTrue();
    }
}
