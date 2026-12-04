using System.Text.Json;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ParagraphFormattingMetadataTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ParagraphFormattingPreservesMixedBodyInlineContent(bool endnote) => Session.Dispatch(() =>
    {
        var document = Document(endnote);
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Runs.Add(Run.PageNumberField());
        paragraph.Runs.Add(new Run(string.Empty)
        {
            Image = new InlineImage(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="), 6, 6),
        });
        paragraph.Runs.Add(new Run("controlled")
        {
            Control = new(ContentControlKind.PlainText, LockMode: ContentControlLockMode.ControlLocked),
        });
        using var editor = new DocumentView();
        editor.LoadDocument(document);
        // Loading parks the caret in the first plain-text paragraph, which is the unrelated
        // second block here. Select the intended rich paragraph through the public Find route.
        editor.FindNext("RICH_BODY_TARGET").Should().BeTrue();
        editor.SelectedText.Should().Be("RICH_BODY_TARGET");
        // The probe resolves TabStops into a new list; compare formatting values, not list identity.
        editor.GetCaretFormatting().Paragraph.Should().BeEquivalentTo(
            paragraph.Formatting, options => options.WithStrictOrdering());

        VerifyFormattingAndHistory(editor, editor, document, () => (Paragraph)document.Blocks[0]);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ParagraphFormattingPreservesLiveNoteMarkerAndOwnerHistory(bool endnote) => Session.Dispatch(() =>
    {
        var document = Document(endnote);
        using var owner = new DocumentView();
        owner.LoadDocument(document);
        var pane = new NotesPane(owner);
        DocumentView? noteEditor = null;
        try
        {
            pane.ShowAndSelect(!endnote, 47);
            noteEditor = pane.GetLogicalDescendants().OfType<DocumentView>().Single();
            noteEditor.Document.Should().NotBeSameAs(document);
            Paragraph Target() => (endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content).Single();
            Target().Runs[0].NoteReferenceMark.Should().Be(endnote
                ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
            Target().Runs[0].Text.Should().BeEmpty();

            VerifyFormattingAndHistory(noteEditor, owner, document, Target);
            JsonSerializer.Serialize(((Paragraph)noteEditor.Document.Blocks[0]).Runs)
                .Should().Be(JsonSerializer.Serialize(Target().Runs));
        }
        finally
        {
            if (pane.IsVisible) pane.Toggle();
            noteEditor?.Dispose();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LockedParagraphRefusesTheWholeParagraphFormattingSelection(bool blockLock) => Session.Dispatch(() =>
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first"));
        var locked = new Paragraph("locked");
        if (blockLock)
            locked.BlockContentControl = new(BlockContentControlKind.RichText,
                LockMode: ContentControlLockMode.ContentLocked);
        else
            locked.Runs[0].Control = new(ContentControlKind.RichText,
                LockMode: ContentControlLockMode.ControlAndContentLocked);
        document.Blocks.Add(locked);
        document.Blocks.Add(new Paragraph("last"));
        using var editor = new DocumentView();
        editor.LoadDocument(document);
        editor.SelectAllText();
        editor.SelectedText.Should().Contain("first").And.Contain("locked").And.Contain("last");
        var before = Snapshot(document);

        editor.CanFormatParagraphSelection.Should().BeFalse();
        editor.SetAlignment(TextAlignment.Center);
        editor.IncreaseIndent();
        editor.SetSpaceAfter(12);

        Snapshot(document).Should().Be(before);
        editor.CanUndo.Should().BeFalse();
        editor.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    private static void VerifyFormattingAndHistory(DocumentView editor, DocumentView owner,
        TextDocument document, Func<Paragraph> target)
    {
        editor.CanFormatParagraphSelection.Should().BeTrue();
        owner.CanUndo.Should().BeFalse();
        var original = Snapshot(document);
        var rawPayload = Snapshot(document, target());
        var formatting = target().Formatting;
        var aligned = formatting with { Alignment = TextAlignment.Center, AlignmentIsSet = true };

        editor.SetAlignment(TextAlignment.Center);
        target().Formatting.Should().Be(aligned);
        Snapshot(document, target()).Should().Be(rawPayload);
        var afterAlignment = Snapshot(document);
        editor.SetIndents(leftPt: 0, rightPt: 12, firstLinePt: -9);
        target().Formatting.Should().Be(aligned with
        {
            IndentLeftPt = 0, IndentLeftIsSet = true,
            IndentRightPt = 12, IndentRightIsSet = true,
            FirstLineIndentPt = -9, FirstLineIndentIsSet = true,
        });
        Snapshot(document, target()).Should().Be(rawPayload);
        var afterIndent = Snapshot(document);

        owner.Undo(); Snapshot(document).Should().Be(afterAlignment);
        owner.Undo(); Snapshot(document).Should().Be(original);
        owner.CanUndo.Should().BeFalse();
        owner.Redo(); Snapshot(document).Should().Be(afterAlignment);
        owner.Redo(); Snapshot(document).Should().Be(afterIndent);
        owner.CanRedo.Should().BeFalse();
    }

    private static TextDocument Document(bool endnote)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles.Add("LiteralStyle", new DocumentStyle
        { Id = "LiteralStyle", Name = "Literal", Type = StyleType.Character });
        var paragraph = new Paragraph
        {
            StyleId = "Normal",
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = 18, IndentLeftIsSet = true },
        };
        paragraph.Runs.Add(new Run("RICH_BODY_TARGET", RunFormatting.Default with { Bold = true }) { StyleId = "LiteralStyle" });
        paragraph.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47));
        document.Blocks.Add(paragraph);
        document.Blocks.Add(new Paragraph("unrelated body"));
        var note = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = 24, IndentLeftIsSet = true },
            MarkFormatting = RunFormatting.Default with { FontSizePt = 15 },
        };
        note.Runs.Add(new Run(string.Empty, RunFormatting.Default with { Bold = true, FontSizePt = 7 })
        { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote, StyleId = "LiteralStyle" });
        note.Runs.Add(new Run("note target", RunFormatting.Default with { Italic = true }) { StyleId = "LiteralStyle" });
        if (endnote) document.Endnotes.Add(47, new Endnote(47) { Content = { note } });
        else document.Footnotes.Add(47, new Footnote(47) { Content = { note } });
        return document;
    }

    private static string Snapshot(TextDocument document, Paragraph? omitFormattingFor = null)
    {
        object ParagraphData(Paragraph paragraph) => new
        {
            Formatting = ReferenceEquals(paragraph, omitFormattingFor) ? null : paragraph.Formatting,
            paragraph.StyleId, paragraph.MarkFormatting, paragraph.BookmarkNames, paragraph.BookmarkBoundaries,
            paragraph.BlockContentControl, paragraph.BlockCustomXml, paragraph.ParagraphFormatRevision,
            paragraph.PreservedNumbering, paragraph.Runs,
        };
        return JsonSerializer.Serialize(new
        {
            body = document.Blocks.OfType<Paragraph>().Select(ParagraphData).ToArray(),
            footnotes = document.Footnotes.Select(item => new
            { item.Key, paragraphs = item.Value.Content.Select(ParagraphData).ToArray() }).ToArray(),
            endnotes = document.Endnotes.Select(item => new
            { item.Key, paragraphs = item.Value.Content.Select(ParagraphData).ToArray() }).ToArray(),
            document.Styles, document.Page,
        });
    }
}
