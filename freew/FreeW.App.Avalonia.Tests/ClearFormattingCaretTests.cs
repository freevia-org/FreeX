using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ClearFormattingCaretTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CollapsedBodyCaretClearsOnlyItsParagraphAndUndoesWithMetadata(bool track)
    {
        var (document, view, paragraph) = CreateView();
        var original = paragraph.Runs.Select(run => run.Formatting).ToArray();
        var other = ((Paragraph)document.Blocks[1]).Runs[0].Formatting;
        if (track)
        {
            view.RevisionAuthor = "Reviewer";
            view.ToggleTrackChanges();
        }
        view.MoveCaretToBlockForTest(0, 2);

        view.ClearFormatting();

        Assert.All(paragraph.Runs, run => Assert.Equal(RunFormatting.Default, run.Formatting));
        Assert.Equal("https://example.test", paragraph.Runs[0].HyperlinkUrl);
        Assert.Equal(other, ((Paragraph)document.Blocks[1]).Runs[0].Formatting);
        if (track)
        {
            Assert.All(paragraph.Runs, run => Assert.Equal("Reviewer", run.FormatRevision?.Author));
            Assert.Equal(original, paragraph.Runs.Select(run => run.FormatRevision!.PreviousFormatting));
        }
        else Assert.All(paragraph.Runs, run => Assert.Null(run.FormatRevision));

        view.Undo();
        Assert.Equal(original, paragraph.Runs.Select(run => run.Formatting));
        Assert.All(paragraph.Runs, run => Assert.Null(run.FormatRevision));
        Assert.False(view.CanUndo);
        view.Redo();
        Assert.All(paragraph.Runs, run => Assert.Equal(RunFormatting.Default, run.Formatting));
    }

    [Fact]
    public void SelectedRangeStillClearsOnlySelectedCharacters()
    {
        var (_, view, paragraph) = CreateView();
        var original = paragraph.Runs[0].Formatting;
        view.SetSelectionRangePublic(0, 3, 0, 1);
        view.ClearFormatting();
        Assert.Contains(paragraph.Runs, run => run.Text == "ol" && run.Formatting == RunFormatting.Default);
        Assert.Contains(paragraph.Runs, run => run.Text == "B" && run.Formatting == original);
        view.Undo();
        Assert.Equal("Bold italic", paragraph.PlainText);
        Assert.Equal(original, paragraph.Runs[0].Formatting);
    }

    [Fact]
    public void LockedCaretAndAlreadyClearParagraphDoNotCreateHistory()
    {
        var (document, view, paragraph) = CreateView();
        var original = paragraph.Runs[0].Formatting;
        view.MoveCaretToBlockForTest(0, 2);
        view.SetProtection(ProtectionMode.ReadOnly);
        view.ClearFormatting();
        Assert.Equal(original, paragraph.Runs[0].Formatting);
        Assert.False(view.CanUndo);

        var clear = new TextDocument();
        clear.Blocks.Add(new Paragraph("plain"));
        view.LoadDocument(clear);
        view.MoveCaretToBlockForTest(0, 1);
        view.ClearFormatting();
        Assert.False(view.CanUndo);
    }

    private static (TextDocument Document, DocumentView View, Paragraph Paragraph) CreateView()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Bold ", RunFormatting.Default with { Bold = true, ColorHex = "#C00000" })
        {
            HyperlinkUrl = "https://example.test"
        });
        paragraph.Runs.Add(new Run("italic", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(paragraph);
        var other = new Paragraph();
        other.Runs.Add(new Run("other", RunFormatting.Default with { Bold = true }));
        document.Blocks.Add(other);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (document, view, paragraph);
    }
}
