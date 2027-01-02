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
    [InlineData(true, 2, true)]
    [InlineData(false, 1, true)]
    [InlineData(true, 4, false)]
    [InlineData(false, 3, false)]
    public async Task Deletion_maps_displayed_field_boundaries_to_cached_model_offsets(
        bool backward, int displayOffset, bool left)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs[0].Text = "ab";
            paragraph.Runs[1].Text = "cached-source"; // PAGE displays "1".
            paragraph.Runs[2].Text = "cd";
            view.LoadDocument(document);
            view.MoveCaretToBlock(0, displayOffset);

            if (backward) view.Backspace();
            else view.DeleteForwardForTest();
            Assert.Equal(left ? "acached-sourcecd" : "abcached-sourced", paragraph.PlainText);
            Assert.Equal("cached-source", Assert.Single(paragraph.Runs,
                run => run.FieldKind == RunFieldKind.PageNumber).Text);

            // The next deletion must use the restored display caret, even
            // when the field's cache is much longer than its visible result.
            if (left) view.Backspace();
            else view.DeleteForwardForTest();
            Assert.Equal(left ? "cached-sourcecd" : "abcached-source", paragraph.PlainText);
            view.Undo();
            view.Undo();
            Assert.Equal("abcached-sourcecd", paragraph.PlainText);
            view.Redo();
            view.Redo();
            Assert.Equal(left ? "cached-sourcecd" : "abcached-source", paragraph.PlainText);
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

    [Theory]
    [InlineData(true, 2, "b")]
    [InlineData(false, 3, "c")]
    public async Task Tracked_deletion_maps_display_offsets_without_marking_the_field(
        bool backward, int displayOffset, string deleted)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs[0].Text = "ab";
            paragraph.Runs[1].Text = "cached-source";
            paragraph.Runs[2].Text = "cd";
            view.LoadDocument(document);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.MoveCaretToBlock(0, displayOffset);
            if (backward) view.Backspace();
            else view.DeleteForwardForTest();

            Assert.Equal(deleted, Assert.Single(paragraph.Runs,
                run => run.Revision == RevisionKind.Deleted).Text);
            var field = Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.PageNumber);
            Assert.Equal("cached-source", field.Text);
            Assert.Equal(RevisionKind.None, field.Revision);
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.RejectAllRevisions());
            Assert.Equal("abcached-sourcecd", paragraph.PlainText);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_final_comment_anchor_restores_metadata_with_history(bool trackOwnInsertion)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs[0].CommentId = 7;
            document.Comments[7] = new Comment(7, "comment", "Author");
            if (trackOwnInsertion)
            {
                view.SetProtection(ProtectionMode.TrackChangesOnly);
                paragraph.Runs[0].Revision = RevisionKind.Inserted;
                paragraph.Runs[0].RevisionAuthor = view.RevisionAuthor;
            }
            view.MoveCaretToBlock(0, 1);
            view.Backspace();
            Assert.False(document.Comments.ContainsKey(7));
            Assert.Equal("1B", paragraph.PlainText);
            view.Undo();
            Assert.Equal("comment", document.Comments[7].Content.Single().PlainText);
            Assert.Equal(7, paragraph.Runs[0].CommentId);
            view.Redo();
            Assert.False(document.Comments.ContainsKey(7));
            Assert.Equal("1B", paragraph.PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_before_field_preserves_boundary_affinity_and_unrelated_runs(bool trackOwnInsertion)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs[1].Text = "cached-source";
            var tail = paragraph.Runs[2];
            tail.PositionalTab = new PositionalTab(PositionalTabAlignment.Right, PositionalTabRelativeTo.Margin);
            tail.NestedRevision = new NestedRevisionInfo(RevisionKind.Inserted, "Other", null);
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 1, "field"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.End, 2));
            paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.Start, 1, []));
            paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.End, 2, []));
            if (trackOwnInsertion)
            {
                view.SetProtection(ProtectionMode.TrackChangesOnly);
                paragraph.Runs[0].Revision = RevisionKind.Inserted;
                paragraph.Runs[0].RevisionAuthor = view.RevisionAuthor;
            }
            view.MoveCaretToBlock(0, 1);
            view.Backspace();

            void CheckField(int index)
            {
                var field = Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.PageNumber);
                Assert.Same(field, paragraph.Runs[index]);
                Assert.Equal("cached-source", field.Text);
                Assert.Equal(index, paragraph.BookmarkBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.BookmarkBoundaries[1].RunIndex);
                Assert.Equal(index, paragraph.PermissionBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.PermissionBoundaries[1].RunIndex);
                Assert.Same(tail, paragraph.Runs[index + 1]);
                Assert.NotNull(tail.PositionalTab);
                Assert.NotNull(tail.NestedRevision);
            }
            CheckField(0);
            view.Undo();
            CheckField(1);
            view.Redo();
            CheckField(0);
        }));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Adjacent_deletion_preserves_unsupported_revision_authorship(bool backward, bool nested)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (document, view) = CreateDocument();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            var literal = paragraph.Runs[backward ? 0 : 2];
            if (nested)
                literal.NestedRevision = new NestedRevisionInfo(RevisionKind.Deleted, "Earlier reviewer", null);
            else
            {
                view.ToggleTrackChanges();
                literal.Revision = RevisionKind.Inserted;
                literal.RevisionAuthor = "Other reviewer";
            }
            view.MoveCaretToBlock(0, backward ? 1 : 2);
            if (backward) view.Backspace();
            else view.DeleteForwardForTest();
            Assert.Equal("A1B", paragraph.PlainText);
            Assert.Same(literal, paragraph.Runs[backward ? 0 : 2]);
            Assert.Equal(nested ? RevisionKind.None : RevisionKind.Inserted, literal.Revision);
            Assert.Equal(nested ? null : "Other reviewer", literal.RevisionAuthor);
            Assert.Equal(nested ? "Earlier reviewer" : null, literal.NestedRevision?.Author);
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
