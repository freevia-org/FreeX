using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedContentControlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Protected_nested_text_control_respects_lock_and_undo(bool locked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Name: "));
            paragraph.Runs.Add(new Run("Bob")
            {
                Control = new ContentControl(ContentControlKind.PlainText,
                    LockMode: locked ? ContentControlLockMode.ContentLocked : ContentControlLockMode.Unlocked)
            });
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0].Paragraphs.Clear();
            inner.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.FillingForms);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Name: Bob" && s.Offset == 7);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.InsertText("x");
            Assert.Equal(locked ? "Name: Bob" : "Name: Bxob", paragraph.PlainText);
            view.BackspaceForTest();
            Assert.Equal("Name: Bob", paragraph.PlainText);
            if (!locked)
            {
                view.Undo();
                Assert.Equal("Name: Bxob", paragraph.PlainText);
                view.Undo();
                Assert.Equal("Name: Bob", paragraph.PlainText);
            }
        });
        Assert.True(ran);
    }
}
