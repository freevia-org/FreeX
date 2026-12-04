using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteParagraphDialogRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task VisibleParagraphDialogSeedsAndAppliesOnlyItsCurrentStoryWithOwnerHistory(string surface) => InWindow(window =>
    {
        var fixture = CreateDocument(surface == "endnote"); Load(window, fixture);
        var editor = surface == "split" ? OpenSplit(window)
            : surface is "footnote" or "endnote" ? OpenNote(window, fixture.Endnote) : window.Editor;
        var originalWord = surface == "body" ? "BODY_TARGET" : surface == "split" ? "SPLIT_TARGET" : "NOTE_TARGET";
        Paragraph Current() => surface == "body" ? Body(fixture.Document, 0)
            : surface == "split" ? Body(fixture.Document, 1) : Content(fixture.Document, fixture.Endnote, 47);
        Select(window, editor, originalWord);
        var original = Snapshot(fixture.Document);
        editor.InsertText("TYPED_TARGET"); Pump();
        Current().PlainText.Should().Be("TYPED_TARGET tail");
        Select(window, editor, "TYPED_TARGET");
        var before = Snapshot(fixture.Document); var beforeFormat = Current().Formatting;
        var unrelatedAndRaw = Snapshot(fixture.Document, Current());
        Observe(surface, "before-open", window, editor);
        var dialog = OpenDialog(window);
        Observe(surface, "dialog-open-before-seed-assertions", window, editor, dialog);
        AssertSeeds(dialog, beforeFormat);
        SetFields(dialog);
        ClickDialog(dialog, accept: true); Pump();
        Observe(surface, "after-ok-before-target-assertions", window, editor);
        var expected = beforeFormat with { IndentLeftPt = 42, SpaceBeforePt = 14 };
        Current().Formatting.Should().Be(expected, "OK must change the paragraph that supplied the dialog seed");
        AssertAuthorship(window, fixture, Current(), "TYPED_TARGET tail", unrelatedAndRaw);
        var accepted = Snapshot(fixture.Document);
        window.Editor.Undo(); Pump();
        Current().Formatting.Should().Be(beforeFormat);
        (Snapshot(fixture.Document) == before).Should().BeTrue("one owner Undo restores only dialog paragraph properties");
        window.Editor.Redo(); Pump();
        Current().Formatting.Should().Be(expected);
        (Snapshot(fixture.Document) == accepted).Should().BeTrue();
        AssertAuthorship(window, fixture, Current(), "TYPED_TARGET tail", unrelatedAndRaw);
        window.Editor.Undo(); Pump(); window.Editor.Undo(); Pump();
        (Snapshot(fixture.Document) == original).Should().BeTrue("earlier typing remains next in the common owner chronology");
        window.Editor.Redo(); Pump(); window.Editor.Redo(); Pump();
        (Snapshot(fixture.Document) == accepted).Should().BeTrue();
        window.Editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CancelPreservesNoteBodyRawAuthorshipAndExistingRedo(bool endnote) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote); Load(window, fixture); PrimeRedo(window, fixture);
        var editor = OpenNote(window, endnote); Select(window, editor, "NOTE_TARGET");
        var before = Snapshot(fixture.Document); var wrapper = Snapshot(editor.Document);
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        var expectedSeed = Content(fixture.Document, endnote, 47).Formatting;
        var dialog = OpenDialog(window);
        var seed = CaptureSeeds(dialog);
        Observe(Name(endnote, "cancel"), "dialog-open", window, editor, dialog);
        SetFields(dialog); ClickDialog(dialog, accept: false); Pump();
        Observe(Name(endnote, "cancel"), "after-cancel-before-target-assertions", window, editor);
        (Snapshot(fixture.Document) == before).Should().BeTrue();
        (Snapshot(editor.Document) == wrapper).Should().BeTrue();
        window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        editor.SelectedText.Should().Be("NOTE_TARGET"); window.Editor.SelectedText.Should().Be("BODY_TARGET");
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        seed.Should().Equal(ExpectedSeeds(expectedSeed));
        window.Editor.Redo(); Pump(); Body(fixture.Document, 0).PlainText.Should().Be("BODY_HISTORY tail");
    });

    [Theory]
    [InlineData(false, "switch")]
    [InlineData(true, "replace")]
    public Task DelayedParagraphDialogRefusesANoteSwitchOrCanonicalOwnerReplacement(bool endnote, string invalidation) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote); Load(window, fixture); PrimeRedo(window, fixture);
        var editor = OpenNote(window, endnote); Select(window, editor, "NOTE_TARGET");
        var oldProjection = editor.Document; var originalNote = Owner(fixture.Document, endnote, 47);
        var originalNoteState = JsonSerializer.Serialize(ParagraphState(Content(fixture.Document, endnote, 47)));
        var dialog = OpenDialog(window); SetFields(dialog);
        Observe(Name(endnote, invalidation), "dialog-open-before-invalidation", window, editor, dialog);
        if (invalidation == "switch")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(!endnote, 48); window.UpdateLayout(); Pump();
            editor.Document.Should().NotBeSameAs(oldProjection);
        }
        else
        {
            // No pane refresh: wrapper identity alone cannot detect this canonical owner change.
            var replacement = new Paragraph { Formatting = Content(fixture.Document, endnote, 47).Formatting };
            replacement.Runs.Add(new Run(string.Empty, fixture.Marker) { NoteReferenceMark = fixture.Kind, StyleId = "MarkerCharacter" });
            replacement.Runs.Add(new Run("REPLACEMENT", DocumentEmbeddedFontTests.Formatting()));
            if (endnote) fixture.Document.Endnotes[47] = new Endnote(47) { Content = { replacement } };
            else fixture.Document.Footnotes[47] = new Footnote(47) { Content = { replacement } };
            editor.Document.Should().BeSameAs(oldProjection);
        }
        var before = Snapshot(fixture.Document); var oldWrapper = Snapshot(oldProjection);
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        Observe(Name(endnote, invalidation), "invalidated-before-ok", window, editor, dialog, oldProjection);
        if (dialog.IsVisible) ClickDialog(dialog, accept: true);
        else window.OwnedWindows.Should().NotContain(dialog);
        Pump(); Observe(Name(endnote, invalidation), "after-ok-before-target-assertions", window, editor, oldProjection: oldProjection);
        (Snapshot(fixture.Document) == before).Should().BeTrue("a delayed dialog must not follow another note or retry the stale body selection");
        (Snapshot(oldProjection) == oldWrapper).Should().BeTrue("a detached projection must not receive the delayed edit");
        var originalContent = endnote ? ((Endnote)originalNote).Content : ((Footnote)originalNote).Content;
        (JsonSerializer.Serialize(ParagraphState(originalContent.Single())) == originalNoteState).Should().BeTrue();
        window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        window.Editor.Redo(); Pump(); Body(fixture.Document, 0).PlainText.Should().Be("BODY_HISTORY tail");
    });

    [Theory]
    [InlineData("selection")]
    [InlineData("paragraph")]
    [InlineData("readonly")]
    public Task CancelRefocusesTheSameLiveNoteAfterSelectionGenerationOrProtectionChanges(string change) => InWindow(window =>
    {
        var fixture = CreateDocument(false); Load(window, fixture); PrimeRedo(window, fixture);
        var editor = OpenNote(window, false); Select(window, editor, "NOTE_TARGET");
        var projection = editor.Document; var protection = window.Editor.Protection;
        var beforeExternal = Snapshot(fixture.Document); var dialog = OpenDialog(window);
        try
        {
            if (change == "selection") { editor.FindNext("tail").Should().BeTrue(); editor.SelectedText.Should().Be("tail"); }
            else if (change == "paragraph") { editor.SetAlignment(TextAlignment.Center); Pump(); Content(fixture.Document, false, 47).Formatting.Alignment.Should().Be(TextAlignment.Center); }
            else { window.Editor.SetProtection(ProtectionMode.ReadOnly); window.Editor.IsEditingLocked.Should().BeTrue(); }
            var afterExternal = Snapshot(fixture.Document); var wrapper = Snapshot(projection); var selected = editor.SelectedText;
            var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo; var currentProtection = window.Editor.Protection;
            Observe("footnote-cancel-" + change, "after-external-before-cancel", window, editor, dialog);
            ClickDialog(dialog, accept: false); Pump();
            Observe("footnote-cancel-" + change, "after-cancel-before-target", window, editor);
            (Snapshot(fixture.Document) == afterExternal).Should().BeTrue(); (Snapshot(projection) == wrapper).Should().BeTrue();
            editor.Document.Should().BeSameAs(projection); Owner(fixture.Document, false, 47).Should().BeSameAs(fixture.Note);
            editor.SelectedText.Should().Be(selected); window.Editor.Protection.Should().Be(currentProtection);
            window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
            editor.IsEnabled.Should().BeTrue("read-only notes still support navigation and focus");
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            if (change == "paragraph")
            {
                window.Editor.Undo(); Pump(); (Snapshot(fixture.Document) == beforeExternal).Should().BeTrue();
                window.Editor.Redo(); Pump(); (Snapshot(fixture.Document) == afterExternal).Should().BeTrue();
            }
        }
        finally { if (change == "readonly") window.Editor.SetProtection(protection); }
        if (change != "paragraph")
        {
            window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
            window.Editor.Redo(); Pump(); Body(fixture.Document, 0).PlainText.Should().Be("BODY_HISTORY tail");
        }
    });

    private sealed record Fixture(TextDocument Document, bool Endnote, NoteReferenceMarkKind Kind,
        object Note, object OtherNote, RunFormatting Marker);

    private static Fixture CreateDocument(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var text = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var paragraphStyle = new DocumentStyle
        { Id = "LocalParagraph", Name = "Local paragraph", Run = text, Paragraph = ParagraphFormatting.Default };
        document.Styles.Add(paragraphStyle.Id, paragraphStyle);
        document.Styles.Add("MarkerCharacter", new DocumentStyle
        { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = marker });
        Paragraph Literal(string value, double indent)
        {
            var paragraph = new Paragraph
            {
                StyleId = paragraphStyle.Id, MarkFormatting = text,
                Formatting = ParagraphFormatting.Default with
                { Alignment = TextAlignment.Left, AlignmentIsSet = true, IndentLeftPt = indent, IndentLeftIsSet = true,
                    IndentRightPt = 6, IndentRightIsSet = true, FirstLineIndentIsSet = true,
                    SpaceBeforePt = 4, SpaceBeforeIsSet = true, SpaceAfterPt = 8, SpaceAfterIsSet = true,
                    LineSpacing = 1.25, LineSpacingIsSet = true, WidowControlIsSet = true,
                    SuppressAutoHyphensIsSet = true, SuppressLineNumbersIsSet = true, ContextualSpacing = false },
            };
            paragraph.Runs.Add(new Run(value, text)); return paragraph;
        }
        document.Blocks.Add(Literal("BODY_TARGET tail", 12));
        document.Blocks.Add(Literal("SPLIT_TARGET tail", 18));
        var references = Literal("references ", 6); document.Blocks.Add(references);
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        foreach (var id in new[] { 47, 48 })
        {
            references.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
            var paragraph = Literal(id == 47 ? "NOTE_TARGET tail" : "UNRELATED_NOTE", id == 47 ? 24 : 30);
            paragraph.Runs.Insert(0, new Run(string.Empty, marker) { NoteReferenceMark = kind, StyleId = "MarkerCharacter" });
            if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { paragraph } });
            else document.Footnotes.Add(id, new Footnote(id) { Content = { paragraph } });
        }
        return new Fixture(document, endnote, kind, Owner(document, endnote, 47), Owner(document, endnote, 48), marker);
    }

    private static object Owner(TextDocument document, bool endnote, int id) =>
        endnote ? document.Endnotes[id] : document.Footnotes[id];
    private static Paragraph Content(TextDocument document, bool endnote, int id) =>
        (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();
    private static Paragraph Body(TextDocument document, int index) => document.Blocks[index].Should().BeOfType<Paragraph>().Which;

    private static void AssertAuthorship(MainWindow window, Fixture fixture, Paragraph target, string typedText, string unrelatedAndRaw)
    {
        window.Editor.Document.Should().BeSameAs(fixture.Document);
        Owner(fixture.Document, fixture.Endnote, 47).Should().BeSameAs(fixture.Note);
        Owner(fixture.Document, fixture.Endnote, 48).Should().BeSameAs(fixture.OtherNote);
        target.PlainText.Should().Be(typedText);
        (Snapshot(fixture.Document, omitFormattingFor: target) == unrelatedAndRaw).Should().BeTrue(
            "all other paragraphs, every run/raw marker, styles, numbering and font payloads must stay unchanged");
        foreach (var id in new[] { 47, 48 })
        {
            var paragraph = Content(fixture.Document, fixture.Endnote, id);
            paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
            paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind); paragraph.Runs[0].Text.Should().BeEmpty();
            paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter"); paragraph.Runs[0].Formatting.Should().Be(fixture.Marker);
        }
    }

    private static object ParagraphState(Paragraph paragraph, Paragraph? omitFormattingFor = null) => new
    {
        paragraph.PlainText, paragraph.MarkFormatting, paragraph.StyleId,
        formatting = ReferenceEquals(paragraph, omitFormattingFor) ? null : paragraph.Formatting,
        runs = paragraph.Runs.ToArray(),
    };
    private static string Snapshot(TextDocument document, Paragraph? omitFormattingFor = null) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<Paragraph>().Select(paragraph => ParagraphState(paragraph, omitFormattingFor)).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark,
            content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omitFormattingFor)).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark,
            content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omitFormattingFor)).ToArray() }).ToArray(),
        document.DefaultRun, document.DefaultParagraph, document.FootnoteNumbering, document.EndnoteNumbering,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });

    private static DocumentView OpenNote(MainWindow window, bool endnote)
    {
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        pane.ShowAndSelect(!endnote, 47); window.UpdateLayout(); Pump(); pane.IsVisible.Should().BeTrue();
        var note = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        note.IsVisible.Should().BeTrue(); note.IsEnabled.Should().BeTrue(); note.ShowRuler = false;
        return note;
    }

    private static DocumentView OpenSplit(MainWindow window)
    {
        SelectTab(window, "view");
        var splitButton = window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(control => Equals(control.Tag, "freew.split-window") && control.IsVisible);
        splitButton.IsEnabled.Should().BeTrue(); splitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(); window.UpdateLayout(); Pump();
        var split = window.GetVisualDescendants().OfType<DocumentView>()
            .Single(editor => !ReferenceEquals(editor, window.Editor) && editor.IsVisible);
        split.Document.Should().BeSameAs(window.Editor.Document); return split;
    }

    private static void SelectTab(MainWindow window, string id)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>()
            .Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        var selected = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id));
        tabs.Template.Should().NotBeNull(); tabs.ApplyTemplate();
        var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        items.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        tabs.ContainerFromIndex(tabs.Items.IndexOf(selected)).Should().BeSameAs(selected);
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, id == "home" ? "H" : "W").Should().BeTrue();
        Pump(); window.UpdateLayout(); Pump(); tabs.SelectedItem.Should().BeSameAs(selected);
        var content = selected.Content.Should().BeAssignableTo<Control>().Which;
        var host = tabs.GetVisualDescendants().OfType<ContentPresenter>().Single(item => item.Name == "PART_SelectedContentHost");
        host.Child.Should().BeSameAs(content); host.IsVisible.Should().BeTrue(); content.IsVisible.Should().BeTrue();
    }

    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }

    private static (Control Control, Action Activate) ParagraphCommand(MainWindow window, string commandId)
    {
        if (window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(control => Equals(control.Tag, commandId) && control.IsVisible) is { } button)
            return (button, () => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));

        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(control => Equals(control.Tag, "collapsed:paragraph") && control.IsVisible);
        anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue();
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump();
        flyout.IsOpen.Should().BeTrue();
        var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, commandId));
        item.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
        return (item, () =>
        {
            try { item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
            finally { flyout.Hide(); }
        });
    }


    private static void Load(MainWindow window, Fixture fixture)
    {
        window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        Select(window, window.Editor, "BODY_TARGET"); window.Editor.CanUndo.Should().BeFalse();
        fixture.Document.EmbeddedFonts.Should().NotBeEmpty();
        foreach (var id in new[] { 47, 48 })
        {
            var paragraph = Content(fixture.Document, fixture.Endnote, id);
            paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null);
            paragraph.Runs[0].NoteReferenceMark.Should().Be(fixture.Kind); paragraph.Runs[0].Text.Should().BeEmpty();
            paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter"); paragraph.Runs[0].Formatting.Should().Be(fixture.Marker);
            paragraph.MarkFormatting!.FontSizePt.Should().Be(20);
        }
    }
    private static void PrimeRedo(MainWindow window, Fixture fixture)
    {
        window.Editor.InsertText("BODY_HISTORY"); window.Editor.Undo(); Pump();
        Body(fixture.Document, 0).PlainText.Should().Be("BODY_TARGET tail");
        window.Editor.CanRedo.Should().BeTrue(); Select(window, window.Editor, "BODY_TARGET");
    }
    private static void Select(MainWindow window, DocumentView editor, string text)
    {
        editor.FindNext(text).Should().BeTrue(); editor.SelectedText.Should().Be(text); Focus(window, editor);
    }
    private static ParagraphDialog OpenDialog(MainWindow window)
    {
        SelectTab(window, "home"); var (control, activate) = ParagraphCommand(window, "freew.paragraph-dialog");
        control.IsVisible.Should().BeTrue(); control.IsEnabled.Should().BeTrue(); control.Focus().Should().BeTrue();
        activate(); Pump(); window.UpdateLayout(); Pump();
        var dialog = window.OwnedWindows.OfType<ParagraphDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window); return dialog;
    }
    private static readonly string[] FieldIds =
    ["paragraph-left-indent", "paragraph-right-indent", "paragraph-space-before", "paragraph-space-after", "paragraph-line-spacing"];
    private static TextBox Field(ParagraphDialog dialog, string id)
    {
        var field = dialog.GetLogicalDescendants().OfType<TextBox>().Distinct<TextBox>(ReferenceEqualityComparer.Instance)
            .Single(box => AutomationProperties.GetAutomationId(box) == id);
        field.IsVisible.Should().BeTrue(); field.IsEnabled.Should().BeTrue(); return field;
    }
    private static string?[] CaptureSeeds(ParagraphDialog dialog) => FieldIds.Select(id => Field(dialog, id).Text).ToArray();
    private static string[] ExpectedSeeds(ParagraphFormatting formatting)
    {
        var seed = ParagraphBreaksDialogPlanner.BuildInitialState(formatting, CultureInfo.CurrentCulture);
        return [seed.LeftText, seed.RightText, seed.SpaceBeforeText, seed.SpaceAfterText, seed.LineSpacingText];
    }
    private static void AssertSeeds(ParagraphDialog dialog, ParagraphFormatting expected) => CaptureSeeds(dialog).Should().Equal(ExpectedSeeds(expected));
    private static void SetFields(ParagraphDialog dialog)
    {
        Field(dialog, "paragraph-left-indent").Text = "42";
        Field(dialog, "paragraph-space-before").Text = "14";
    }
    private static void ClickDialog(ParagraphDialog dialog, bool accept)
    {
        dialog.IsVisible.Should().BeTrue();
        var button = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(control => accept ? control.IsDefault : control.IsCancel);
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); dialog.IsVisible.Should().BeFalse();
    }
    private static string Name(bool endnote, string suffix) => (endnote ? "endnote-" : "footnote-") + suffix;
    private static void Observe(string caseName, string stage, MainWindow window, DocumentView editor, ParagraphDialog? dialog = null, TextDocument? oldProjection = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, caseName + "-paragraph-dialog-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            caseName, stage, physicalInput = false, owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            projection = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)),
            orphanProjection = oldProjection is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(Snapshot(oldProjection)), editor.SelectedText,
            bodySelection = window.Editor.SelectedText, ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
            dialogVisible = dialog?.IsVisible, seeds = dialog is { IsVisible: true } ? CaptureSeeds(dialog) : null,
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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Paragraph dialog fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Paragraph dialog fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
