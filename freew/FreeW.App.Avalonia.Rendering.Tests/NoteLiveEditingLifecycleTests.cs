using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Future live-note contract, intentionally distinct from the existing staged Apply controls.
/// DOCX serialization below is an owner-model persistence projection, not a file-save/autosave claim.
/// </summary>
public sealed class NoteLiveEditingLifecycleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TrackedNoteTypingChangesTheCanonicalNoteAndKeepsTheReferenceMark(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); fixture.Document.TrackRevisions = true; Load(window, fixture.Document);
        window.Editor.RevisionAuthor = "Review User";
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        draft.TrackChangesEnabled.Should().BeTrue();
        draft.InsertText("TRACKED_NOTE"); Pump();

        var paragraph = Content(window.Editor.Document, endnote, 47);
        paragraph.PlainText.Should().Be("TRACKED_NOTE", "typing into a focused note must work while Track Changes is enabled");
        AssertMarker(paragraph, fixture);
        paragraph.Runs[0].Revision.Should().Be(RevisionKind.None);
        var insertion = paragraph.Runs.Single(run => run.Text == "TRACKED_NOTE");
        insertion.Revision.Should().Be(RevisionKind.Inserted);
        insertion.RevisionAuthor.Should().Be("Review User");
        insertion.RevisionDateXml.Should().NotBeNullOrWhiteSpace();
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        window.Editor.CanUndo.Should().BeTrue();
        draft.FindNext("TRACKED_NOTE").Should().BeTrue(); draft.SelectedText.Should().Be("TRACKED_NOTE");
        draft.Backspace(); Pump();
        Content(window.Editor.Document, endnote, 47).PlainText.Should().BeEmpty();
        Content(window.Editor.Document, endnote, 47).Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        window.Editor.Undo(); Pump(); Content(window.Editor.Document, endnote, 47).Runs.Should().Contain(insertion);
        window.Editor.Undo(); Pump(); Content(window.Editor.Document, endnote, 47).PlainText.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TrackedNoteUsesAuthorChangesMadeAfterTheNoteOpened(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); fixture.Document.TrackRevisions = true; Load(window, fixture.Document);
        window.Editor.RevisionAuthor = "First Reviewer";
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        draft.RevisionAuthor.Should().Be("First Reviewer");

        window.Editor.RevisionAuthor = "Second Reviewer";
        draft.RevisionAuthor.Should().Be("Second Reviewer", "the open note reads subsequent author settings from shared data");
        draft.InsertText("CURRENT_AUTHOR"); Pump();
        var paragraph = Content(window.Editor.Document, endnote, 47);
        var insertion = paragraph.Runs.Single(run => run.Text == "CURRENT_AUTHOR");
        insertion.Revision.Should().Be(RevisionKind.Inserted);
        insertion.RevisionAuthor.Should().Be("Second Reviewer");
        AssertMarker(paragraph, fixture);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        window.Editor.RevisionAuthor = "Later Reviewer";
        window.Editor.Undo(); Pump(); paragraph.PlainText.Should().BeEmpty();
        window.Editor.Redo(); Pump();
        paragraph.Runs.Single(run => run.Text == "CURRENT_AUTHOR").RevisionAuthor.Should().Be("Second Reviewer");
        Content(ReopenOwner(window.Editor.Document), endnote, 47).Runs
            .Single(run => run.Text == "CURRENT_AUTHOR").RevisionAuthor.Should().Be("Second Reviewer");
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task TrackedNoteReplacementAndDeletionRetainSourceMetadataAndOwnerHistory(bool endnote, bool deletion) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); fixture.Document.TrackRevisions = true;
        Content(fixture.Document, endnote, 47).Runs.Add(new Run("pre needle post", fixture.Typing));
        Load(window, fixture.Document); window.Editor.RevisionAuthor = "Review User";
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        draft.FindNext("needle").Should().BeTrue(); draft.SelectedText.Should().Be("needle");
        var paragraph = Content(window.Editor.Document, endnote, 47); var before = JsonSerializer.Serialize(paragraph);
        if (deletion) draft.Backspace(); else draft.InsertText("NEW");
        Pump(); paragraph = Content(window.Editor.Document, endnote, 47);
        var removed = paragraph.Runs.Single(run => run.Revision == RevisionKind.Deleted);
        removed.Text.Should().Be("needle"); removed.RevisionAuthor.Should().Be("Review User");
        removed.RevisionDateXml.Should().NotBeNullOrWhiteSpace();
        if (!deletion)
        {
            var inserted = paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted);
            inserted.Text.Should().Be("NEW"); inserted.RevisionAuthor.Should().Be("Review User");
            inserted.RevisionDateXml.Should().Be(removed.RevisionDateXml);
        }
        string.Concat(paragraph.Runs.Where(run => run.Revision != RevisionKind.Deleted).Select(run => run.Text))
            .Should().Be(deletion ? "pre  post" : "pre NEW post");
        AssertMarker(paragraph, fixture); Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        var after = JsonSerializer.Serialize(paragraph);
        window.Editor.Undo(); Pump(); JsonSerializer.Serialize(Content(window.Editor.Document, endnote, 47)).Should().Be(before);
        window.Editor.Redo(); Pump(); JsonSerializer.Serialize(Content(window.Editor.Document, endnote, 47)).Should().Be(after);
        var reopened = Content(ReopenOwner(window.Editor.Document), endnote, 47);
        reopened.Runs.Single(run => run.Revision == RevisionKind.Deleted).RevisionAuthor.Should().Be("Review User");
        reopened.Runs.Single(run => run.Revision == RevisionKind.Deleted).RevisionDateXml.Should().Be(removed.RevisionDateXml);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ProtectionForcesTrackedNoteEditsWithoutAnAuthoredTrackRevisionsFlag(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); fixture.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        Content(fixture.Document, endnote, 47).Runs.Add(new Run("pre needle post", fixture.Typing));
        Load(window, fixture.Document); window.Editor.RevisionAuthor = "Review User";
        fixture.Document.TrackRevisions.Should().BeFalse(); window.Editor.TrackChangesEnabled.Should().BeTrue();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        draft.TrackChangesEnabled.Should().BeTrue(); draft.IsEditingLocked.Should().BeFalse();
        draft.FindNext("needle").Should().BeTrue(); draft.InsertText("NEW"); Pump();
        var paragraph = Content(window.Editor.Document, endnote, 47);
        paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted).Text.Should().Be("NEW");
        paragraph.Runs.Single(run => run.Revision == RevisionKind.Deleted).Text.Should().Be("needle");
        paragraph.Runs.Where(run => run.Revision != RevisionKind.None).Should().OnlyContain(run => run.RevisionAuthor == "Review User"
            && !string.IsNullOrWhiteSpace(run.RevisionDateXml));
        fixture.Document.TrackRevisions.Should().BeFalse("protection enforces the edit policy without authoring a different setting");
        fixture.Document.Protection.Mode.Should().Be(ProtectionMode.TrackChangesOnly);
        AssertMarker(paragraph, fixture); Body(fixture.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        window.Editor.Undo(); Pump(); Content(fixture.Document, endnote, 47).PlainText.Should().Be("pre needle post");
        window.Editor.Redo(); Pump(); Content(fixture.Document, endnote, 47).Runs.Should().Contain(run => run.Revision == RevisionKind.Inserted);
    });

    public static IEnumerable<object[]> TrackedProtectionCases() =>
        from endnote in new[] { false, true }
        from policy in new[]
        {
            (ProtectionMode.ReadOnly, false, ContentControlLockMode.NotSpecified, false),
            (ProtectionMode.ReadOnly, true, ContentControlLockMode.ControlLocked, false),
            (ProtectionMode.CommentsOnly, true, ContentControlLockMode.ControlLocked, false),
            (ProtectionMode.FillingForms, false, ContentControlLockMode.NotSpecified, false),
            (ProtectionMode.FillingForms, true, ContentControlLockMode.ControlLocked, true),
            (ProtectionMode.FillingForms, true, ContentControlLockMode.ContentLocked, false),
            (ProtectionMode.None, true, ContentControlLockMode.ContentLocked, false),
            (ProtectionMode.None, true, ContentControlLockMode.ControlAndContentLocked, false),
        }
        select new object[] { endnote, policy.Item1, policy.Item2, policy.Item3, policy.Item4 };

    [Theory]
    [MemberData(nameof(TrackedProtectionCases))]
    public Task TrackedNoteInputHonorsTheCanonicalProtectionAndContentLocks(bool endnote, ProtectionMode mode,
        bool controlled, ContentControlLockMode lockMode, bool allowed) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); fixture.Document.TrackRevisions = true; fixture.Document.Protection = new(mode);
        var control = controlled ? new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: lockMode) : null;
        Content(fixture.Document, endnote, 47).Runs.Add(new Run("needle", fixture.Typing) { Control = control });
        Load(window, fixture.Document); window.Editor.RevisionAuthor = "Review User";
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        draft.TrackChangesEnabled.Should().BeTrue(); draft.RestrictEditingPolicy.Should().Be(window.Editor.RestrictEditingPolicy);
        draft.FindNext("needle").Should().BeTrue(); draft.SelectedText.Should().Be("needle");
        var before = JsonSerializer.Serialize(Content(fixture.Document, endnote, 47));
        draft.InsertText("NEW"); Pump();
        var paragraph = Content(fixture.Document, endnote, 47);
        if (allowed)
        {
            paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted).Text.Should().Be("NEW");
            paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted).Control.Should().BeSameAs(control);
            paragraph.Runs.Single(run => run.Revision == RevisionKind.Deleted).Text.Should().Be("needle");
            window.Editor.CanUndo.Should().BeTrue();
        }
        else
        {
            JsonSerializer.Serialize(paragraph).Should().Be(before);
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
        }
        AssertMarker(paragraph, fixture); Body(fixture.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteTypingWithoutApplyIsAlreadyInTheOwnedDocumentPersistenceProjection(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        window.Editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, window.Editor);
        window.Editor.InsertText("BODY_SAVED");
        var bodyControl = ReopenOwner(window.Editor.Document);
        Body(bodyControl).PlainText.Should().Be("BODY_SAVED tail4748");
        AssertMarker(Content(bodyControl, endnote, 47), fixture);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        AssertDraft(draft, fixture, string.Empty); draft.GetCaretFormatting().Run.FontSizePt.Should().Be(20);
        var fontHashes = Fonts(window.Editor.Document);
        draft.InsertText("LIVE_TOKEN"); Pump();
        AssertDraft(draft, fixture, "LIVE_TOKEN");
        draft.SelectAll(); draft.SelectedText.Should().Be("23LIVE_TOKEN");
        var reopened = ReopenOwner(window.Editor.Document);
        Observe(endnote, "persistence-before-target-assertions", window, pane, reopened);

        // This is the owner, not the editor wrapper. No Apply action is used anywhere in this class.
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        Content(reopened, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertMarker(Content(window.Editor.Document, endnote, 47), fixture);
        AssertMarker(Content(reopened, endnote, 47), fixture);
        Body(reopened).PlainText.Should().Be("BODY_SAVED tail4748");
        Numbering(reopened, endnote).StartAt.Should().Be(23);
        Numbering(reopened, endnote).NumberFormat.Should().Be(NoteNumberFormat.Decimal);
        Fonts(window.Editor.Document).Should().Equal(fontHashes);
        Content(window.Editor.Document, endnote, 48).PlainText.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UnrelatedBodyEditPreservesLiveNoteAndOwnerUndoRedoChronology(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        window.Editor.CanUndo.Should().BeFalse();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        AssertDraft(draft, fixture, string.Empty);
        draft.InsertText("LIVE_TOKEN"); Pump(); AssertDraft(draft, fixture, "LIVE_TOKEN");
        Observe(endnote, "chronology-after-note-typing", window, pane);
        window.Editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, window.Editor);
        window.Editor.InsertText("BODY_EDIT"); Pump();
        Body(window.Editor.Document).PlainText.Should().Be("BODY_EDIT tail4748");
        window.Editor.CanUndo.Should().BeTrue();
        Observe(endnote, "chronology-after-body-edit-before-target-assertions", window, pane);

        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN");
        AssertMarker(Content(window.Editor.Document, endnote, 47), fixture);
        window.Editor.Undo(); Pump(); Observe(endnote, "chronology-undo-body", window, pane);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN");
        window.Editor.CanUndo.Should().BeTrue("the earlier live note edit belongs to the same owner history");
        window.Editor.Undo(); Pump(); Observe(endnote, "chronology-undo-note", window, pane);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().BeEmpty();
        AssertMarker(Content(window.Editor.Document, endnote, 47), fixture);
        AssertCurrentNote(pane, fixture, string.Empty);
        window.Editor.CanRedo.Should().BeTrue(); window.Editor.Redo(); Pump();
        Observe(endnote, "chronology-redo-note", window, pane);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN");
        window.Editor.CanRedo.Should().BeTrue(); window.Editor.Redo(); Pump();
        Observe(endnote, "chronology-redo-body", window, pane);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_EDIT tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN");
        AssertMarker(Content(window.Editor.Document, endnote, 47), fixture);
        var reopened = ReopenOwner(window.Editor.Document);
        Content(reopened, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertMarker(Content(reopened, endnote, 47), fixture);
        Content(window.Editor.Document, endnote, 48).PlainText.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteFocusedUndoAndRedoFollowTheGlobalOwnerChronology(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        DocumentView Current() => pane.GetVisualDescendants().OfType<DocumentView>().Single();
        var note = OpenNote(window, pane, endnote, 47); Focus(window, note);
        note.InsertText("LIVE_TOKEN"); Pump(); AssertDraft(note, fixture, "LIVE_TOKEN");
        window.Editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, window.Editor);
        window.Editor.InsertText("BODY_EDIT"); Pump();
        Body(window.Editor.Document).PlainText.Should().Be("BODY_EDIT tail4748");
        note = Current(); Focus(window, note);
        Observe(endnote, "note-history-before-key-undo", window, pane);
        HistoryKey(window, redo: false); Observe(endnote, "note-history-after-key-undo-body", window, pane);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN");
        note = Current();
        note.CanUndo.Should().Be(window.Editor.CanUndo); note.CanRedo.Should().Be(window.Editor.CanRedo);
        Focus(window, note); HistoryKey(window, redo: false);
        Content(window.Editor.Document, endnote, 47).PlainText.Should().BeEmpty();
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        AssertCurrentNote(pane, fixture, string.Empty);
        note = Current();
        Focus(window, note); HistoryKey(window, redo: true);
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        Body(window.Editor.Document).PlainText.Should().Be("BODY_TOKEN tail4748");
        note = Current();
        Focus(window, note); HistoryKey(window, redo: true);
        Body(window.Editor.Document).PlainText.Should().Be("BODY_EDIT tail4748");
        Content(window.Editor.Document, endnote, 47).PlainText.Should().Be("LIVE_TOKEN");
        AssertCurrentNote(pane, fixture, "LIVE_TOKEN"); AssertMarker(Content(window.Editor.Document, endnote, 47), fixture);
        note = Current();
        note.CanUndo.Should().Be(window.Editor.CanUndo); note.CanRedo.Should().Be(window.Editor.CanRedo);
    });

    private static void HistoryKey(Window window, bool redo)
    {
        var mac = OperatingSystem.IsMacOS();
        var modifiers = mac ? RawInputModifiers.Meta : RawInputModifiers.Control;
        if (redo && mac) modifiers |= RawInputModifiers.Shift;
        var key = redo && !mac ? Key.Y : Key.Z;
        var physicalKey = redo && !mac ? PhysicalKey.Y : PhysicalKey.Z;
        // Actual window key dispatch in the headless adapter, not a physical OS key claim.
        window.KeyPress(key, modifiers, physicalKey, null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, null); Pump();
    }

    // The body reference factories keep ID text 47/48 in Run.Text; visible note numbering is 23/24.
    // Body PlainText assertions include those caches, without adding authored literal digits to the fixture.
    private static Paragraph Body(TextDocument document) => document.Blocks.OfType<Paragraph>().Single();
    private static TextDocument ReopenOwner(TextDocument document)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        return DocxReader.Read(stream);
    }
    private static NoteNumberingOptions Numbering(TextDocument document, bool endnote) =>
        endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
    private static string[] Fonts(TextDocument document) => document.EmbeddedFonts.SelectMany(font =>
        new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }.Where(bytes => bytes is not null)
            .Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray();
    private static void AssertCurrentNote(NotesPane pane, NoteFixture fixture, string text)
    {
        pane.IsVisible.Should().BeTrue();
        var current = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        current.IsVisible.Should().BeTrue(); current.IsEnabled.Should().BeTrue();
        AssertDraft(current, fixture, text);
    }
    private sealed record NoteFixture(TextDocument Document, NoteReferenceMarkKind Kind, RunFormatting Typing, RunFormatting Marker);

    private static NoteFixture CreateNotes(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY_TOKEN tail"); document.Blocks.Add(body);
        var typing = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        document.Styles["MarkerCharacter"] = new DocumentStyle
        { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = marker };
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        foreach (var id in new[] { 47, 48 })
        {
            body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
            var paragraph = new Paragraph { MarkFormatting = typing };
            paragraph.Runs.Add(new Run(string.Empty, marker) { NoteReferenceMark = kind, StyleId = "MarkerCharacter" });
            if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { paragraph } });
            else document.Footnotes.Add(id, new Footnote(id) { Content = { paragraph } });
        }
        return new NoteFixture(document, kind, typing, marker);
    }

    private static Paragraph Paragraph(DocumentView view) => view.Document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
    private static Paragraph Content(TextDocument document, bool endnote, int id) =>
        (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();
    private static void AssertMarker(Paragraph paragraph, NoteFixture fixture)
    {
        paragraph.MarkFormatting.Should().Be(fixture.Typing);
        paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind); paragraph.Runs[0].Text.Should().BeEmpty();
        paragraph.Runs[0].Formatting.Should().Be(fixture.Marker); paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter");
        paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
    }
    private static void AssertDraft(DocumentView draft, NoteFixture fixture, string text)
    {
        var paragraph = Paragraph(draft); paragraph.PlainText.Should().Be(text); AssertMarker(paragraph, fixture);
        paragraph.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.Formatting == fixture.Typing
            && run.StyleId == null && run.NoteReferenceMark == null);
    }
    private static DocumentView OpenNote(MainWindow window, NotesPane pane, bool endnote, int id)
    {
        pane.ShowAndSelect(!endnote, id); window.UpdateLayout(); Pump(); pane.IsVisible.Should().BeTrue();
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue(); draft.ShowRuler = false;
        return draft;
    }
    private static void Load(MainWindow window, TextDocument document)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Pump(); window.Editor.IsVisible.Should().BeTrue();
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static object BlockState(Block block) => block switch
    {
        Paragraph paragraph => new
        {
            kind = "paragraph", paragraph.PlainText, paragraph.MarkFormatting, paragraph.StyleId,
            runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark, run.FootnoteId, run.EndnoteId }).ToArray(),
        },
        Table table => new { kind = "table", rows = table.Rows.Select(row => row.Cells.Select(cell =>
            cell.Paragraphs.Select(paragraph => BlockState(paragraph)).ToArray()).ToArray()).ToArray() },
        _ => new { kind = block.GetType().Name },
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Select(BlockState).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, paragraphs = pair.Value.Content.Select(paragraph => BlockState(paragraph)).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, paragraphs = pair.Value.Content.Select(paragraph => BlockState(paragraph)).ToArray() }).ToArray(),
    });
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Observe(bool endnote, string stage, MainWindow window, NotesPane pane, TextDocument? reopened = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var current = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        File.WriteAllText(Path.Combine(directory, (endnote ? "endnote-" : "footnote-") + "live-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            stage, liveContractMigration = true, applyInvoked = false, physicalInput = false,
            persistenceProjectionOnly = true, autosaveOrFileSaveClaim = false,
            owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            currentView = JsonSerializer.Deserialize<JsonElement>(Snapshot(current.Document)),
            reopenedOwner = reopened is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(Snapshot(reopened)),
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            currentCanUndo = current.CanUndo, currentCanRedo = current.CanRedo,
            current.SelectedText, focusedCurrentView = ReferenceEquals(window.FocusManager!.GetFocusedElement(), current),
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var priorStyles = application.Styles.ToArray(); var normalStyles = priorStyles; var fluent = new FluentTheme();
        MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1400, Height = 1000 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            var started = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray();
            started.Take(priorStyles.Length).Should().Equal(priorStyles); normalStyles = started;
            action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Should().Equal(normalStyles); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Live-note fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Live-note fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
