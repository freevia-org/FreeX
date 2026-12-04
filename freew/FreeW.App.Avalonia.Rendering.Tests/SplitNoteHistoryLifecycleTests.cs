using System.Runtime.ExceptionServices;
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
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>One document's chronological history across its normal body, split view and live note.</summary>
public sealed class SplitNoteHistoryLifecycleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteFocusedShellHistoryReplaysBodyThenSplitThenNoteInExactChronologicalOrder(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var split = OpenSplit(window);
        var original = Snapshot(fixture.Document);
        Replace(window, window.Editor, "BODY_TOKEN", "BODY_EDIT");
        var afterBody = Snapshot(fixture.Document);
        Replace(window, split, "SPLIT_TOKEN", "SPLIT_EDIT");
        var afterSplit = Snapshot(fixture.Document);
        var note = OpenNote(window, endnote);
        note.InsertText("NOTE_EDIT"); Pump();
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("NOTE_EDIT");
        var afterNote = Snapshot(fixture.Document);
        AssertState(window, fixture, endnote, afterNote);

        var undoStates = new[] { afterSplit, afterBody, original };
        for (var index = 0; index < undoStates.Length; index++)
        {
            Focus(window, note);
            Observe(endnote, "chronology-before-undo-" + index, window, split, note);
            HistoryKey(window, redo: false);
            Observe(endnote, "chronology-after-undo-" + index, window, split, note);
            AssertState(window, fixture, endnote, undoStates[index]);
        }
        window.Editor.CanUndo.Should().BeFalse(); split.CanUndo.Should().BeFalse(); note.CanUndo.Should().BeFalse();
        var redoStates = new[] { afterBody, afterSplit, afterNote };
        for (var index = 0; index < redoStates.Length; index++)
        {
            Focus(window, note);
            HistoryKey(window, redo: true);
            Observe(endnote, "chronology-after-redo-" + index, window, split, note);
            AssertState(window, fixture, endnote, redoStates[index]);
        }
        window.Editor.CanRedo.Should().BeFalse(); split.CanRedo.Should().BeFalse(); note.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ClosingAndReopeningSplitRetainsItsEditInPrimaryAndNoteHistory(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var original = Snapshot(fixture.Document);
        var closedSplit = OpenSplit(window);
        Replace(window, closedSplit, "SPLIT_TOKEN", "SPLIT_EDIT");
        var afterSplit = Snapshot(fixture.Document);
        ToggleSplit(window);
        TopLevel.GetTopLevel(closedSplit).Should().BeNull();
        Snapshot(window.Editor.Document).Should().Be(afterSplit);
        var reopenedSplit = OpenSplit(window); reopenedSplit.Should().NotBeSameAs(closedSplit);
        var note = OpenNote(window, endnote); Focus(window, note);
        Observe(endnote, "reopen-before-note-undo", window, reopenedSplit, note);
        HistoryKey(window, redo: false);
        Observe(endnote, "reopen-after-note-undo", window, reopenedSplit, note);
        AssertState(window, fixture, endnote, original);

        Focus(window, window.Editor); HistoryKey(window, redo: true);
        AssertState(window, fixture, endnote, afterSplit);
        Focus(window, reopenedSplit); HistoryKey(window, redo: false);
        AssertState(window, fixture, endnote, original);
        Content(fixture.Document, endnote, 47).PlainText.Should().BeEmpty();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EditingAnotherCurrentPaneClearsTheSameDocumentRedoChain(bool endnote) => InWindow(window =>
    {
        var fixture = CreateNotes(endnote); Load(window, fixture.Document);
        var split = OpenSplit(window);
        Replace(window, split, "SPLIT_TOKEN", "SPLIT_EDIT");
        var afterSplit = Snapshot(fixture.Document);
        var note = OpenNote(window, endnote); Focus(window, note); note.InsertText("NOTE_EDIT"); Pump();
        Content(fixture.Document, endnote, 47).PlainText.Should().Be("NOTE_EDIT");
        Focus(window, note); HistoryKey(window, redo: false);
        AssertState(window, fixture, endnote, afterSplit);
        window.Editor.CanRedo.Should().BeTrue(); note.CanRedo.Should().BeTrue();

        Replace(window, split, "SPLIT_EDIT", "SPLIT_NEXT");
        var afterNewEdit = Snapshot(fixture.Document);
        Body(fixture.Document, 1).PlainText.Should().Be("SPLIT_NEXT tail");
        Content(fixture.Document, endnote, 47).PlainText.Should().BeEmpty();
        Observe(endnote, "redo-invalidation-before-target-assertions", window, split, note);
        window.Editor.CanRedo.Should().BeFalse(); split.CanRedo.Should().BeFalse(); note.CanRedo.Should().BeFalse();
        Focus(window, note); HistoryKey(window, redo: true);
        AssertState(window, fixture, endnote, afterNewEdit);
    });

    private sealed record NoteFixture(TextDocument Document, object Note, object UntouchedNote,
        NoteReferenceMarkKind Kind, RunFormatting Typing, RunFormatting Marker, string UntouchedState);

    private static NoteFixture CreateNotes(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var typing = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var body = new Paragraph(); body.Runs.Add(new Run("BODY_TOKEN tail", typing)); document.Blocks.Add(body);
        var split = new Paragraph(); split.Runs.Add(new Run("SPLIT_TOKEN tail", typing)); document.Blocks.Add(split);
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
        return new NoteFixture(document, Owner(document, endnote, 47), Owner(document, endnote, 48),
            kind, typing, marker, JsonSerializer.Serialize(ParagraphState(Content(document, endnote, 48))));
    }

    private static object Owner(TextDocument document, bool endnote, int id) =>
        endnote ? document.Endnotes[id] : document.Footnotes[id];
    private static Paragraph Content(TextDocument document, bool endnote, int id) =>
        (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();
    private static Paragraph Body(TextDocument document, int index) => document.Blocks[index].Should().BeOfType<Paragraph>().Which;

    private static void AssertState(MainWindow window, NoteFixture fixture, bool endnote, string expected)
    {
        window.Editor.Document.Should().BeSameAs(fixture.Document);
        Owner(fixture.Document, endnote, 47).Should().BeSameAs(fixture.Note);
        Owner(fixture.Document, endnote, 48).Should().BeSameAs(fixture.UntouchedNote);
        Snapshot(fixture.Document).Should().Be(expected);
        var paragraph = Content(fixture.Document, endnote, 47);
        paragraph.MarkFormatting.Should().Be(fixture.Typing);
        paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
        paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind);
        paragraph.Runs[0].Text.Should().BeEmpty(); paragraph.Runs[0].Formatting.Should().Be(fixture.Marker);
        paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter");
        JsonSerializer.Serialize(ParagraphState(Content(fixture.Document, endnote, 48))).Should().Be(fixture.UntouchedState);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var current = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        JsonSerializer.Serialize(ParagraphState(current.Document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which))
            .Should().Be(JsonSerializer.Serialize(ParagraphState(paragraph)));
    }

    private static void Replace(MainWindow window, DocumentView view, string before, string after)
    {
        view.FindNext(before).Should().BeTrue(); view.SelectedText.Should().Be(before);
        Focus(window, view); view.InsertText(after); Pump();
        view.Document.Should().BeSameAs(window.Editor.Document);
        view.Document.PlainText.Should().Contain(after).And.NotContain(before);
    }

    private static DocumentView OpenNote(MainWindow window, bool endnote)
    {
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(!endnote, 47); window.UpdateLayout(); Pump(); pane.IsVisible.Should().BeTrue();
        var note = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        note.ShowRuler = false; note.IsVisible.Should().BeTrue(); note.IsEnabled.Should().BeTrue();
        Focus(window, note); note.GetCaretFormatting().Run.FontSizePt.Should().Be(20);
        return note;
    }

    private static DocumentView OpenSplit(MainWindow window)
    {
        ToggleSplit(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var split = window.GetVisualDescendants().OfType<DocumentView>().Single(editor => !ReferenceEquals(editor, window.Editor)
            && editor.IsVisible && !editor.GetVisualAncestors().Contains(pane));
        split.Document.Should().BeSameAs(window.Editor.Document); return split;
    }

    private static void ToggleSplit(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>()
            .Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "view")));
        tabs.ApplyTemplate();
        var presenter = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        presenter.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, "W").Should().BeTrue(); Pump(); window.UpdateLayout(); Pump();
        tabs.SelectedItem.Should().BeSameAs(tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "view")));
        var button = window.GetVisualDescendants().OfType<ToggleButton>().Single(item => Equals(item.Tag, "freew.split-window") && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); window.UpdateLayout(); Pump();
    }

    private static void Load(MainWindow window, TextDocument document)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Pump();
        Body(document, 0).PlainText.Should().Be("BODY_TOKEN tail4748"); Body(document, 1).PlainText.Should().Be("SPLIT_TOKEN tail");
        window.Editor.CanUndo.Should().BeFalse();
    }

    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }

    private static void HistoryKey(Window window, bool redo)
    {
        var mac = OperatingSystem.IsMacOS();
        var modifiers = mac ? RawInputModifiers.Meta : RawInputModifiers.Control;
        if (redo && mac) modifiers |= RawInputModifiers.Shift;
        var key = redo && !mac ? Key.Y : Key.Z;
        var physicalKey = redo && !mac ? PhysicalKey.Y : PhysicalKey.Z;
        // Normal headless window dispatch, not a physical OS keyboard claim.
        window.KeyPress(key, modifiers, physicalKey, null);
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, null); Pump();
    }

    private static object ParagraphState(Paragraph paragraph) => new
    {
        paragraph.PlainText, paragraph.Formatting, paragraph.MarkFormatting, paragraph.StyleId,
        runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark,
            run.FootnoteId, run.EndnoteId, run.Revision, run.FormatRevision }).ToArray(),
    };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<Paragraph>().Select(ParagraphState).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark,
            content = pair.Value.Content.Select(ParagraphState).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark,
            content = pair.Value.Content.Select(ParagraphState).ToArray() }).ToArray(),
        document.FootnoteNumbering, document.EndnoteNumbering,
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
        markerStyle = document.Styles["MarkerCharacter"].Run,
    });

    private static void Observe(bool endnote, string stage, MainWindow window, DocumentView split, DocumentView note)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, (endnote ? "endnote-" : "footnote-") + "split-history-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            stage, physicalInput = false, owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            splitCanUndo = split.CanUndo, splitCanRedo = split.CanRedo, noteCanUndo = note.CanUndo, noteCanRedo = note.CanRedo,
            note.SelectedText, noteFocused = ReferenceEquals(window.FocusManager!.GetFocusedElement(), note),
            currentNote = note.Document.Blocks.Cast<Paragraph>().Select(ParagraphState).ToArray(),
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var priorStyles = application.Styles.ToArray(); var normalStyles = priorStyles; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue();
            theme.Should().BeOfType<ControlTheme>();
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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Split-note fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Split-note fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
