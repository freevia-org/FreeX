using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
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
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteDraftFindDialogRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task FocusedBodyFindDialogFindsAndReplacesThroughItsVisibleControls() => InWindow(window =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph(); body.Runs.Add(new Run("BODY target", DocumentEmbeddedFontTests.Formatting()));
        document.Blocks.Add(body);
        Load(window, document); Focus(window, window.Editor);
        var dialog = OpenFromKeyboard(window);
        SetFields(dialog, "target", "BODY_EDIT"); Click(dialog, FindReplaceDialogActionKind.FindNext);
        Observe("body", "after-find", window, window.Editor, window.Editor.Document);
        window.Editor.SelectedText.Should().Be("target");
        Click(dialog, FindReplaceDialogActionKind.Replace);
        Observe("body", "after-replace", window, window.Editor, window.Editor.Document);
        window.Editor.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY BODY_EDIT");
        window.Editor.CanUndo.Should().BeTrue(); window.Editor.Undo();
        window.Editor.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY target");
        window.Editor.Redo();
        window.Editor.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY BODY_EDIT");
        Click(dialog, FindReplaceDialogActionKind.Close); dialog.IsVisible.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FocusedLiveNoteFindAndReplaceAreAcceptedImmediatelyAndUndoChronologically(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47);
        var initialOwner = Snapshot(fixture.Document);
        draft.InsertText("DIRTY target"); AssertDraft(draft, fixture, "DIRTY target");
        var ownerBefore = Snapshot(fixture.Document); var oldWrapper = draft.Document;
        draft.CanUndo.Should().BeTrue(); window.Editor.CanUndo.Should().BeTrue();
        Focus(window, draft);
        var dialog = OpenFromKeyboard(window); SetFields(dialog, "target", "NOTE_EDIT");
        Observe(Case(endnote), "before-find", window, draft, oldWrapper);
        Click(dialog, FindReplaceDialogActionKind.FindNext);
        Observe(Case(endnote), "after-find", window, draft, oldWrapper);
        draft.SelectedText.Should().Be("target", "the focused note editor owns the shell Find command");
        Snapshot(fixture.Document).Should().Be(ownerBefore);
        Click(dialog, FindReplaceDialogActionKind.Replace);
        Observe(Case(endnote), "after-replace", window, draft, oldWrapper);
        AssertDraft(draft, fixture, "DIRTY NOTE_EDIT");
        window.Editor.CanUndo.Should().BeTrue();
        window.Editor.Undo(); AssertDraft(draft, fixture, "DIRTY target");
        Snapshot(fixture.Document).Should().Be(ownerBefore);
        window.Editor.Redo(); AssertDraft(draft, fixture, "DIRTY NOTE_EDIT");
        Click(dialog, FindReplaceDialogActionKind.Close);
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("DIRTY NOTE_EDIT");
        window.Editor.CanUndo.Should().BeTrue(); window.Editor.Undo();
        Snapshot(fixture.Document).Should().Be(ownerBefore); AssertDraft(draft, fixture, "DIRTY target");
        window.Editor.Undo(); Snapshot(fixture.Document).Should().Be(initialOwner); AssertDraft(draft, fixture, string.Empty);
        window.Editor.Redo(); AssertDraft(draft, fixture, "DIRTY target");
        window.Editor.Redo(); AssertDraft(draft, fixture, "DIRTY NOTE_EDIT");
        Content(fixture.Document, endnote, 48).PlainText.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SwitchingLiveNotesPreservesAcceptedEditsAndRefusesTheOldModelessDialog(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var draft = OpenNote(window, pane, endnote, 47);
        draft.InsertText("OLD_DIRTY target"); AssertDraft(draft, fixture, "OLD_DIRTY target");
        Focus(window, draft);
        var dialog = OpenFromKeyboard(window); SetFields(dialog, "target", "WRONG_EDIT");
        var oldWrapper = draft.Document;
        draft = OpenNote(window, pane, endnote, 48);
        draft.Document.Should().NotBeSameAs(oldWrapper);
        draft.InsertText("CURRENT_DIRTY target"); AssertDraft(draft, fixture, "CURRENT_DIRTY target", 48);
        Focus(window, draft);
        var currentWrapper = draft.Document; var currentBefore = Snapshot(currentWrapper);
        var oldAfterSwitch = Snapshot(oldWrapper); var ownerBefore = Snapshot(fixture.Document);
        var canUndo = draft.CanUndo; var canRedo = draft.CanRedo;
        Observe(Case(endnote) + "-stale", "before-action", window, draft, oldWrapper);

        // Closing or disabling a stale modeless dialog is a valid refusal. If it stays actionable,
        // exercise its actual Replace All button; never retarget that old operation to the new note.
        var attempted = false;
        if (dialog.IsVisible)
        {
            var action = ActionButton(dialog, FindReplaceDialogActionKind.ReplaceAll);
            if (action.IsEnabled)
            {
                attempted = true; action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
        }
        Observe(Case(endnote) + "-stale", "after-action", window, draft, oldWrapper, attempted);
        draft.Document.Should().BeSameAs(currentWrapper);
        Snapshot(currentWrapper).Should().Be(currentBefore);
        draft.CanUndo.Should().Be(canUndo); draft.CanRedo.Should().Be(canRedo);
        Snapshot(oldWrapper).Should().Be(oldAfterSwitch,
            "this compares only the stale action, not an unpromised draft persistence policy across switching notes");
        Snapshot(fixture.Document).Should().Be(ownerBefore); window.Editor.CanUndo.Should().BeTrue();
        AssertDraft(draft, fixture, "CURRENT_DIRTY target", 48);
        if (dialog.IsVisible) Click(dialog, FindReplaceDialogActionKind.Close);
        Content(fixture.Document, endnote, 48).PlainText.Should().Be("CURRENT_DIRTY target");
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("OLD_DIRTY target");
        window.Editor.Undo(); Content(fixture.Document, endnote, 48).PlainText.Should().BeEmpty();
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("OLD_DIRTY target");
        window.Editor.Undo(); Content(fixture.Document, endnote, 47).PlainText.Should().BeEmpty();
        window.Editor.Redo(); Content(fixture.Document, endnote, 47).PlainText.Should().Be("OLD_DIRTY target");
        window.Editor.Redo(); AssertDraft(draft, fixture, "CURRENT_DIRTY target", 48);
    });

    private sealed record NoteFixture(TextDocument Document, NoteReferenceMarkKind Kind,
        RunFormatting Typing, RunFormatting Marker, string BodyPlainText);

    private static NoteFixture CreateNotes(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph(); body.Runs.Add(new Run("BODY target", DocumentEmbeddedFontTests.Formatting()));
        document.Blocks.Add(body);
        var typing = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        document.Styles["MarkerCharacter"] = new DocumentStyle
        { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = marker };
        var options = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        options.StartAt = 23; options.NumberFormat = NoteNumberFormat.Decimal;
        foreach (var id in new[] { 47, 48 })
        {
            body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
            var note = new Paragraph { MarkFormatting = typing };
            note.Runs.Add(new Run(string.Empty, marker) { NoteReferenceMark = kind, StyleId = "MarkerCharacter" });
            if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { note } });
            else document.Footnotes.Add(id, new Footnote(id) { Content = { note } });
        }
        return new NoteFixture(document, kind, typing, marker, body.PlainText);
    }

    private static Paragraph Content(TextDocument document, bool endnote, int id) =>
        (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();

    private static void AssertDraft(DocumentView draft, NoteFixture fixture, string text, int id = 47)
    {
        var paragraph = draft.Document.Blocks.OfType<Paragraph>().Single();
        paragraph.PlainText.Should().Be(text); paragraph.MarkFormatting.Should().Be(fixture.Typing);
        Content(fixture.Document, fixture.Kind == NoteReferenceMarkKind.Endnote, id).Should().BeEquivalentTo(paragraph,
            "Find/Replace edits must be live in the accepted owner note");
        fixture.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be(fixture.BodyPlainText);
        paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind);
        paragraph.Runs[0].Text.Should().BeEmpty(); paragraph.Runs[0].Formatting.Should().Be(fixture.Marker);
        paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter");
        paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
        paragraph.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.Formatting == fixture.Typing
            && run.StyleId == null && run.NoteReferenceMark == null);
    }

    private static DocumentView OpenNote(MainWindow window, NotesPane pane, bool endnote, int id)
    {
        pane.ShowAndSelect(!endnote, id); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        pane.IsVisible.Should().BeTrue();
        pane.GetVisualDescendants().OfType<Button>()
            .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
        var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue(); draft.ShowRuler = false;
        return draft;
    }

    private static void Load(MainWindow window, TextDocument document)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        window.Editor.IsVisible.Should().BeTrue();
    }

    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue();
        TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }

    private static FindReplaceDialog OpenFromKeyboard(MainWindow window)
    {
        var modifiers = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPress(Key.F, modifiers, PhysicalKey.F, null);
        window.KeyRelease(Key.F, RawInputModifiers.None, PhysicalKey.F, null);
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        var dialog = window.OwnedWindows.OfType<FindReplaceDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window);
        dialog.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        return dialog;
    }

    private static void SetFields(FindReplaceDialog dialog, string find, string replacement)
    {
        Field(FindReplaceDialogFieldKind.Find).Text = find;
        Field(FindReplaceDialogFieldKind.Replace).Text = replacement;
        TextBox Field(FindReplaceDialogFieldKind kind)
        {
            var id = FindReplaceDialogPlanner.Surface.Field(kind).AutomationId;
            var field = dialog.GetLogicalDescendants().OfType<TextBox>()
                .Distinct<TextBox>(ReferenceEqualityComparer.Instance)
                .Single(control => AutomationProperties.GetAutomationId(control) == id);
            field.IsVisible.Should().BeTrue(); field.IsEnabled.Should().BeTrue();
            dialog.GetVisualDescendants().OfType<TextBox>().Should().Contain(field);
            return field;
        }
    }

    private static Button ActionButton(FindReplaceDialog dialog, FindReplaceDialogActionKind kind)
    {
        var id = FindReplaceDialogPlanner.Surface.Actions.Single(action => action.Kind == kind).AutomationId;
        var button = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(control => AutomationProperties.GetAutomationId(control) == id);
        button.IsVisible.Should().BeTrue(); dialog.GetVisualDescendants().OfType<Button>().Should().Contain(button);
        return button;
    }

    private static void Click(FindReplaceDialog dialog, FindReplaceDialogActionKind kind)
    {
        var button = ActionButton(dialog, kind); button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
    }

    private static string Case(bool endnote) => endnote ? "endnote" : "footnote";
    private static object ParagraphState(Paragraph paragraph) => new
    {
        paragraph.PlainText, paragraph.MarkFormatting, paragraph.StyleId,
        runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId,
            run.NoteReferenceMark, run.FootnoteId, run.EndnoteId }).ToArray(),
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.OfType<Paragraph>().Select(ParagraphState).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new
        { pair.Key, paragraphs = pair.Value.Content.Select(ParagraphState).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new
        { pair.Key, paragraphs = pair.Value.Content.Select(ParagraphState).ToArray() }).ToArray(),
    });

    private static void Observe(string caseName, string stage, MainWindow window, DocumentView current,
        TextDocument oldWrapper, bool? attempted = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-find-dialog-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            caseName, stage, attempted,
            owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            current = JsonSerializer.Deserialize<JsonElement>(Snapshot(current.Document)),
            old = JsonSerializer.Deserialize<JsonElement>(Snapshot(oldWrapper)),
            ownerSelectedText = window.Editor.SelectedText, currentSelectedText = current.SelectedText,
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            currentCanUndo = current.CanUndo, currentCanRedo = current.CanRedo,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current
            ?? throw new InvalidOperationException("The normal Skia test application must be initialized.");
        var priorStyles = application.Styles.ToArray(); var normalApplicationStyles = priorStyles;
        var fluent = new FluentTheme(); MainWindow? window = null;
        Exception? primaryError = null; var cleanupErrors = new List<Exception>();
        application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue();
            theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1400, Height = 1000 };
            window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            window.IsVisible.Should().BeTrue();
            // Normal renderer popup styles belong to this fresh PerTest app; only Fluent belongs here.
            var startedStyles = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray();
            startedStyles.Take(priorStyles.Length).Should().Equal(priorStyles); normalApplicationStyles = startedStyles;
            action(window);
        }
        catch (Exception error) { primaryError = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray())
                { try { child.Close(); } catch (Exception error) { cleanupErrors.Add(error); } }
                try { window.Close(); Dispatcher.UIThread.RunJobs(); } catch (Exception error) { cleanupErrors.Add(error); }
            }
            try { application.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanupErrors.Add(error); }
            try { application.Styles.Should().Equal(normalApplicationStyles); } catch (Exception error) { cleanupErrors.Add(error); }
        }
        if (primaryError is not null && cleanupErrors.Count > 0)
            throw new AggregateException("The Find fixture and cleanup both failed.", new[] { primaryError }.Concat(cleanupErrors));
        if (primaryError is not null) ExceptionDispatchInfo.Capture(primaryError).Throw();
        if (cleanupErrors.Count > 0) throw new AggregateException("The Find fixture cleanup failed.", cleanupErrors);
    }, CancellationToken.None);
}
