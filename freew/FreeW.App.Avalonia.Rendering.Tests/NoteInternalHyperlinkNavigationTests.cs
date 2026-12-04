using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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

public sealed class NoteInternalHyperlinkNavigationTests
{
    private const string Destination = "CanonicalDestination";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task NoteInternalLinkNavigatesToItsCanonicalOwnerWithoutEditing(bool endnote, bool readOnly) => InWindow(window =>
    {
        var document = CreateDocument(endnote); Load(window, document);
        if (readOnly) window.Editor.SetProtection(ProtectionMode.ReadOnly);
        window.Editor.IsEditingLocked.Should().Be(readOnly);
        // The canonical bookmark exists and is navigable independently of the note projection.
        window.Editor.GoToBookmark(Destination).Should().BeTrue();
        SelectFirstDestinationCharacter(window, window.Editor);
        Select(window, window.Editor, "BODY_TRAP");
        var note = OpenNote(window, endnote); Select(window, note, "NOTE_ANCHOR");
        note.IsEditingLocked.Should().Be(readOnly);
        AssertAnchor(note); var before = Snapshot(document); var noteBefore = Snapshot(note.Document);
        var bodyCanUndo = window.Editor.CanUndo; var bodyCanRedo = window.Editor.CanRedo;
        var externalEvents = 0; note.HyperlinkActivated += _ => externalEvents++;
        Observe(window, note, endnote, readOnly ? "readonly-before" : "editable-before");

        var followed = note.FollowHyperlinkAtCaret(); Pump();
        Observe(window, note, endnote, readOnly ? "readonly-after" : "editable-after", followed);

        followed.Should().BeTrue("the note's anchor names a bookmark in its accepted owner document");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(window.Editor);
        SelectFirstDestinationCharacter(window, window.Editor);
        externalEvents.Should().Be(0, "an internal anchor must not launch an external URI");
        Snapshot(document).Should().Be(before); Snapshot(note.Document).Should().Be(noteBefore);
        window.Editor.CanUndo.Should().Be(bodyCanUndo); window.Editor.CanRedo.Should().Be(bodyCanRedo);
        AssertMarker(note.Document, endnote);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StaleSameIdNoteOwnerCannotNavigateThroughItsOldProjection(bool endnote) => InWindow(window =>
    {
        var document = CreateDocument(endnote); Load(window, document);
        var note = OpenNote(window, endnote); Select(window, note, "NOTE_ANCHOR"); AssertAnchor(note);
        var projection = note.Document;
        object oldOwner = endnote ? document.Endnotes[47] : document.Footnotes[47];
        var replacement = CreateNoteParagraph(endnote, "REPLACEMENT_NOTE");
        if (endnote) document.Endnotes[47] = new Endnote(47) { Content = { replacement } };
        else document.Footnotes[47] = new Footnote(47) { Content = { replacement } };
        object newOwner = endnote ? document.Endnotes[47] : document.Footnotes[47];
        newOwner.Should().NotBeSameAs(oldOwner);
        note.Document.Should().BeSameAs(projection);
        Bookmarks.FindLocation(document, Destination).Should().NotBeNull();
        var before = Snapshot(document); var projectionBefore = Snapshot(projection);
        var bodySelected = window.Editor.SelectedText; var noteSelected = note.SelectedText;
        var externalEvents = 0; note.HyperlinkActivated += _ => externalEvents++;
        Observe(window, note, endnote, "stale-before");

        var followed = note.FollowHyperlinkAtCaret(); Pump();
        Observe(window, note, endnote, "stale-after", followed);

        followed.Should().BeFalse("an equal numeric ID does not make a replaced accepted note object current");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(note);
        window.Editor.SelectedText.Should().Be(bodySelected); note.SelectedText.Should().Be(noteSelected);
        Snapshot(document).Should().Be(before); Snapshot(projection).Should().Be(projectionBefore);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
        externalEvents.Should().Be(0);
    });

    [Fact]
    public Task SplitInternalLinkNavigatesItsOwnCaretAndLeavesThePrimarySelectionIntact() => InWindow(window =>
    {
        var document = CreateDocument(false); Load(window, document);
        SelectTab(window, "view", "W");
        var button = window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(item => Equals(item.Tag, "freew.split-window") && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(); window.UpdateLayout(); Pump();
        var split = window.GetVisualDescendants().OfType<DocumentView>()
            .Single(editor => !ReferenceEquals(editor, window.Editor) && editor.IsVisible);
        split.Document.Should().BeSameAs(document); Select(window, split, "SPLIT_ANCHOR"); AssertAnchor(split);
        window.Editor.SelectedText.Should().Be("BODY_TRAP"); var before = Snapshot(document);
        var externalEvents = 0; split.HyperlinkActivated += _ => externalEvents++;
        Observe(window, split, false, "split-before");

        var followed = split.FollowHyperlinkAtCaret(); Pump();
        Observe(window, split, false, "split-after", followed);

        followed.Should().BeTrue(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(split);
        SelectFirstDestinationCharacter(window, split);
        window.Editor.SelectedText.Should().Be("BODY_TRAP"); Snapshot(document).Should().Be(before);
        split.CanUndo.Should().BeFalse(); split.CanRedo.Should().BeFalse(); externalEvents.Should().Be(0);
    });

    private static RunFormatting TextFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 20, ColorHex = "#235F91" };
    private static RunFormatting MarkerFormat => DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
    private static TextDocument CreateDocument(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("MarkerCharacter", new DocumentStyle { Id = "MarkerCharacter", Name = "Marker", Type = StyleType.Character, Run = MarkerFormat });
        document.Blocks.Add(LiteralParagraph("BODY_TRAP"));
        var split = new Paragraph { MarkFormatting = TextFormat };
        split.Runs.Add(new Run("SPLIT_ANCHOR", TextFormat) { HyperlinkAnchor = Destination }); document.Blocks.Add(split);
        document.Blocks.Add(DestinationParagraph());
        var reference = new Paragraph("references "); reference.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47)); document.Blocks.Add(reference);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        if (endnote) document.Endnotes.Add(47, new Endnote(47) { Content = { CreateNoteParagraph(true, "NOTE_ANCHOR") } });
        else document.Footnotes.Add(47, new Footnote(47) { Content = { CreateNoteParagraph(false, "NOTE_ANCHOR") } });
        return document;
    }
    private static Paragraph LiteralParagraph(string text)
    {
        var paragraph = new Paragraph { MarkFormatting = TextFormat };
        paragraph.Runs.Add(new Run(text, TextFormat)); return paragraph;
    }
    private static Paragraph DestinationParagraph()
    {
        var paragraph = LiteralParagraph("DESTINATION"); paragraph.BookmarkName = Destination; return paragraph;
    }
    private static Paragraph CreateNoteParagraph(bool endnote, string text)
    {
        var paragraph = new Paragraph { MarkFormatting = TextFormat };
        paragraph.Runs.Add(new Run(string.Empty, MarkerFormat) { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote, StyleId = "MarkerCharacter" });
        paragraph.Runs.Add(new Run(text, TextFormat) { HyperlinkAnchor = Destination }); return paragraph;
    }
    private static void AssertMarker(TextDocument projection, bool endnote)
    {
        var paragraph = projection.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        paragraph.Runs[0].Text.Should().BeEmpty(); paragraph.Runs[0].NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
        paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter"); paragraph.Runs[0].Formatting.Should().Be(MarkerFormat);
    }
    private static void AssertAnchor(DocumentView editor)
    {
        editor.HyperlinksAtCaret().Should().ContainSingle().Which.Anchor.Should().Be(Destination);
        editor.HyperlinkTargetAtCaret().Should().Be("#" + Destination);
    }
    private static void Load(MainWindow window, TextDocument document)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Pump(); Select(window, window.Editor, "BODY_TRAP");
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
    }
    private static DocumentView OpenNote(MainWindow window, bool endnote)
    {
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(!endnote, 47); window.UpdateLayout(); Pump();
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.ShowRuler = false;
        AssertMarker(editor.Document, endnote);
        editor.SelectAllText(); editor.SelectedText.Should().Be("23NOTE_ANCHOR", "the source ID 47 is displayed using the owner's semantic number");
        return editor;
    }
    private static void Select(MainWindow window, DocumentView editor, string text)
    {
        editor.FindNext(text).Should().BeTrue(); editor.SelectedText.Should().Be(text); Focus(window, editor);
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void SelectFirstDestinationCharacter(MainWindow window, DocumentView editor)
    {
        window.KeyPress(Key.Right, RawInputModifiers.Shift, PhysicalKey.ArrowRight, null);
        window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null); Pump();
        editor.SelectedText.Should().Be("D", "following the bookmark parks at the destination's beginning");
        editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph
            .Should().BeSameAs(editor.Document.Blocks[2]);
    }
    private static void SelectTab(MainWindow window, string id, string keyTip)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        Pump(); window.UpdateLayout(); Pump(); AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue();
        Pump(); window.UpdateLayout(); Pump(); tabs.SelectedItem.Should().BeSameAs(tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)));
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<Paragraph>().ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.ToArray() }).ToArray(),
        document.DefaultRun, document.DefaultParagraph, document.FootnoteNumbering, document.EndnoteNumbering,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
    });
    private static void Observe(MainWindow window, DocumentView editor, bool endnote, string stage, bool? followed = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, (endnote ? "endnote-" : "footnote-") + "internal-follow-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            stage, followed, physicalInput = false, owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            current = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)), editor.SelectedText,
            bodySelection = window.Editor.SelectedText, focusedType = window.FocusManager!.GetFocusedElement()?.GetType().Name,
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current ?? throw new InvalidOperationException("Normal Skia app is required.");
        var prior = app.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); app.Styles.Add(fluent);
        try
        {
            app.TryGetResource(typeof(TabControl), app.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1920, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            normal = app.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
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
            try { app.Styles.Remove(fluent).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
            try { app.Styles.Should().Equal(normal); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Follow fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Follow fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
