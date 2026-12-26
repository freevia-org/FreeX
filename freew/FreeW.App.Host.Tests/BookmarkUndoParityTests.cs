using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class BookmarkUndoParityTests
{
    [StaFact]
    public void SetAndRemoveBookmark_AreUndoableAndPreserveSiblingNames()
    {
        var paragraph = new Paragraph("Target");
        paragraph.BookmarkNames.AddRange(["old", "sibling"]);
        var document = new TextDocument();
        document.Blocks.Add(paragraph);
        var editor = new DocumentView();
        editor.LoadModel(document);
        editor.CaretPosition = editor.Document.Blocks.OfType<WpfParagraph>().Single().ContentStart;

        editor.SetBookmarkAtCaret("replacement");
        CurrentNames(editor).Should().Equal("old", "sibling", "replacement");
        editor.BookmarkNames().Should().Equal("old", "sibling", "replacement");
        editor.Undo();
        CurrentNames(editor).Should().Equal("old", "sibling");
        editor.Redo();
        CurrentNames(editor).Should().Equal("old", "sibling", "replacement");

        editor.RemoveBookmark("sibling");
        CurrentNames(editor).Should().Equal("old", "replacement");
        editor.Undo();
        CurrentNames(editor).Should().Equal("old", "sibling", "replacement");
        editor.Redo();
        CurrentNames(editor).Should().Equal("old", "replacement");
    }

    [StaFact]
    public void GoToBookmark_PlacesCaretAtTheAuthoredBoundary()
    {
        var paragraph = new Paragraph("Prefix");
        paragraph.Runs.Add(new Run("Target"));
        paragraph.BookmarkNames.Add("Mark");
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "Mark"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, 2));
        var document = new TextDocument();
        document.Blocks.Add(paragraph);
        var editor = new DocumentView();
        editor.LoadModel(document);

        editor.GoToBookmark("Mark").Should().BeTrue();
        editor.BodyTextRangeForTest().Should().Be(new DocumentTextRange(
            new DocumentTextPosition(0, 6), new DocumentTextPosition(0, 6)));
    }

    // Confirmed HIGH finding: Insert Bookmark allowed a duplicate name. SetBookmarkAtCaret must reject a
    // name already used by a different paragraph (Word's unique-name rule), leaving the original target
    // untouched, instead of silently creating a second bookmark instance sharing that name.
    [StaFact]
    public void SetBookmarkAtCaret_RejectsADuplicateNameAndLeavesTheOriginalTargetInPlace()
    {
        var first = new Paragraph("First");
        first.BookmarkNames.Add("Shared");
        var second = new Paragraph("Second");
        var document = new TextDocument();
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var editor = new DocumentView();
        editor.LoadModel(document);
        editor.CaretPosition = editor.Document.Blocks.OfType<WpfParagraph>().ElementAt(1).ContentStart;

        editor.SetBookmarkAtCaret("Shared").Should().Be(BookmarkInsertOutcome.DuplicateName);

        editor.Model.Blocks.OfType<Paragraph>().ElementAt(0).BookmarkNames.Should().Equal("Shared");
        editor.Model.Blocks.OfType<Paragraph>().ElementAt(1).BookmarkNames.Should().BeEmpty();
    }

    private static IReadOnlyList<string> CurrentNames(DocumentView editor) =>
        editor.Model.Blocks.OfType<Paragraph>().Single().BookmarkNames;
}
