using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedLegacyFieldTests
{
    [Fact]
    public async Task Protected_tab_crosses_nested_table_boundaries_in_both_directions()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            static Paragraph Field(string text) => new()
            {
                Runs = { new Run(text) { ComplexField = new ComplexField("FORMTEXT",
                    FormField: LegacyFormField.CreateDefault(LegacyFormFieldKind.Text)) } }
            };
            var before = Field("Before");
            var middle = Field("Middle");
            var after = Field("After");
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(middle);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(before);
            document.Blocks.Add(outer);
            document.Blocks.Add(after);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Middle" && s.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Next");
            Assert.Equal("Next", after.PlainText);
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.InsertText("Inner");
            Assert.Equal("Inner", middle.PlainText);
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.InsertText("First");
            Assert.Equal("First", before.PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Protected_nested_fields_can_be_filled_navigated_and_undone()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 2);
            var field = LegacyFormField.CreateDefault(LegacyFormFieldKind.Text);
            for (var index = 0; index < 2; index++)
            {
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run(index == 0 ? "Bob" : "Sue")
                {
                    ComplexField = new ComplexField("FORMTEXT", FormField: field with { Name = $"Field{index}" })
                });
                inner.Rows[0].Cells[index].Paragraphs.Clear();
                inner.Rows[0].Cells[index].Paragraphs.Add(paragraph);
            }
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "Bob" && stop.Offset == 1);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.InsertText("x");
            Assert.Equal("Bxob", inner.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.BackspaceForTest();
            Assert.Equal("Bob", inner.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Ann");
            Assert.Equal("Ann", inner.Rows[0].Cells[1].Paragraphs[0].PlainText);
            view.Undo();
            Assert.Equal("Sue", inner.Rows[0].Cells[1].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }
}
