using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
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
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteParagraphRibbonRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", "freew.align-center")]
    [InlineData("split", "freew.align-center")]
    [InlineData("footnote", "freew.align-center")]
    [InlineData("endnote", "freew.align-center")]
    [InlineData("body", "freew.indent-increase")]
    [InlineData("split", "freew.indent-increase")]
    [InlineData("footnote", "freew.indent-increase")]
    [InlineData("endnote", "freew.indent-increase")]
    public Task VisibleParagraphRibbonChangesOnlyItsCurrentTextStoryAndSharesOwnerHistory(string surface, string commandId) => InWindow(window =>
    {
        var fixture = CreateDocument(surface == "endnote");
        window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        window.Editor.CanUndo.Should().BeFalse();
        // The reference anchors live in their own body paragraph. This stale primary selection is
        // genuinely editable, so accidental body routing cannot hide behind an atomic-run refusal.
        window.Editor.FindNext("BODY_TARGET").Should().BeTrue(); Focus(window, window.Editor);
        var editor = window.Editor;
        var originalWord = "BODY_TARGET";
        var typedWord = "BODY_TYPED";
        Paragraph CurrentTarget() => surface switch
        {
            "body" => Body(fixture.Document, 0),
            "split" => Body(fixture.Document, 1),
            _ => Content(fixture.Document, fixture.Endnote, 47),
        };
        if (surface == "split")
        {
            editor = OpenSplit(window);
            originalWord = "SPLIT_TARGET"; typedWord = "SPLIT_TYPED";
        }
        else if (surface is "footnote" or "endnote")
        {
            editor = OpenNote(window, fixture.Endnote);
            originalWord = "NOTE_TARGET"; typedWord = "NOTE_TYPED";
            CurrentTarget().Runs[0].NoteReferenceMark.Should().Be(fixture.Kind);
            CurrentTarget().Runs[0].Text.Should().BeEmpty();
        }
        editor.FindNext(originalWord).Should().BeTrue(); editor.SelectedText.Should().Be(originalWord);
        Focus(window, editor);
        var originalDocument = Snapshot(fixture.Document);
        editor.InsertText(typedWord); Pump();
        CurrentTarget().PlainText.Should().Be(typedWord + " tail");
        editor.FindNext(typedWord).Should().BeTrue(); Focus(window, editor);
        editor.SelectedText.Should().Be(typedWord);
        window.Editor.CanUndo.Should().BeTrue("the typed text is already accepted in the owner history");
        if (surface != "body") window.Editor.SelectedText.Should().Be("BODY_TARGET");

        var before = CurrentTarget().Formatting;
        var expected = commandId == "freew.align-center"
            ? before with { Alignment = TextAlignment.Center }
            : before with { IndentLeftPt = before.IndentLeftPt + 36 };
        expected.Should().NotBe(before);
        var beforeCommand = Snapshot(fixture.Document);
        var unrelatedAndRaw = Snapshot(fixture.Document, omitFormattingFor: CurrentTarget());
        var typedText = CurrentTarget().PlainText;
        SelectTab(window, "home");
        var (button, activate) = ParagraphCommand(window, commandId);
        Observe(surface, commandId, "before-activation", window, editor, CurrentTarget(), button);
        button.IsEnabled.Should().BeTrue("the selected ordinary paragraph supports this operation");
        button.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(button);
        // Actual visible ribbon control dispatch, including its adaptive overflow menu.
        activate(); Pump();
        Observe(surface, commandId, "after-activation-before-target-assertions", window, editor, CurrentTarget(), button);

        CurrentTarget().Formatting.Should().Be(expected, "the visible command must address the selected text story");
        AssertAuthorship(window, fixture, CurrentTarget(), typedText, unrelatedAndRaw);
        var afterCommand = Snapshot(fixture.Document);
        window.Editor.Undo(); Pump();
        CurrentTarget().Formatting.Should().Be(before);
        AssertAuthorship(window, fixture, CurrentTarget(), typedText, unrelatedAndRaw);
        (Snapshot(fixture.Document) == beforeCommand).Should().BeTrue("one owner Undo restores only paragraph formatting");
        window.Editor.CanUndo.Should().BeTrue("the earlier typing edit must remain in the same chronology");
        window.Editor.Redo(); Pump();
        CurrentTarget().Formatting.Should().Be(expected);
        AssertAuthorship(window, fixture, CurrentTarget(), typedText, unrelatedAndRaw);
        (Snapshot(fixture.Document) == afterCommand).Should().BeTrue();

        window.Editor.Undo(); Pump(); window.Editor.Undo(); Pump();
        (Snapshot(fixture.Document) == originalDocument).Should().BeTrue("the next Undo restores the earlier typed text, including raw marker metadata");
        window.Editor.Redo(); Pump(); window.Editor.Redo(); Pump();
        (Snapshot(fixture.Document) == afterCommand).Should().BeTrue();
        AssertAuthorship(window, fixture, CurrentTarget(), typedText, unrelatedAndRaw);
        window.Editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    [InlineData(false, "hide")]
    [InlineData(true, "lock")]
    public Task InvalidNoteParagraphMenuDisablesAndRefusesAnExplicitClickWithoutBodyFallback(bool endnote, string invalidation) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote); window.Editor.LoadDocument(fixture.Document); window.UpdateLayout(); Pump();
        window.Editor.FindNext("BODY_TARGET").Should().BeTrue(); Focus(window, window.Editor);
        window.Editor.InsertText("BODY_HISTORY"); window.Editor.Undo(); Pump();
        window.Editor.CanRedo.Should().BeTrue();
        window.Editor.FindNext("BODY_TARGET").Should().BeTrue(); Focus(window, window.Editor);
        var note = OpenNote(window, endnote); note.FindNext("NOTE_TARGET").Should().BeTrue(); Focus(window, note);
        var orphanProjection = note.Document;
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
        var originalProtection = window.Editor.Protection;
        SelectTab(window, "home"); Button? anchor = null;
        foreach (var width in new[] { 1400, 1200, 1000, 800 })
        {
            window.Width = width; window.UpdateLayout(); Pump();
            anchor = window.GetVisualDescendants().OfType<Button>()
                .SingleOrDefault(control => Equals(control.Tag, "collapsed:paragraph") && control.IsVisible);
            if (anchor is not null) break;
        }
        anchor.Should().NotBeNull("the actual adaptive paragraph menu must be available");
        anchor!.Focus().Should().BeTrue();
        if (invalidation == "replace")
        {
            var source = Content(fixture.Document, endnote, 47);
            var replacement = new Paragraph { Formatting = source.Formatting, MarkFormatting = source.MarkFormatting, StyleId = source.StyleId };
            replacement.Runs.Add(new Run(string.Empty, fixture.Marker) { NoteReferenceMark = fixture.Kind, StyleId = "MarkerCharacter" });
            replacement.Runs.Add(new Run("REPLACEMENT", source.Runs[1].Formatting));
            if (endnote) fixture.Document.Endnotes[47] = new Endnote(47) { Content = { replacement } };
            else fixture.Document.Footnotes[47] = new Footnote(47) { Content = { replacement } };
            note.Document.Should().BeSameAs(orphanProjection);
        }
        else if (invalidation == "hide")
        {
            pane.Toggle(); pane.IsVisible.Should().BeFalse();
        }
        else
        {
            window.Editor.SetProtection(ProtectionMode.ReadOnly); window.Editor.IsEditingLocked.Should().BeTrue();
        }
        var ownerBefore = Snapshot(fixture.Document); var orphanBefore = Snapshot(orphanProjection);
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump(); flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, "freew.align-center"));
            item.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
            Observe((endnote ? "endnote-" : "footnote-") + invalidation, "freew.align-center", "invalid-before-click",
                window, note, Content(fixture.Document, endnote, 47), item);
            item.IsEnabled.Should().BeFalse("an invalid known note must never retry the stale primary selection");
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
            Observe((endnote ? "endnote-" : "footnote-") + invalidation, "freew.align-center", "invalid-after-click",
                window, note, Content(fixture.Document, endnote, 47), item);
            (Snapshot(fixture.Document) == ownerBefore).Should().BeTrue();
            (Snapshot(orphanProjection) == orphanBefore).Should().BeTrue();
            window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        }
        finally { flyout.Hide(); }
        if (invalidation == "lock") window.Editor.SetProtection(originalProtection);
        window.Editor.CanRedo.Should().BeTrue("the refused gesture must retain the existing redo entry");
        window.Editor.Redo(); Pump(); Body(fixture.Document, 0).PlainText.Should().Be("BODY_HISTORY tail");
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
                { Alignment = TextAlignment.Left, AlignmentIsSet = true, IndentLeftPt = indent, IndentLeftIsSet = true },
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

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Observe(string surface, string commandId, string stage, MainWindow window,
        DocumentView editor, Paragraph target, Control button)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, surface + "-paragraph-" + commandId.Replace("freew.", string.Empty) + "-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            surface, commandId, stage, physicalInput = false, button.IsVisible, button.IsEnabled,
            focusedButton = ReferenceEquals(window.FocusManager!.GetFocusedElement(), button),
            selectedTarget = editor.SelectedText, staleBodySelection = window.Editor.SelectedText,
            target = ParagraphState(target), owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)),
            ownerCanUndo = window.Editor.CanUndo, ownerCanRedo = window.Editor.CanRedo,
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Paragraph routing fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Paragraph routing fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
