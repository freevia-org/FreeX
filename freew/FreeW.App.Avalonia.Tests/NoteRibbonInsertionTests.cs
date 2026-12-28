using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NoteRibbonInsertionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Insert_opens_the_new_note_without_a_prompt(bool footnote)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Body"));
            document.Footnotes[7] = new Footnote(7, "Existing footnote");
            document.Endnotes[11] = new Endnote(11, "Existing endnote");
            var editor = new DocumentView();
            editor.LoadDocument(document);
            editor.Measure(new Size(900, 1200));

            IEnumerable<int> NoteIds() => footnote ? document.Footnotes.Keys : document.Endnotes.Keys;
            var originalIds = NoteIds().ToHashSet();
            (bool Footnote, int Id)? opened = null;
            var inserted = MainWindow.TryInsertNoteForPaneEditing(editor, footnote,
                (kind, id) => opened = (kind, id));

            Assert.True(inserted);
            Assert.NotNull(opened);
            Assert.Equal(footnote, opened.Value.Footnote);
            var ids = NoteIds();
            Assert.Equal(opened.Value.Id, Assert.Single(ids, id => !originalIds.Contains(id)));
            Assert.All(originalIds, id => Assert.Contains(id, ids));
        }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Protected_document_does_not_open_a_note_pane(bool footnote)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            var editor = new DocumentView();
            editor.LoadDocument(document);
            editor.SetProtection(ProtectionMode.ReadOnly);
            var opened = false;

            Assert.False(MainWindow.TryInsertNoteForPaneEditing(editor, footnote, (_, _) => opened = true));
            Assert.False(opened);
            Assert.Empty(document.Footnotes);
            Assert.Empty(document.Endnotes);
        }));
    }
}
