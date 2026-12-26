using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewFormNavigationOrderTests
{
    [Fact]
    public async Task Tab_from_ordinary_nested_text_uses_document_order_in_both_directions()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            static Paragraph Field(string text) => new()
            {
                Runs = { new Run(text) { ComplexField = new ComplexField("FORMTEXT",
                    FormField: LegacyFormField.CreateDefault(LegacyFormFieldKind.Text)) } }
            };
            var first = Field("First");
            var before = Field("Before");
            var after = Field("After");
            var ordinary = new Paragraph { Runs = { new Run("Ordinary") } };
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(ordinary);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(first);
            document.Blocks.Add(before);
            document.Blocks.Add(outer);
            document.Blocks.Add(after);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Ordinary" && s.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(Key.Tab);
            view.InsertText("Forward");
            Assert.Equal("Forward", after.PlainText);

            view.Measure(new Size(900, 4000));
            stop = view.NestedCaretStopsForTest.First(s => s.Text == "Ordinary" && s.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.InsertText("Backward");
            Assert.Equal("Backward", before.PlainText);
            Assert.Equal("First", first.PlainText);
        });
        Assert.True(ran);
    }
}
