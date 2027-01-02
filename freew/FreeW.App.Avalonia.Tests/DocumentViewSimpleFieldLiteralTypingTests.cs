using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSimpleFieldLiteralTypingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TypingInsideLiteralPreservesFieldBoundariesAndHistory(bool after, bool tracked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            if (tracked)
                view.ToggleTrackChanges();
            var offset = after ? 7 : 2; // "left" + displayed PAGE (one character) + "ri"
            view.MoveCaretToBlock(0, offset);
            view.InsertText("XY");

            void Check(bool inserted)
            {
                var runs = paragraph.Runs;
                var index = runs.FindIndex(run => run.FieldKind == RunFieldKind.PageNumber);
                Assert.True(index >= 0);
                Assert.Same(field, runs[index]);
                Assert.Equal("cached-source", field.Text);
                Assert.Equal(index, paragraph.BookmarkBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.BookmarkBoundaries[1].RunIndex);
                Assert.Equal(index, paragraph.PermissionBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.PermissionBoundaries[1].RunIndex);
                Assert.Equal(inserted
                    ? after ? "leftcached-sourceriXYght" : "leXYftcached-sourceright"
                    : "leftcached-sourceright", paragraph.PlainText);
                if (inserted)
                {
                    var typed = Assert.Single(runs, run => run.Text == "XY");
                    Assert.Equal(after, typed.Formatting.Italic);
                    Assert.Equal(!after, typed.Formatting.Bold);
                    Assert.Equal(tracked ? RevisionKind.Inserted : RevisionKind.None, typed.Revision);
                    if (tracked)
                        Assert.Equal(view.RevisionAuthor, typed.RevisionAuthor);
                }
            }

            Check(true);
            Assert.Equal((0, offset + 2), view.CaretPositionForTest);
            view.Undo();
            Check(false);
            view.Redo();
            Check(true);
        }));
    }

    [Fact]
    public async Task ProtectedAndForeignTrackedLiteralAreNotModified()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            view.SetProtection(ProtectionMode.ReadOnly);
            view.MoveCaretToBlock(0, 2);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Same(field, paragraph.Runs[1]);
            Assert.False(view.CanUndo);

            (view, paragraph, field) = Create();
            view.ToggleTrackChanges();
            paragraph.Runs[2].Revision = RevisionKind.Inserted;
            paragraph.Runs[2].RevisionAuthor = "Other reviewer";
            view.MoveCaretToBlock(0, 7);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Equal("Other reviewer", paragraph.Runs[2].RevisionAuthor);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task TypingInsideDisplayedFieldDoesNotSplitIt()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            field.FieldLocked = true; // Locked fields display their full cached result.
            view.MoveCaretToBlock(0, 7);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Same(field, paragraph.Runs[1]);
            Assert.False(view.CanUndo);
        }));
    }

    private static (DocumentView View, Paragraph Paragraph, Run Field) Create()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("left", new RunFormatting { Bold = true }));
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new Run("right", new RunFormatting { Italic = true }));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 1, "field"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.End, 2));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.Start, 1, []));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.End, 2, []));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 3000));
        return (view, paragraph, field);
    }
}
