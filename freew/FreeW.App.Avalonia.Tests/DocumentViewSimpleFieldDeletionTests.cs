using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSimpleFieldDeletionTests
{
    [Theory]
    [InlineData(true, 1, "1B")]
    [InlineData(false, 0, "1B")]
    [InlineData(true, 3, "A1")]
    [InlineData(false, 2, "A1")]
    public async Task Delete_literal_next_to_field_preserves_field_and_history(bool backward, int offset, string expected)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            view.MoveCaretToBlock(0, offset);
            if (backward) view.Backspace();
            else view.DeleteForwardForTest();

            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            Assert.Equal(expected, paragraph.PlainText);
            Assert.Equal("1", Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.PageNumber).Text);
            using var stream = new System.IO.MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            Assert.Equal("1", Assert.Single(Assert.IsType<Paragraph>(reopened.Blocks[0]).Runs,
                run => run.FieldKind == RunFieldKind.PageNumber).Text);

            view.Undo();
            Assert.Equal("A1B", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            view.Redo();
            Assert.Equal(expected, Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            Assert.Single(Assert.IsType<Paragraph>(document.Blocks[0]).Runs,
                run => run.FieldKind == RunFieldKind.PageNumber);
        }));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task Tracked_literal_deletion_preserves_field_and_rejects_cleanly(bool backward, int offset)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.MoveCaretToBlock(0, offset);
            if (backward) view.Backspace();
            else view.DeleteForwardForTest();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            Assert.Equal("A1B", paragraph.PlainText);
            Assert.Equal(RevisionKind.Deleted, Assert.Single(paragraph.Runs,
                run => run.Revision == RevisionKind.Deleted).Revision);
            Assert.Equal(RevisionKind.None, Assert.Single(paragraph.Runs,
                run => run.FieldKind == RunFieldKind.PageNumber).Revision);
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.RejectAllRevisions());
            Assert.Equal("A1B", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
        }));
    }

    [Fact]
    public async Task Read_only_and_field_contents_are_not_deleted()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            view.MoveCaretToBlock(0, 1);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.Backspace();
            Assert.Equal("A1B", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            view.SetProtection(ProtectionMode.None);
            view.MoveCaretToBlock(0, 1);
            view.DeleteForwardForTest();
            Assert.Equal("A1B", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    private static (TextDocument Document, DocumentView View) CreateDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("A"));
        paragraph.Runs.Add(new Run("1") { FieldKind = RunFieldKind.PageNumber });
        paragraph.Runs.Add(new Run("B"));
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 3000));
        return (document, view);
    }
}
