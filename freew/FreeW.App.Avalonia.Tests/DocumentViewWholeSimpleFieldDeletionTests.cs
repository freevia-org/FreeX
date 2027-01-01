using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewWholeSimpleFieldDeletionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Whole_displayed_field_is_deleted_atomically_with_history(int gesture)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view, paragraph, field) = Create();
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 1, "field"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.End, 2));
            field.CommentId = 4;
            document.Comments[4] = new Comment(4, "comment", "Author");
            switch (gesture)
            {
                case 0:
                    view.MoveCaretToBlock(0, 7);
                    view.Backspace();
                    break;
                case 1:
                    view.MoveCaretToBlock(0, 2);
                    view.DeleteForwardForTest();
                    break;
                case 2:
                    view.SetBodySelectionForTest(0, 2, 0, 7);
                    view.DeleteForwardForTest();
                    break;
                default:
                    view.SetBodySelectionForTest(0, 7, 0, 2);
                    view.Backspace();
                    break;
            }
            Assert.Equal("abcd", paragraph.PlainText);
            Assert.DoesNotContain(paragraph.Runs, run => run.FieldKind != RunFieldKind.None);
            Assert.False(document.Comments.ContainsKey(4));
            Assert.All(paragraph.BookmarkBoundaries, mark => Assert.Equal(1, mark.RunIndex));
            Assert.Equal((0, 2), view.CaretPositionForTest);
            view.Undo();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            Assert.Equal("cached-source", field.Text);
            Assert.Equal("comment", document.Comments[4].Content.Single().PlainText);
            Assert.Equal(2, paragraph.BookmarkBoundaries[1].RunIndex);
            using var stream = new System.IO.MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            Assert.Single(Assert.IsType<Paragraph>(reopened.Blocks[0]).Runs, run => run.FieldKind == RunFieldKind.Title);
            view.Redo();
            Assert.Equal("abcd", paragraph.PlainText);
            Assert.False(document.Comments.ContainsKey(4));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_field_deletion_preserves_or_removes_own_insertion(bool ownInsertion)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, view, paragraph, field) = Create();
            view.ToggleTrackChanges();
            if (ownInsertion)
            {
                field.Revision = RevisionKind.Inserted;
                field.RevisionAuthor = view.RevisionAuthor;
            }
            view.MoveCaretToBlock(0, 2);
            view.DeleteForwardForTest();
            if (ownInsertion)
                Assert.DoesNotContain(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title);
            else
            {
                var deleted = Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title);
                Assert.Equal("cached-source", deleted.Text);
                Assert.Equal(RevisionKind.Deleted, deleted.Revision);
            }
            view.Undo();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            view.Redo();
            if (ownInsertion)
                Assert.DoesNotContain(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title);
            else
                Assert.Equal(RevisionKind.Deleted, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title).Revision);
        }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Partial_locked_and_code_selections_do_not_flatten_fields(int mode)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, view, paragraph, field) = Create();
            if (mode == 1) field.FieldLocked = true;
            if (mode == 2) field.FieldCodeVisible = true;
            view.SetBodySelectionForTest(0, mode == 0 ? 3 : 2, 0, mode == 0 ? 5 : 7);
            view.DeleteForwardForTest();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            Assert.Equal("abcached-sourcecd", paragraph.PlainText);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Read_only_prevents_whole_field_deletion()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, view, paragraph, field) = Create();
            view.SetProtection(ProtectionMode.ReadOnly);
            view.MoveCaretToBlock(0, 2);
            view.DeleteForwardForTest();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            Assert.False(view.CanUndo);
        }));
    }

    private static (TextDocument Document, DocumentView View, Paragraph Paragraph, Run Field) Create()
    {
        var document = TextDocument.CreateEmpty();
        document.Properties.Title = "Shown";
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        var field = new Run("cached-source") { FieldKind = RunFieldKind.Title };
        paragraph.Runs.Add(new Run("ab"));
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new Run("cd"));
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (document, view, paragraph, field);
    }
}
