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
            view.SetBodySelectionForTest(0, mode != 2 ? 3 : 2, 0, mode != 2 ? 5 : 7);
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

    [Fact]
    public async Task Update_locked_field_can_be_deleted_and_restored()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, view, paragraph, field) = Create();
            field.FieldLocked = true;
            view.MoveCaretToBlock(0, 2);
            view.DeleteForwardForTest();
            Assert.DoesNotContain(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title);
            view.Undo();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            Assert.True(field.FieldLocked);
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Literal_selection_preserves_field_cache_and_history(bool after, bool tracked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view, paragraph, field) = Create();
            if (tracked) view.ToggleTrackChanges();
            view.SetBodySelectionForTest(0, after ? 7 : 0, 0, after ? 9 : 2);
            view.DeleteForwardForTest();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
            Assert.Equal("cached-source", field.Text);
            if (tracked)
                Assert.Equal(after ? "cd" : "ab", Assert.Single(paragraph.Runs, run => run.Revision == RevisionKind.Deleted).Text);
            else
                Assert.Equal(after ? "abcached-source" : "cached-sourcecd", paragraph.PlainText);
            using var stream = new System.IO.MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            Assert.Single(Assert.IsType<Paragraph>(DocxReader.Read(stream).Blocks[0]).Runs,
                run => run.FieldKind == RunFieldKind.Title);
            view.Undo();
            Assert.Equal("abcached-sourcecd", paragraph.PlainText);
            view.Redo();
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.Title));
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Other_authors_pending_insertion_is_preserved_when_nested_review_is_unsupported(bool selectLiteral)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, view, paragraph, field) = Create();
            view.ToggleTrackChanges();
            var target = selectLiteral ? paragraph.Runs[0] : field;
            target.Revision = RevisionKind.Inserted;
            target.RevisionAuthor = "Other reviewer";
            if (selectLiteral)
                view.SetBodySelectionForTest(0, 0, 0, 2);
            else
                view.MoveCaretToBlock(0, 2);
            view.DeleteForwardForTest();
            Assert.Equal(RevisionKind.Inserted, target.Revision);
            Assert.Equal("Other reviewer", target.RevisionAuthor);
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
