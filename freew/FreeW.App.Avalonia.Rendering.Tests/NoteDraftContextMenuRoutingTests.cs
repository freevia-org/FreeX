using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteDraftContextMenuRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task BodyMenuCompletesActualClipboardAndHistoryOperations() => InWindow((window, clipboard) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("BODY_TOKEN tail")); Load(window, document);
        var editor = window.Editor; editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, editor);
        var original = Snapshot(document);
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorCopy);
        clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("BODY_TOKEN");
        Snapshot(document).Should().Be(original);

        clipboard.HoldWrite(); Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorCut);
        clipboard.WriteCalls.Should().Be(2); Snapshot(document).Should().Be(original);
        clipboard.CompleteWrite(); Pump(); Paragraph(editor).PlainText.Should().Be(" tail");
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorUndo);
        Paragraph(editor).PlainText.Should().Be("BODY_TOKEN tail");
        editor.FindNext("BODY_TOKEN").Should().BeTrue(); Focus(window, editor);
        clipboard.Content = new PlatformClipboardContent(Text: "PASTED"); clipboard.HoldRead();
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorPaste);
        clipboard.ReadCalls.Should().Be(1); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN tail");
        clipboard.CompleteRead(); Pump(); Paragraph(editor).PlainText.Should().Be("PASTED tail");
        editor.FindNext("PASTED").Should().BeTrue(); Focus(window, editor);
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorDelete);
        Paragraph(editor).PlainText.Should().Be(" tail");
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorSelectAll);
        editor.SelectedText.Should().Be(" tail");
    });

    [Fact]
    public Task SplitMenuUsesItsOwnSelectionAndTheSharedDocumentsLastEditingHistory() => InWindow((window, clipboard) =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("BODY_TOKEN SPLIT_TOKEN tail")); Load(window, document);
        window.Editor.FindNext("BODY_TOKEN").Should().BeTrue();
        var editor = OpenSplit(window); editor.FindNext("SPLIT_TOKEN").Should().BeTrue(); Focus(window, editor);
        var original = Snapshot(document);
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorCopy);
        clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("SPLIT_TOKEN");
        Snapshot(document).Should().Be(original);
        clipboard.HoldWrite(); Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorCut);
        clipboard.WriteCalls.Should().Be(2); Snapshot(document).Should().Be(original);
        clipboard.CompleteWrite(); Pump(); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN  tail");
        // The latest command belongs to the split bus, even when Undo is requested from the body menu.
        Click(OpenMenu(window, window.Editor), FreeWContextMenuPlanner.EditorUndo);
        Paragraph(editor).PlainText.Should().Be("BODY_TOKEN SPLIT_TOKEN tail");
        Click(OpenMenu(window, window.Editor), FreeWContextMenuPlanner.EditorRedo);
        Paragraph(editor).PlainText.Should().Be("BODY_TOKEN  tail");
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorUndo);
        editor.FindNext("SPLIT_TOKEN").Should().BeTrue(); Focus(window, editor);
        clipboard.Content = new PlatformClipboardContent(Text: "PASTED"); clipboard.HoldRead();
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorPaste);
        clipboard.ReadCalls.Should().Be(1); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN SPLIT_TOKEN tail");
        clipboard.CompleteRead(); Pump(); Paragraph(editor).PlainText.Should().Be("BODY_TOKEN PASTED tail");
        editor.FindNext("PASTED").Should().BeTrue(); Focus(window, editor);
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorDelete);
        Paragraph(editor).PlainText.Should().Be("BODY_TOKEN  tail");
        Click(OpenMenu(window, editor), FreeWContextMenuPlanner.EditorSelectAll);
        editor.SelectedText.Should().Be("BODY_TOKEN  tail");
    });

    [Theory]
    [InlineData(false, "cut")]
    [InlineData(true, "cut")]
    [InlineData(false, "paste")]
    [InlineData(true, "paste")]
    public Task PendingMenuClipboardCommandCannotFollowTheReusedEditorIntoAnotherNote(bool endnote, string operation) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        var oldWrapper = draft.Document;
        clipboard.Content = new PlatformClipboardContent(Text: "LATE_TEXT");
        if (operation == "cut") clipboard.HoldWrite(); else clipboard.HoldRead();
        var menu = OpenMenu(window, draft); var availability = Availability(menu);
        Click(menu, "freew.context.editor." + operation);
        if (operation == "cut")
        {
            clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("NOTE_TOKEN");
        }
        else clipboard.ReadCalls.Should().Be(1);
        AssertDraft(draft, fixture, "NOTE_TOKEN tail");
        OpenNote(window, pane, endnote, 48).Should().BeSameAs(draft);
        draft.Document.Should().NotBeSameAs(oldWrapper); draft.InsertText("CURRENT_DIRTY tail");
        draft.FindNext("CURRENT_DIRTY").Should().BeTrue(); Focus(window, draft);
        var current = draft.Document; var currentBefore = Snapshot(current); var oldBefore = Snapshot(oldWrapper);
        var ownerBefore = Snapshot(fixture.Document); var selected = draft.SelectedText;
        var undo = draft.CanUndo; var redo = draft.CanRedo; var ownerSelected = window.Editor.SelectedText;
        var ownerUndo = window.Editor.CanUndo; var ownerRedo = window.Editor.CanRedo;
        var caseName = Name(endnote, "pending-menu-" + operation);
        Observe(caseName, "before-release", window, draft, oldWrapper, clipboard, menu, availability);
        if (operation == "cut") clipboard.CompleteWrite(); else clipboard.CompleteRead();
        Pump(); Observe(caseName, "after-release", window, draft, oldWrapper, clipboard, menu, availability);
        draft.Document.Should().BeSameAs(current); Snapshot(current).Should().Be(currentBefore);
        Snapshot(oldWrapper).Should().Be(oldBefore); Snapshot(fixture.Document).Should().Be(ownerBefore);
        draft.SelectedText.Should().Be(selected); draft.CanUndo.Should().Be(undo); draft.CanRedo.Should().Be(redo);
        window.Editor.SelectedText.Should().Be(ownerSelected); window.Editor.CanUndo.Should().Be(ownerUndo); window.Editor.CanRedo.Should().Be(ownerRedo);
        AssertDraft(draft, fixture, "CURRENT_DIRTY tail"); AssertNoManualApply(pane);
        Content(fixture.Document, endnote, 48).PlainText.Should().Be("CURRENT_DIRTY tail");
        AssertMarker(Content(fixture.Document, endnote, 48), fixture);
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("NOTE_TOKEN tail");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LockedOwnerNoteMenuAllowsCopyAndSelectionButDisablesMutations(bool endnote) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote);
        Content(fixture.Document, endnote, 47).Runs.Add(new Run("NOTE_TOKEN tail", fixture.Typing));
        Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        window.Editor.SetProtection(ProtectionMode.ReadOnly); window.Editor.IsEditingLocked.Should().BeTrue();
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47);
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        var wrapper = draft.Document; var before = Snapshot(wrapper); var ownerBefore = Snapshot(fixture.Document);
        var menu = OpenMenu(window, draft); var availability = Availability(menu);
        foreach (var id in new[] { FreeWContextMenuPlanner.EditorCut, FreeWContextMenuPlanner.EditorPaste,
            FreeWContextMenuPlanner.EditorDelete, FreeWContextMenuPlanner.EditorUndo, FreeWContextMenuPlanner.EditorRedo })
            Item(menu, id).IsEnabled.Should().BeFalse("the note belongs to a read-only document");
        Item(menu, FreeWContextMenuPlanner.EditorCopy).IsEnabled.Should().BeTrue();
        Item(menu, FreeWContextMenuPlanner.EditorSelectAll).IsEnabled.Should().BeTrue();
        Observe(Name(endnote, "locked-owner"), "before", window, draft, wrapper, clipboard, menu, availability);
        Click(menu, FreeWContextMenuPlanner.EditorCopy);
        clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("NOTE_TOKEN");
        Click(OpenMenu(window, draft), FreeWContextMenuPlanner.EditorSelectAll);
        draft.SelectedText.Should().Be("23NOTE_TOKEN tail"); clipboard.ReadCalls.Should().Be(0);
        Snapshot(wrapper).Should().Be(before); Snapshot(fixture.Document).Should().Be(ownerBefore);
        AssertMarker(Paragraph(draft), fixture);
    });

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public Task NoteSelectAllUsesDisplayEndpointsForMarkerOnlyAndLaterParagraphs(bool endnote, bool multipleParagraphs, bool textApi) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote);
        var content = endnote ? fixture.Document.Endnotes[47].Content : fixture.Document.Footnotes[47].Content;
        if (multipleParagraphs)
        {
            content[0].Runs.Add(new Run("second Ω😀", fixture.Typing));
            var first = new Paragraph { MarkFormatting = fixture.Typing };
            first.Runs.Add(new Run("FIRST", fixture.Typing)); content.Insert(0, first);
        }
        Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); Focus(window, draft);
        var wrapper = draft.Document; var before = Snapshot(wrapper); var ownerBefore = Snapshot(fixture.Document);
        var ownerSelected = window.Editor.SelectedText; var undo = draft.CanUndo; var redo = draft.CanRedo;
        if (textApi) draft.SelectAllText();
        else
        {
            var modifiers = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            window.KeyPress(Key.A, modifiers, PhysicalKey.A, null);
            window.KeyRelease(Key.A, RawInputModifiers.None, PhysicalKey.A, null); Pump();
        }
        draft.SelectedText.Should().Be(multipleParagraphs ? "FIRST\n23second Ω😀" : "23");
        draft.Document.Should().BeSameAs(wrapper); Snapshot(wrapper).Should().Be(before);
        Snapshot(fixture.Document).Should().Be(ownerBefore); window.Editor.SelectedText.Should().Be(ownerSelected);
        draft.CanUndo.Should().Be(undo); draft.CanRedo.Should().Be(redo);
        clipboard.ReadCalls.Should().Be(0); clipboard.WriteCalls.Should().Be(0);
        AssertMarker((Paragraph)wrapper.Blocks[^1], fixture);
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
    [InlineData(false, "delete")]
    [InlineData(true, "delete")]
    [InlineData(false, "select-all")]
    [InlineData(true, "select-all")]
    public Task NoteMenuOwnsItsAvailabilityAndActualCommand(bool endnote, string operation) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("NOTE_TOKEN tail");
        draft.FindNext("NOTE_TOKEN").Should().BeTrue(); Focus(window, draft);
        AssertDraft(draft, fixture, "NOTE_TOKEN tail"); draft.SelectedText.Should().Be("NOTE_TOKEN");
        window.Editor.SelectedText.Should().Be("BODY_EDIT");
        var wrapper = draft.Document; var unrelatedBefore = Snapshot(fixture.Document, endnote, 47);
        var ownerSelection = window.Editor.SelectedText; var ownerUndo = window.Editor.CanUndo; var ownerRedo = window.Editor.CanRedo;
        clipboard.Content = new PlatformClipboardContent(Text: "PASTED");
        var menu = OpenMenu(window, draft); var availability = Availability(menu);
        var caseName = Name(endnote, operation);
        Observe(caseName, "before", window, draft, wrapper, clipboard, menu, availability);
        Item(menu, FreeWContextMenuPlanner.EditorCopy).IsEnabled.Should().BeTrue();
        Item(menu, FreeWContextMenuPlanner.EditorCut).IsEnabled.Should().BeTrue();
        Item(menu, FreeWContextMenuPlanner.EditorDelete).IsEnabled.Should().BeTrue();
        Item(menu, FreeWContextMenuPlanner.EditorUndo).IsEnabled.Should().BeTrue();
        Item(menu, FreeWContextMenuPlanner.EditorRedo).IsEnabled.Should().BeFalse();
        Item(menu, FreeWContextMenuPlanner.EditorSelectAll).IsEnabled.Should().BeTrue();
        if (operation == "cut") clipboard.HoldWrite();
        if (operation == "paste") clipboard.HoldRead();
        Click(menu, "freew.context.editor." + operation);
        Observe(caseName, "dispatched", window, draft, wrapper, clipboard, menu, availability);
        if (operation == "cut")
        {
            clipboard.WriteCalls.Should().Be(1); AssertDraft(draft, fixture, "NOTE_TOKEN tail");
            clipboard.CompleteWrite(); Pump();
        }
        if (operation == "paste")
        {
            clipboard.ReadCalls.Should().Be(1); AssertDraft(draft, fixture, "NOTE_TOKEN tail");
            clipboard.CompleteRead(); Pump();
        }
        Observe(caseName, "after", window, draft, wrapper, clipboard, menu, availability);
        if (operation is "copy" or "cut")
        {
            clipboard.WriteCalls.Should().Be(1); clipboard.Written!.Text.Should().Be("NOTE_TOKEN");
            clipboard.Written.GetBytes(FreeWClipboardApplicationWorkflow.NativeDocumentFormat,
                PlatformClipboardFormatScope.Application).Should().NotBeNull();
        }
        draft.Document.Should().BeSameAs(wrapper); Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        window.Editor.SelectedText.Should().Be(ownerSelection);
        window.Editor.CanUndo.Should().Be(ownerUndo);
        window.Editor.CanRedo.Should().Be(operation == "undo" || ownerRedo);
        var expected = operation switch { "cut" or "delete" => " tail", "paste" => "PASTED tail", "undo" => string.Empty, _ => "NOTE_TOKEN tail" };
        AssertDraft(draft, fixture, expected);
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        if (operation == "select-all") draft.SelectedText.Should().Be("23NOTE_TOKEN tail");
        if (operation == "undo")
        {
            draft.CanRedo.Should().BeTrue(); draft.Redo(); expected = "NOTE_TOKEN tail"; AssertDraft(draft, fixture, expected);
            AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        }
        else if (operation is "cut" or "paste" or "delete")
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
        AssertDraft(draft, fixture, operation is "copy" or "undo" or "select-all" ? string.Empty : "NOTE_TOKEN tail");
        AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        Snapshot(fixture.Document, endnote, 47).Should().Be(unrelatedBefore);
        window.Editor.Redo(); Content(fixture.Document, endnote, 47).PlainText.Should().Be(expected);
        AssertDraft(draft, fixture, expected); AssertAcceptedNote(fixture.Document, endnote, 47, draft);
        AssertMarker(Content(fixture.Document, endnote, 47), fixture);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpenOldNoteMenuCannotRetargetTheReusedEditorAfterNoteSwitch(bool endnote) => InWindow((window, clipboard) =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document); PrepareBodyHistoryAndSelection(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47); draft.InsertText("OLD_TOKEN tail");
        draft.FindNext("OLD_TOKEN").Should().BeTrue(); Focus(window, draft);
        var oldWrapper = draft.Document; var menu = OpenMenu(window, draft); var availability = Availability(menu);
        var oldCut = Item(menu, FreeWContextMenuPlanner.EditorCut); oldCut.IsEnabled.Should().BeTrue();
        OpenNote(window, pane, endnote, 48).Should().BeSameAs(draft);
        draft.Document.Should().NotBeSameAs(oldWrapper); draft.InsertText("CURRENT_DIRTY tail");
        draft.FindNext("CURRENT_DIRTY").Should().BeTrue(); Focus(window, draft);
        var current = draft.Document; var currentBefore = Snapshot(current); var oldBefore = Snapshot(oldWrapper);
        var ownerBefore = Snapshot(fixture.Document); var selected = draft.SelectedText;
        var undo = draft.CanUndo; var redo = draft.CanRedo; var ownerSelected = window.Editor.SelectedText;
        var ownerUndo = window.Editor.CanUndo; var ownerRedo = window.Editor.CanRedo;
        var caseName = Name(endnote, "stale-menu");
        Observe(caseName, "switched", window, draft, oldWrapper, clipboard, menu, availability);
        // A closed menu has no user-reachable click. Never synthesize a click on a closed old item.
        if (menu.IsOpen && menu.IsVisible)
        {
            AssertMenuHost(menu, draft, window);
            Click(menu, FreeWContextMenuPlanner.EditorCut);
        }
        else
        {
            menu.IsOpen.Should().BeFalse("the old menu must be dismissed if it is no longer visible");
        }
        Pump(); Observe(caseName, "after", window, draft, oldWrapper, clipboard, menu, availability);
        clipboard.WriteCalls.Should().Be(0); clipboard.ReadCalls.Should().Be(0);
        draft.Document.Should().BeSameAs(current); Snapshot(current).Should().Be(currentBefore);
        Snapshot(oldWrapper).Should().Be(oldBefore); Snapshot(fixture.Document).Should().Be(ownerBefore);
        draft.SelectedText.Should().Be(selected); draft.CanUndo.Should().Be(undo); draft.CanRedo.Should().Be(redo);
        window.Editor.SelectedText.Should().Be(ownerSelected); window.Editor.CanUndo.Should().Be(ownerUndo); window.Editor.CanRedo.Should().Be(ownerRedo);
        AssertDraft(draft, fixture, "CURRENT_DIRTY tail"); AssertNoManualApply(pane);
        Content(fixture.Document, endnote, 48).PlainText.Should().Be("CURRENT_DIRTY tail");
        AssertMarker(Content(fixture.Document, endnote, 48), fixture);
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("OLD_TOKEN tail");
    });

    private static ContextMenu OpenMenu(MainWindow window, DocumentView editor)
    {
        Focus(window, editor);
        window.KeyPress(Key.F10, RawInputModifiers.Shift, PhysicalKey.F10, null);
        window.KeyRelease(Key.F10, RawInputModifiers.None, PhysicalKey.F10, null); Pump();
        // Real editor key handling focuses an actual item in its opened popup. No support-app accessors.
        var focused = window.FocusManager!.GetFocusedElement().Should().BeOfType<MenuItem>().Which;
        var menu = focused.GetLogicalAncestors().OfType<ContextMenu>().Single();
        menu.IsOpen.Should().BeTrue(); menu.IsVisible.Should().BeTrue();
        AssertMenuHost(menu, editor, window); return menu;
    }
    private static void AssertMenuHost(ContextMenu menu, DocumentView editor, MainWindow window)
    {
        // ContextMenu.Open(control) sets the actual Popup target, not its optional configured property.
        var popup = menu.Parent.Should().BeOfType<Popup>().Which;
        popup.Child.Should().BeSameAs(menu); popup.IsOpen.Should().BeTrue();
        popup.PlacementTarget.Should().BeSameAs(editor);
        TopLevel.GetTopLevel(popup.PlacementTarget).Should().BeSameAs(window);
    }
    private static MenuItem Item(ContextMenu menu, string id) => menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, id));
    private static Dictionary<string, bool> Availability(ContextMenu menu) => menu.Items.OfType<MenuItem>()
        .Where(item => item.Tag is string id && id.StartsWith("freew.context.editor.", StringComparison.Ordinal))
        .ToDictionary(item => (string)item.Tag!, item => item.IsEnabled);
    private static void Click(ContextMenu menu, string id)
    {
        menu.IsOpen.Should().BeTrue(); menu.IsVisible.Should().BeTrue();
        var item = Item(menu, id); item.IsEnabled.Should().BeTrue();
        // Public routed menu activation in the headless adapter, not physical OS input.
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(); menu.Close(); Pump();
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
    private static void Observe(string caseName, string stage, MainWindow window, DocumentView current,
        TextDocument oldWrapper, ControlledClipboard clipboard, ContextMenu menu, Dictionary<string, bool> availability)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-context-menu-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            caseName, stage, physicalInput = false, menu.IsOpen, menu.IsVisible,
            configuredPlacementTargetIsNull = menu.PlacementTarget is null,
            actualPopupPresent = menu.Parent is Popup,
            actualPopupChildIsMenu = menu.Parent is Popup host && ReferenceEquals(host.Child, menu),
            actualPlacementTargetIsCurrentEditor = menu.Parent is Popup popup && ReferenceEquals(popup.PlacementTarget, current),
            actualPlacementTargetOwnedByWindow = menu.Parent is Popup owned && owned.PlacementTarget is { } target
                && ReferenceEquals(TopLevel.GetTopLevel(target), window),
            focusedType = window.FocusManager!.GetFocusedElement()?.GetType().Name,
            focusedCurrentEditor = ReferenceEquals(window.FocusManager!.GetFocusedElement(), current), availability,
            currentDocumentIsOld = ReferenceEquals(current.Document, oldWrapper),
            owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            current = JsonSerializer.Deserialize<JsonElement>(Snapshot(current.Document)),
            old = JsonSerializer.Deserialize<JsonElement>(Snapshot(oldWrapper)),
            ownerSelectedText = window.Editor.SelectedText, currentSelectedText = current.SelectedText,
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            currentCanUndo = current.CanUndo, currentCanRedo = current.CanRedo,
            clipboard.ReadCalls, clipboard.WriteCalls, writtenText = clipboard.Written?.Text,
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
                try
                {
                    if (window.FocusManager?.GetFocusedElement() is MenuItem focusedItem)
                    {
                        foreach (var menu in focusedItem.GetLogicalAncestors().OfType<ContextMenu>())
                            if (menu.Parent is Popup popup && ReferenceEquals(popup.Child, menu)
                                && popup.PlacementTarget is { } target && ReferenceEquals(TopLevel.GetTopLevel(target), window))
                                menu.Close();
                        Pump();
                    }
                }
                catch (Exception error) { cleanup.Add(error); }
                foreach (var child in window.OwnedWindows.ToArray()) { try { child.Close(); } catch (Exception error) { cleanup.Add(error); } }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Should().Equal(normalStyles); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Context-menu fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Context-menu fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
