using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class UpdateFieldAtOrdinaryCaretTests
{
    [Fact]
    public async Task UpdatesDocumentFieldsWhenBodyCaretIsOutsideAField()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Properties.Title = "Current title";
            var title = Run.TitleField("stale title");
            var locked = Run.TitleField("locked title");
            locked.FieldLocked = true;
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { new Run("Ordinary text") } });
            document.Blocks.Add(new Paragraph { Runs = { title, new Run(" / "), locked } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            view.MoveCaretToBlockForTest(0, 3);

            view.UpdateFieldAtCaret();

            title.Text.Should().Be("Current title");
            locked.Text.Should().Be("locked title");
        });
        ran.Should().BeTrue();
    }
}
