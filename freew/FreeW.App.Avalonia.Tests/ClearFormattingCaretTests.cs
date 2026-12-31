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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CharacterStyleOnlyIsClearedAndRestored(bool selected, bool track)
    {
        var (document, view, paragraph) = CreateView();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run("abcd") { StyleId = "Emphasis" });
        paragraph.Runs.Add(new Run("ef") { StyleId = "Strong" });
        if (track)
        {
            view.RevisionAuthor = "Reviewer";
            view.ToggleTrackChanges();
        }
        if (selected) view.SetSelectionRangePublic(0, 3, 0, 1);
        else view.MoveCaretToBlockForTest(0, 2);

        view.ClearFormatting();

        var cleared = Assert.Single(paragraph.Runs, r => r.Text == (selected ? "bc" : "abcd"));
        Assert.Null(cleared.StyleId);
        if (selected)
        {
            Assert.Equal("Emphasis", paragraph.Runs[0].StyleId);
            Assert.Equal("Strong", paragraph.Runs[^1].StyleId);
        }
        else Assert.Null(paragraph.Runs[1].StyleId);
        if (track)
        {
            Assert.Equal("Emphasis", cleared.FormatRevision?.PreviousStyleId);
            Assert.True(cleared.FormatRevision?.HasPreviousStyleId);
        }
        view.Undo();
        Assert.Equal("Emphasis", paragraph.Runs[0].StyleId);
        Assert.Equal("Strong", paragraph.Runs[1].StyleId);
        view.Redo();
        if (track)
        {
            TrackChanges.RejectAll(document);
            Assert.Equal("Emphasis", paragraph.Runs[0].StyleId);
            Assert.Equal("Strong", paragraph.Runs[^1].StyleId);
            if (selected) Assert.Equal("Emphasis", cleared.StyleId);
        }
    }

    [Fact]
    public void AlreadyUnstyledCaretDoesNotAddHistory()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("plain"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.MoveCaretToBlockForTest(0, 1);
        view.ClearFormatting();
        Assert.False(view.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClearingStyleOnExistingRevisionPreservesOriginalSnapshot(bool selected)
    {
        var (document, view, paragraph) = CreateView();
        paragraph.Runs.Clear();
        var originalFormat = RunFormatting.Default with { Bold = true };
        var originalRevision = new FormatRevision(originalFormat, "Original reviewer", "2026-01-01T00:00:00Z");
        paragraph.Runs.Add(new Run("abcd")
        {
            StyleId = "Strong",
            FormatRevision = originalRevision
        });
        if (selected) view.SetSelectionRangePublic(0, 3, 0, 1);
        else view.MoveCaretToBlockForTest(0, 2);

        view.ClearFormatting();
        var changed = Assert.Single(paragraph.Runs, r => r.Text == (selected ? "bc" : "abcd"));
        Assert.Null(changed.StyleId);
        Assert.Equal("Strong", changed.FormatRevision?.PreviousStyleId);
        Assert.True(changed.FormatRevision?.HasPreviousStyleId);
        Assert.Equal(originalFormat, changed.FormatRevision?.PreviousFormatting);
        Assert.Equal(originalRevision.Author, changed.FormatRevision?.Author);
        Assert.Equal(originalRevision.DateXml, changed.FormatRevision?.DateXml);

        view.Undo();
        var restored = Assert.Single(paragraph.Runs);
        Assert.Equal("Strong", restored.StyleId);
        Assert.Equal(originalRevision, restored.FormatRevision);
        view.Redo();

        using var stream = new System.IO.MemoryStream();
        FreeW.Core.IO.DocxWriter.Write(document, stream);
        stream.Position = 0;
        var reloaded = FreeW.Core.IO.DocxReader.Read(stream);
        TrackChanges.RejectAll(reloaded);
        var rejected = Assert.Single(reloaded.Paragraphs.First().Runs, r => r.Text == (selected ? "bc" : "abcd"));
        Assert.Equal("Strong", rejected.StyleId);
        Assert.Equal(originalFormat, rejected.Formatting);
        Assert.Null(rejected.FormatRevision);
    }

    [Fact]
    public void ClearingStyleKeepsAlreadyCapturedPreviousStyle()
    {
        var (_, view, paragraph) = CreateView();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run("abcd")
        {
            StyleId = "Strong",
            FormatRevision = new FormatRevision(RunFormatting.Default, "Reviewer", null)
            { PreviousStyleId = "Emphasis", HasPreviousStyleId = true }
        });
        view.MoveCaretToBlockForTest(0, 2);
        view.ClearFormatting();
        Assert.Equal("Emphasis", paragraph.Runs[0].FormatRevision?.PreviousStyleId);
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
