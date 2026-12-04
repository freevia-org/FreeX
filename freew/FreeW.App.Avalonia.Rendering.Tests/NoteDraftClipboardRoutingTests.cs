using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteDraftClipboardRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BodyAndSplitControlsCompleteTheActualShellClipboardAndHistoryOperations(bool split) => InWindow((window, clipboard) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("BODY_TOKEN SPLIT_TOKEN")); Load(window, document);
        var editor = split ? OpenSplit(window) : window.Editor;
        var token = split ? "SPLIT_TOKEN" : "BODY_TOKEN";
        editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
        var original = Snapshot(document);
        Press(window, Key.C); Pump();
        clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be(token);
        Snapshot(document).Should().Be(original);

        clipboard.HoldWrite(); Press(window, Key.X);
        clipboard.WriteCalls.Should().Be(2); clipboard.Written!.Text.Should().Be(token);
        Snapshot(document).Should().Be(original, "Cut must wait for the actual pending clipboard write");
        clipboard.CompleteWrite(); Pump();
        var cutText = split ? "BODY_TOKEN " : " SPLIT_TOKEN";
        Observe(split ? "split-control" : "body-control", "cut-completed", window, editor, document, clipboard);
        Paragraph(editor).PlainText.Should().Be(cutText,
            "this positive control proves completion reaches the shell's post-await deletion");
        NativeHistory(window, redo: false); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN SPLIT_TOKEN");
        NativeHistory(window, redo: true); Paragraph(editor).PlainText.Should().Be(cutText);
        NativeHistory(window, redo: false);
        editor.FindNext(token).Should().BeTrue(); Focus(window, editor);
        clipboard.Content = new PlatformClipboardContent(Text: "PASTED"); clipboard.HoldRead(); Press(window, Key.V);
        clipboard.ReadCalls.Should().Be(1); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN SPLIT_TOKEN");
        clipboard.CompleteRead(); Pump();
        var pasted = split ? "BODY_TOKEN PASTED" : "PASTED SPLIT_TOKEN";
        Observe(split ? "split-control" : "body-control", "paste-completed", window, editor, document, clipboard);
        Paragraph(editor).PlainText.Should().Be(pasted,
            "this positive control proves completion reaches the shell's post-await insertion");
        NativeHistory(window, redo: false); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN SPLIT_TOKEN");
        NativeHistory(window, redo: true); Paragraph(editor).PlainText.Should().Be(pasted);
    });

    [Theory]
    [InlineData(false, "copy")]
    [InlineData(true, "copy")]
    [InlineData(false, "cut")]
    [InlineData(true, "cut")]
    [InlineData(false, "paste")]
    [InlineData(true, "paste")]
    [InlineData(false, "undo")]
    [InlineData(true, "undo")]
    public Task FocusedNoteOwnsTheShellClipboardOrNativeHistoryCommand(bool endnote, string operation) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        AssertDraft(draft, fixture, "NOTE_TOKEN tail");
        window.Editor.SelectedText.Should().Be("BODY_EDIT"); draft.SelectedText.Should().Be("NOTE_TOKEN");
        var unrelatedBefore = Snapshot(fixture.Document, endnote, 47); var oldWrapper = draft.Document;
        var bodySelection = window.Editor.SelectedText; var bodyUndo = window.Editor.CanUndo; var bodyRedo = window.Editor.CanRedo;
        bodyUndo.Should().BeTrue(); draft.CanUndo.Should().BeTrue();
        clipboard.Content = new PlatformClipboardContent(Text: "PASTED");
        Observe(Name(endnote, operation), "before", window, draft, oldWrapper, clipboard);
        switch (operation)
        {
            case "copy": Press(window, Key.C); break;
            case "cut": Press(window, Key.X); break;
            case "paste": Press(window, Key.V); break;
            case "undo": NativeHistory(window, redo: false); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        Pump(); Observe(Name(endnote, operation), "after", window, draft, oldWrapper, clipboard);
        if (operation is "copy" or "cut")
        {
            clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("NOTE_TOKEN");
            clipboard.Written.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat,
                PlatformClipboardFormatScope.Application).Should().NotBeNull();
        }
        draft.Document.Should().BeSameAs(oldWrapper);
        Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        window.Editor.SelectedText.Should().Be(bodySelection);
        window.Editor.CanUndo.Should().Be(bodyUndo); window.Editor.CanRedo.Should().Be(operation == "undo" || bodyRedo);
        var expected = operation switch { "cut" => " tail", "paste" => "PASTED tail", "undo" => string.Empty, _ => "NOTE_TOKEN tail" };
        AssertDraft(draft, fixture, expected);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        if (operation == "undo")
        {
            draft.CanRedo.Should().BeTrue(); NativeHistory(window, redo: true);
            expected = "NOTE_TOKEN tail"; AssertDraft(draft, fixture, expected);
            AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        }
        else if (operation != "copy")
        {
            draft.Undo(); AssertDraft(draft, fixture, "NOTE_TOKEN tail");
            AssertAcceptedNote(fixture.Document, endnote, 47, draft);
            draft.Redo(); AssertDraft(draft, fixture, expected);
            AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        }
        Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        AssertNoManualApply(pane); Content(fixture.Document, endnote, 47).PlainText.Should().Be(expected);
        AssertMarker(Content(fixture.Document, endnote, 47), fixture);
        window.Editor.Undo();
        AssertDraft(draft, fixture, operation is "copy" or "undo" ? string.Empty : "NOTE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        window.Editor.Redo(); Content(fixture.Document, endnote, 47).PlainText.Should().Be(expected);
        AssertDraft(draft, fixture, expected); AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        AssertMarker(Content(fixture.Document, endnote, 47), fixture);
    });

    [Theory]
    [InlineData(false, "cut")]
    [InlineData(true, "cut")]
    [InlineData(false, "paste")]
    [InlineData(true, "paste")]
    public Task PendingClipboardCommandCannotFollowTheReusedEditorIntoAnotherNote(bool endnote, string operation) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        var oldWrapper = draft.Document;
        clipboard.Content = new PlatformClipboardContent(Text: "LATE_TEXT");
        if (operation == "cut") clipboard.HoldWrite(); else clipboard.HoldRead();
        Press(window, operation == "cut" ? Key.X : Key.V);
        Observe(Name(endnote, "stale-" + operation), "pending", window, draft, oldWrapper, clipboard);
        if (operation == "cut") clipboard.WriteCalls.Should().Be(1); else clipboard.ReadCalls.Should().Be(1);
        // Both actual read/write waits are held. Switching reuses the control but changes its exact document.
        var reused = OpenNote(window, pane, endnote, 48); reused.Should().BeSameAs(draft);
        draft.Document.Should().NotBeSameAs(oldWrapper); draft.InsertText("CURRENT_DIRTY tail");
        draft.FindNext("CURRENT_DIRTY").Should().BeTrue(); Focus(window, draft);
        var currentWrapper = draft.Document; var currentBefore = Snapshot(currentWrapper);
        var oldAfterSwitch = Snapshot(oldWrapper); var ownerBefore = Snapshot(fixture.Document);
        var currentSelection = draft.SelectedText; var currentUndo = draft.CanUndo; var currentRedo = draft.CanRedo;
        var ownerSelection = window.Editor.SelectedText; var ownerUndo = window.Editor.CanUndo; var ownerRedo = window.Editor.CanRedo;
        Observe(Name(endnote, "stale-" + operation), "before-release", window, draft, oldWrapper, clipboard);
        if (operation == "cut") clipboard.CompleteWrite(); else clipboard.CompleteRead();
        Pump(); Observe(Name(endnote, "stale-" + operation), "after-release", window, draft, oldWrapper, clipboard);
        draft.Document.Should().BeSameAs(currentWrapper);
        Snapshot(currentWrapper).Should().Be(currentBefore); Snapshot(oldWrapper).Should().Be(oldAfterSwitch);
        Snapshot(fixture.Document).Should().Be(ownerBefore);
        draft.SelectedText.Should().Be(currentSelection); draft.CanUndo.Should().Be(currentUndo); draft.CanRedo.Should().Be(currentRedo);
        window.Editor.SelectedText.Should().Be(ownerSelection); window.Editor.CanUndo.Should().Be(ownerUndo); window.Editor.CanRedo.Should().Be(ownerRedo);
        AssertDraft(draft, fixture, "CURRENT_DIRTY tail"); AssertNoManualApply(pane);
        Content(fixture.Document, endnote, 48).PlainText.Should().Be("CURRENT_DIRTY tail");
        AssertMarker(Content(fixture.Document, endnote, 48), fixture);
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("NOTE_TOKEN tail");
    });

    [Theory]
    [InlineData(false, false, "cut")]
    [InlineData(false, true, "cut")]
    [InlineData(true, false, "cut")]
    [InlineData(true, true, "cut")]
    [InlineData(false, false, "paste")]
    [InlineData(false, true, "paste")]
    [InlineData(true, false, "paste")]
    [InlineData(true, true, "paste")]
    public Task PendingClipboardCommandCannotMutateEitherEditorAfterFocusChanges(bool startsInNote, bool endnote, string operation) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue();
        var wrapper = draft.Document;
        Focus(window, startsInNote ? draft : window.Editor);
        clipboard.Content = new PlatformClipboardContent(Text: "LATE_TEXT");
        if (operation == "cut") clipboard.HoldWrite(); else clipboard.HoldRead();
        Press(window, operation == "cut" ? Key.X : Key.V);
        if (operation == "cut") clipboard.WriteCalls.Should().Be(1); else clipboard.ReadCalls.Should().Be(1);

        // The original document and selection remain valid. Only the active editor changes.
        Focus(window, startsInNote ? window.Editor : draft);
        var ownerBefore = Snapshot(fixture.Document); var draftBefore = Snapshot(wrapper);
        var ownerSelection = window.Editor.SelectedText; var draftSelection = draft.SelectedText;
        var ownerUndo = window.Editor.CanUndo; var ownerRedo = window.Editor.CanRedo;
        var draftUndo = draft.CanUndo; var draftRedo = draft.CanRedo;
        var name = Name(endnote, (startsInNote ? "note-to-body-" : "body-to-note-") + operation);
        Observe(name, "before-release", window, draft, wrapper, clipboard);
        if (operation == "cut") clipboard.CompleteWrite(); else clipboard.CompleteRead();
        Pump(); Observe(name, "after-release", window, draft, wrapper, clipboard);

        draft.Document.Should().BeSameAs(wrapper);
        Snapshot(fixture.Document).Should().Be(ownerBefore); Snapshot(wrapper).Should().Be(draftBefore);
        window.Editor.SelectedText.Should().Be(ownerSelection); draft.SelectedText.Should().Be(draftSelection);
        window.Editor.CanUndo.Should().Be(ownerUndo); window.Editor.CanRedo.Should().Be(ownerRedo);
        draft.CanUndo.Should().Be(draftUndo); draft.CanRedo.Should().Be(draftRedo);
        AssertDraft(draft, fixture, "NOTE_TOKEN tail");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OrdinaryNotePasteRefusesAnUnsupportedTablePayloadBeforeDeletingOrFlatteningTheSelection(bool endnote) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        var rich = TextDocument.CreateEmpty(); rich.Blocks.Clear();
        var table = new Table(); var row = new TableRow(); var cell = new TableCell();
        cell.Paragraphs.Add(new Paragraph("TABLE_TEXT")); row.Cells.Add(cell); table.Rows.Add(row); rich.Blocks.Add(table);
        var content = FreeWClipboardApplicationWorkflow.CreateWriteContent("TABLE_TEXT", rich, rich);
        content.Should().NotBeNull(); clipboard.Content = content!;
        // Prove the actual clipboard codec carries the table, not a malformed or plain-text-only fixture.
        var decoded = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard);
        decoded.IsCompletedSuccessfully.Should().BeTrue(); var payload = decoded.Result.Payload;
        payload.Should().NotBeNull(); payload!.RichDocument.Should().NotBeNull();
        payload.RichDocument!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>();
        var readsBefore = clipboard.ReadCalls;
        var ownerBefore = Snapshot(fixture.Document); var wrapper = draft.Document; var currentBefore = Snapshot(wrapper);
        var selected = draft.SelectedText; var undo = draft.CanUndo; var redo = draft.CanRedo;
        Observe(Name(endnote, "table-refusal"), "before", window, draft, wrapper, clipboard);
        Press(window, Key.V); Pump(); Observe(Name(endnote, "table-refusal"), "after", window, draft, wrapper, clipboard);
        clipboard.ReadCalls.Should().Be(readsBefore + 1);
        draft.Document.Should().BeSameAs(wrapper); Snapshot(wrapper).Should().Be(currentBefore);
        Snapshot(fixture.Document).Should().Be(ownerBefore); draft.SelectedText.Should().Be(selected);
        draft.CanUndo.Should().Be(undo); draft.CanRedo.Should().Be(redo);
        AssertDraft(draft, fixture, "NOTE_TOKEN tail");
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task NoteRichPastePreservesDirectRunFormattingAndItsAuthoredMarker(bool endnote, bool markerOnly) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47);
        if (!markerOnly)
        {
            draft.InsertText("NOTE_TOKEN tail"); draft.FindNext("NOTE_TOKEN").Should().BeTrue();
            draft.SelectedText.Should().Be("NOTE_TOKEN");
        }
        // The marker-only case deliberately uses normal initial entry, without moving the caret.
        Focus(window, draft); AssertDraft(draft, fixture, markerOnly ? string.Empty : "NOTE_TOKEN tail");
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
        var authored = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 24, ColorHex = "#C05020", CharacterSpacingPt = 1.5 };
        var paragraph = new Paragraph(); paragraph.Runs.Add(new Run("RICH_TOKEN", authored)); source.Blocks.Add(paragraph);
        var sourceBefore = Snapshot(source);
        var fontBefore = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, true));
        var content = FreeWClipboardApplicationWorkflow.CreateWriteContent("RICH_TOKEN", source, source);
        content.Should().NotBeNull(); clipboard.Content = content!;
        var decoding = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard);
        decoding.IsCompletedSuccessfully.Should().BeTrue(); var decoded = decoding.Result.Payload?.RichDocument;
        decoded.Should().NotBeNull();
        var decodedParagraph = decoded!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        decodedParagraph.StyleId.Should().BeNull();
        var decodedRun = decodedParagraph.Runs.Should().ContainSingle().Which;
        decodedRun.StyleId.Should().BeNull(); decodedRun.Text.Should().Be("RICH_TOKEN");
        decodedRun.Formatting.FontFamily.Should().Be("Carlito"); decodedRun.Formatting.FontSizePt.Should().Be(24);
        decodedRun.Formatting.Bold.Should().BeTrue(); decodedRun.Formatting.ColorHex.Should().Be("#C05020");
        decodedRun.Formatting.CharacterSpacingPt.Should().Be(1.5);
        Snapshot(source).Should().Be(sourceBefore);
        DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, true)).Should().Be(fontBefore);
        var rawDecodedFormat = decodedRun.Formatting;
        var ownerBefore = Snapshot(fixture.Document); var unrelatedBefore = Snapshot(fixture.Document, endnote, 47); var wrapper = draft.Document;
        var expected = markerOnly ? "RICH_TOKEN" : "RICH_TOKEN tail";
        var caseName = Name(endnote, markerOnly ? "rich-marker-only" : "rich-replace-literal");
        ObserveRichPayload(caseName, source, decoded, clipboard, draft.Document, Paragraph(draft));
        Observe(caseName, "before", window, draft, wrapper, clipboard);
        Press(window, Key.V); Pump(); Observe(caseName, "after", window, draft, wrapper, clipboard);
        draft.Document.Should().BeSameAs(wrapper); Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        Snapshot(source).Should().Be(sourceBefore);
        AssertRich(Paragraph(draft)); AssertRich(Content(fixture.Document, endnote, 47));
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Undo(); AssertDraft(draft, fixture, markerOnly ? string.Empty : "NOTE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Redo(); AssertRich(Paragraph(draft)); Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        AssertNoManualApply(pane); AssertRich(Content(fixture.Document, endnote, 47));
        window.Editor.Undo(); Snapshot(fixture.Document).Should().Be(ownerBefore);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        window.Editor.Redo(); AssertRich(Content(fixture.Document, endnote, 47));
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        Snapshot(source).Should().Be(sourceBefore); paragraph.Runs[0].Formatting.Should().BeSameAs(authored);
        DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(source, true)).Should().Be(fontBefore);

        void AssertRich(Paragraph current)
        {
            current.PlainText.Should().Be(expected); AssertMarker(current, fixture);
            var richRun = current.Runs.Should().ContainSingle(run => run.Text == "RICH_TOKEN").Which;
            richRun.Formatting.Should().Be(rawDecodedFormat, "safe raw authored formatting must not become destination-format text");
            richRun.StyleId.Should().BeNull(); richRun.NoteReferenceMark.Should().BeNull();
            if (!markerOnly) current.Runs.Should().ContainSingle(run => run.Text == " tail").Which.Formatting.Should().Be(fixture.Typing);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NotePasteRefusesForeignStyleDependenciesBeforeDeletionAndAllowsExplicitTextOnly(bool endnote) => InWindow((window, clipboard) =>
    {
        const string styleId = "ForeignCharacter";
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        fixture.Document.Styles.Should().NotContainKey(styleId);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
        var styleFormat = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 24, ColorHex = "#C05020", CharacterSpacingPt = 1.5 };
        var style = new DocumentStyle { Id = styleId, Name = "Foreign character", Type = StyleType.Character, Run = styleFormat };
        source.Styles[styleId] = style;
        var sourceParagraph = new Paragraph(); sourceParagraph.Runs.Add(new Run("STYLE_TOKEN") { StyleId = styleId });
        source.Blocks.Add(sourceParagraph);
        var sourceBefore = Snapshot(source);
        var content = FreeWClipboardApplicationWorkflow.CreateWriteContent("STYLE_TOKEN", source, source);
        content.Should().NotBeNull(); clipboard.Content = content!;
        var decoding = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard);
        decoding.IsCompletedSuccessfully.Should().BeTrue(); var decoded = decoding.Result.Payload?.RichDocument;
        decoded.Should().NotBeNull(); decoded!.Styles.Should().ContainKey(styleId);
        var parsedParagraph = decoded.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        var parsedRun = parsedParagraph.Runs.Should().ContainSingle().Which;
        parsedRun.StyleId.Should().Be(styleId); parsedRun.Formatting.FontSizePt.Should().BeNull();
        parsedRun.Formatting.ColorHex.Should().BeNull();
        var effective = DocumentRunFormattingResolver.Resolve(decoded, parsedParagraph, parsedRun);
        effective.FontSizePt.Should().Be(24); effective.Bold.Should().BeTrue();
        effective.ColorHex.Should().Be("#C05020"); effective.CharacterSpacingPt.Should().Be(1.5);
        Snapshot(source).Should().Be(sourceBefore); style.Run.Should().BeSameAs(styleFormat);
        var wrapper = draft.Document; var draftBefore = Snapshot(wrapper); var ownerBefore = Snapshot(fixture.Document);
        var unrelatedBefore = Snapshot(fixture.Document, endnote, 47);
        var undo = draft.CanUndo; var redo = draft.CanRedo; var selected = draft.SelectedText;
        var caseName = Name(endnote, "rich-foreign-style");
        ObserveRichPayload(caseName, source, decoded, clipboard, draft.Document, Paragraph(draft));
        Observe(caseName, "before", window, draft, wrapper, clipboard);
        Press(window, Key.V); Pump(); Observe(caseName, "after-ordinary-paste", window, draft, wrapper, clipboard);
        draft.Document.Should().BeSameAs(wrapper); Snapshot(wrapper).Should().Be(draftBefore);
        Snapshot(fixture.Document).Should().Be(ownerBefore); draft.SelectedText.Should().Be(selected);
        draft.CanUndo.Should().Be(undo); draft.CanRedo.Should().Be(redo);
        window.GetVisualDescendants().OfType<TextBlock>().Where(control => control.IsVisible)
            .Select(control => control.Text).Should().Contain(FreeWClipboardApplicationWorkflow.ClipboardUnsupportedMessage);
        draft.Document.Styles.Should().NotContainKey(styleId); fixture.Document.Styles.Should().NotContainKey(styleId);

        // Deliberate Text Only is a separate real shell command, not an ordinary Paste fallback.
        Focus(window, draft); PressTextOnly(window); Pump();
        Observe(caseName, "after-explicit-text-only", window, draft, wrapper, clipboard);
        AssertDraft(draft, fixture, "STYLE_TOKEN tail");
        Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Undo(); AssertDraft(draft, fixture, "NOTE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Redo(); AssertDraft(draft, fixture, "STYLE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        AssertNoManualApply(pane); Content(fixture.Document, endnote, 47).PlainText.Should().Be("STYLE_TOKEN tail");
        AssertMarker(Content(fixture.Document, endnote, 47), fixture);
        window.Editor.Undo(); Snapshot(fixture.Document).Should().Be(ownerBefore);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        window.Editor.Redo(); Content(fixture.Document, endnote, 47).PlainText.Should().Be("STYLE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        fixture.Document.Styles.Should().NotContainKey(styleId);
        Snapshot(source).Should().Be(sourceBefore); source.Styles[styleId].Should().BeSameAs(style);
        style.Run.Should().BeSameAs(styleFormat);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task NoteRichPastePreservesMultipleDistinctRunsAndTheirOrder(bool endnote, bool markerOnly) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47);
        if (!markerOnly)
        {
            draft.InsertText("NOTE_TOKEN tail"); draft.FindNext("NOTE_TOKEN").Should().BeTrue();
        }
        Focus(window, draft);
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear();
        var sourceParagraph = new Paragraph();
        sourceParagraph.Runs.Add(new Run("FIRST", DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 24, ColorHex = "#C05020", CharacterSpacingPt = 1.5 }));
        sourceParagraph.Runs.Add(new Run("second", DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 13, ColorHex = "#207040", CharacterSpacingPt = 0 }));
        source.Blocks.Add(sourceParagraph);
        var sourceBefore = Snapshot(source);
        clipboard.Content = FreeWClipboardApplicationWorkflow.CreateWriteContent("FIRSTsecond", source, source)!;
        clipboard.Content.Should().NotBeNull();
        var decoding = FreeWClipboardApplicationWorkflow.ReadPasteSpecialAsync(clipboard);
        decoding.IsCompletedSuccessfully.Should().BeTrue();
        decoding.Result.Payload.Should().NotBeNull(); decoding.Result.Payload!.RichDocument.Should().NotBeNull();
        var decoded = decoding.Result.Payload.RichDocument!;
        var payload = decoded.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which.Runs.ToArray();
        payload.Should().HaveCount(2); payload.Select(run => run.Text).Should().Equal("FIRST", "second");
        payload[0].Formatting.FontSizePt.Should().Be(24); payload[0].Formatting.Bold.Should().BeTrue();
        payload[1].Formatting.FontSizePt.Should().Be(13); payload[1].Formatting.Bold.Should().BeFalse();
        payload[0].Formatting.ColorHex.Should().Be("#C05020"); payload[0].Formatting.CharacterSpacingPt.Should().Be(1.5);
        payload[1].Formatting.ColorHex.Should().Be("#207040"); payload[1].Formatting.CharacterSpacingPt.Should().Be(0);
        var wrapper = draft.Document; var ownerBefore = Snapshot(fixture.Document); var unrelatedBefore = Snapshot(fixture.Document, endnote, 47);
        var caseName = Name(endnote, markerOnly ? "rich-multiple-marker-only" : "rich-multiple-replacement");
        ObserveRichPayload(caseName, source, decoded, clipboard, draft.Document, Paragraph(draft));
        Press(window, Key.V); Pump(); Observe(caseName, "after", window, draft, wrapper, clipboard);
        draft.Document.Should().BeSameAs(wrapper); Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        AssertRich(Paragraph(draft)); AssertRich(Content(fixture.Document, endnote, 47));
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Undo(); AssertDraft(draft, fixture, markerOnly ? string.Empty : "NOTE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        draft.Redo(); AssertRich(Paragraph(draft));
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        AssertNoManualApply(pane); AssertRich(Content(fixture.Document, endnote, 47));
        window.Editor.Undo(); Snapshot(fixture.Document).Should().Be(ownerBefore);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        window.Editor.Redo(); AssertRich(Content(fixture.Document, endnote, 47));
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        var exportedRun = Content(fixture.Document, endnote, 47).Runs.Single(run => run.Text == "FIRST");
        exportedRun.Text = "OUTPUT_EDIT";
        Snapshot(source).Should().Be(sourceBefore, "the accepted output must not alias the clipboard source runs");

        void AssertRich(Paragraph paragraph)
        {
            paragraph.PlainText.Should().Be(markerOnly ? "FIRSTsecond" : "FIRSTsecond tail");
            AssertMarker(paragraph, fixture);
            var inserted = paragraph.Runs.Where(run => run.NoteReferenceMark is null && run.Text != " tail").ToArray();
            inserted.Should().HaveCount(2);
            for (var index = 0; index < inserted.Length; index++)
            {
                inserted[index].Text.Should().Be(payload[index].Text);
                inserted[index].Formatting.Should().Be(payload[index].Formatting);
                inserted[index].StyleId.Should().BeNull();
            }
            Snapshot(source).Should().Be(sourceBefore);
        }
    });

    private static void PressTextOnly(Window window)
    {
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(Key.V, primary | RawInputModifiers.Shift, PhysicalKey.V, null);
        window.KeyRelease(Key.V, RawInputModifiers.None, PhysicalKey.V, null); Pump();
    }

    private static void ObserveRichPayload(string caseName, TextDocument source, TextDocument decoded, ControlledClipboard clipboard,
        TextDocument destination, Paragraph destinationParagraph)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-clipboard-payload.json"), JsonSerializer.Serialize(new
        {
            source = JsonSerializer.Deserialize<JsonElement>(Snapshot(source)),
            decoded = JsonSerializer.Deserialize<JsonElement>(Snapshot(decoded)),
            decodedStyles = decoded.Styles.Select(pair => new { pair.Key, pair.Value.Run }).ToArray(),
            admission = DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(decoded, destination, destinationParagraph, out _),
            sourceDefaults = decoded.DefaultRun, destinationDefaults = destination.DefaultRun,
            destinationParagraph = new { destinationParagraph.StyleId, destinationParagraph.Formatting },
            contexts = decoded.Blocks.OfType<Paragraph>().Select(paragraph => new
            {
                paragraph.StyleId, paragraph.Formatting, paragraph.MarkRevision, paragraph.EndsSpanningField,
                hasNumbering = paragraph.PreservedNumbering is not null,
                hasSection = paragraph.SectionBreak is not null, hasDropCap = paragraph.DropCap is not null,
                hasSpanningField = paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null,
                hasControl = paragraph.BlockContentControl is not null, hasCustomXml = paragraph.BlockCustomXml is not null,
                hasParagraphRevision = paragraph.ParagraphFormatRevision is not null,
                paragraph.BookmarkNames, paragraph.BookmarkBoundaries,
                sourceParagraphFormat = DocumentParagraphFormattingResolver.Resolve(decoded, paragraph),
                runs = paragraph.Runs.Select(run => new
                {
                    run.Text, run.StyleId, run.Revision,
                    hasNonText = RevisionEditPlanner.RunCarriesNonTextContent(run),
                    hasFormatRevision = run.FormatRevision is not null, hasNestedRevision = run.NestedRevision is not null,
                    sourceEffective = DocumentRunFormattingResolver.Resolve(decoded, paragraph, run),
                    destinationEffective = DocumentRunFormattingResolver.Resolve(destination, destinationParagraph, run),
                }).ToArray(),
            }).ToArray(),
            sourceFaces = Faces(decoded), destinationFaces = Faces(destination),
            nativeBytes = clipboard.Content.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat,
                PlatformClipboardFormatScope.Application)?.Length,
        }, new JsonSerializerOptions { WriteIndented = true }));

        static object[] Faces(TextDocument document) => document.EmbeddedFonts.Select(font => (object)new
        {
            font.Family,
            regular = font.Regular is null ? null : DocumentEmbeddedFontTests.Hash(font.Regular),
            bold = font.Bold is null ? null : DocumentEmbeddedFontTests.Hash(font.Bold),
            italic = font.Italic is null ? null : DocumentEmbeddedFontTests.Hash(font.Italic),
            boldItalic = font.BoldItalic is null ? null : DocumentEmbeddedFontTests.Hash(font.BoldItalic),
        }).ToArray();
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

    private static void PrepareBodyHistoryAndSelection(MainWindow window)
    {
        window.Editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, window.Editor);
        window.Editor.InsertText("BODY_EDIT"); window.Editor.CanUndo.Should().BeTrue();
        window.Editor.FindNext("BODY_EDIT").Should().BeTrue(); window.Editor.SelectedText.Should().Be("BODY_EDIT");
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
    private static void AssertNoManualApply(NotesPane pane)
    {
        pane.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Content, FreeWUiTextCatalog.NotesApply))
            .Should().OnlyContain(button => !button.IsVisible, "normal note edits are already accepted without Apply");
    }
    private static void AssertAcceptedNote(TextDocument owner, bool endnote, int id, DocumentView view)
    {
        JsonSerializer.Serialize(BlockState(Content(owner, endnote, id)))
            .Should().Be(JsonSerializer.Serialize(BlockState(Paragraph(view))), "the owner and live view must agree including raw marker/run metadata");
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
    private static void Press(Window window, Key key)
    {
        var physical = key switch { Key.C => PhysicalKey.C, Key.X => PhysicalKey.X, Key.V => PhysicalKey.V,
            _ => throw new ArgumentOutOfRangeException(nameof(key)) };
        var modifiers = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(key, modifiers, physical, null); window.KeyRelease(key, RawInputModifiers.None, physical, null); Pump();
    }
    private static void NativeHistory(MainWindow window, bool redo)
    {
        // Exercise the real owning window's native-menu ICommand adapter, not physical macOS input.
        var modifiers = redo ? KeyModifiers.Meta | KeyModifiers.Shift : KeyModifiers.Meta;
        var item = MenuItems(window.BuildMacOsMenu()).Single(entry => entry.Gesture?.Key == Key.Z && entry.Gesture.KeyModifiers == modifiers);
        item.Command.Should().NotBeNull(); item.Command!.CanExecute(null).Should().BeTrue(); item.Command.Execute(null); Pump();
    }
    private static IEnumerable<NativeMenuItem> MenuItems(NativeMenu menu)
    {
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
        {
            yield return item;
            if (item.Menu is { } child)
                foreach (var entry in MenuItems(child)) yield return entry;
        }
    }
    private static DocumentView OpenSplit(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>()
            .Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "view")));
        tabs.Template.Should().NotBeNull(); tabs.ApplyTemplate();
        var presenter = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        presenter.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        var tab = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "view"));
        tabs.ContainerFromIndex(tabs.Items.IndexOf(tab)).Should().BeSameAs(tab);
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "W").Should().BeTrue(); Pump(); window.UpdateLayout(); Pump();
        tabs.SelectedItem.Should().BeSameAs(tab); tab.IsSelected.Should().BeTrue();
        var content = tab.Content.Should().BeAssignableTo<Control>().Which;
        tabs.SelectedContent.Should().BeSameAs(content); content.IsVisible.Should().BeTrue();
        var host = tabs.GetVisualDescendants().OfType<ContentPresenter>().Single(item => item.Name == "PART_SelectedContentHost");
        host.Content.Should().BeSameAs(content); host.Child.Should().BeSameAs(content); host.IsVisible.Should().BeTrue();
        var button = window.GetVisualDescendants().OfType<ToggleButton>().Single(item => Equals(item.Tag, "freew.split-window") && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); window.UpdateLayout(); Pump();
        var split = window.GetVisualDescendants().OfType<DocumentView>().Single(editor => !ReferenceEquals(editor, window.Editor) && editor.IsVisible);
        split.Document.Should().BeSameAs(window.Editor.Document); return split;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static string Name(bool endnote, string operation) => (endnote ? "endnote-" : "footnote-") + operation;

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
    private static string Snapshot(TextDocument document, bool? ignoredEndnote = null, int? ignoredId = null) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Select(BlockState).ToArray(),
        footnotes = document.Footnotes.Where(pair => !(ignoredEndnote == false && pair.Key == ignoredId)).OrderBy(pair => pair.Key).Select(pair => new { pair.Key, paragraphs = pair.Value.Content.Select(paragraph => BlockState(paragraph)).ToArray() }).ToArray(),
        endnotes = document.Endnotes.Where(pair => !(ignoredEndnote == true && pair.Key == ignoredId)).OrderBy(pair => pair.Key).Select(pair => new { pair.Key, paragraphs = pair.Value.Content.Select(paragraph => BlockState(paragraph)).ToArray() }).ToArray(),
    });
    private static void Observe(string caseName, string stage, MainWindow window, DocumentView current, TextDocument oldWrapper, ControlledClipboard clipboard)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-clipboard-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            caseName, stage, physicalInput = false,
            owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            current = JsonSerializer.Deserialize<JsonElement>(Snapshot(current.Document)),
            old = JsonSerializer.Deserialize<JsonElement>(Snapshot(oldWrapper)),
            ownerSelectedText = window.Editor.SelectedText, currentSelectedText = current.SelectedText,
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            currentCanUndo = current.CanUndo, currentCanRedo = current.CanRedo,
            clipboard.ReadCalls, clipboard.WriteCalls, writtenText = clipboard.Written?.Text,
            writtenFormats = clipboard.Written?.CustomData.Select(data => new
            {
                data.Format.Name, data.Format.Scope,
                bytes = data.Bytes?.Length, hash = data.Bytes is null ? null : Convert.ToHexString(SHA256.HashData(data.Bytes)),
            }).ToArray(),
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed class ControlledClipboard : IPlatformClipboard
    {
        private TaskCompletionSource<PlatformClipboardReadResult<PlatformClipboardContent>>? _read;
        private TaskCompletionSource<PlatformClipboardWriteResult>? _write;
        public PlatformClipboardContent Content { get; set; } = new(Text: "PASTED");
        public PlatformClipboardContent? Written { get; private set; }
        public int ReadCalls { get; private set; }
        public int WriteCalls { get; private set; }
        // Deliberately inline continuations: completion happens on the same UI dispatcher as the
        // awaiting shell. Positive controls prove its post-I/O work completes before assertions.
        public void HoldRead() => _read = new();
        public void HoldWrite() => _write = new();
        public void CompleteRead()
        {
            Dispatcher.UIThread.CheckAccess().Should().BeTrue();
            (_read is not null).Should().BeTrue(); _read!.TrySetResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(Content)).Should().BeTrue();
        }
        public void CompleteWrite()
        {
            Dispatcher.UIThread.CheckAccess().Should().BeTrue();
            (_write is not null).Should().BeTrue(); _write!.TrySetResult(PlatformClipboardWriteResult.Success()).Should().BeTrue();
        }
        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(PlatformClipboardReadRequest request, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            return _read is null ? ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Success(Content)) : new(_read.Task);
        }
        public ValueTask<PlatformClipboardWriteResult> WriteAsync(PlatformClipboardContent content, CancellationToken cancellationToken = default)
        {
            Written = content; WriteCalls++;
            return _write is null ? ValueTask.FromResult(PlatformClipboardWriteResult.Success()) : new(_write.Task);
        }
        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        public void RefuseOutstanding()
        {
            _read?.TrySetResult(PlatformClipboardReadResult<PlatformClipboardContent>.Unavailable());
            _write?.TrySetResult(PlatformClipboardWriteResult.Unavailable());
        }
    }

    private static Task InWindow(Action<MainWindow, ControlledClipboard> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var priorStyles = application.Styles.ToArray(); var normalStyles = priorStyles; var fluent = new FluentTheme();
        var clipboard = new ControlledClipboard(); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                platformClipboard: clipboard, promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1400, Height = 1000 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            var started = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray();
            started.Take(priorStyles.Length).Should().Equal(priorStyles); normalStyles = started;
            action(window, clipboard);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            try { clipboard.RefuseOutstanding(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Should().Equal(normalStyles); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Clipboard fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Clipboard fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
