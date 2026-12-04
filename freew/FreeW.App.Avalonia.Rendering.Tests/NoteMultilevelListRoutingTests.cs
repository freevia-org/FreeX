using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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
using FreeW.App.Presentation.Options;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteMultilevelListRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task VisibleNondecimalPresetUsesItsTextStoryAndCanonicalNumberingResources(string surface) => InWindow(window =>
    {
        var fixture = CreateDocument(surface == "endnote"); Load(window, fixture);
        var editor = SelectSurface(window, fixture, surface); var target = Target(fixture, surface);
        var before = Snapshot(fixture.Document); var beforeFormatting = target.Formatting;
        var otherAndRaw = Snapshot(fixture.Document, target, omitNumberFormats: true);
        var levelTexts = fixture.Document.MultiLevelList.LevelTexts.ToArray();
        Observe(surface, "preset", "before-visible-command", window, editor);

        ClickMultilevelItem(window, "freew.multilevel-preset-1");
        Observe(surface, "preset", "after-command-before-target", window, editor);

        target.Formatting.ListKind.Should().Be(ListKind.MultiLevel);
        target.Formatting.ListLevel.Should().Be(1); target.Formatting.ListStartOverride.Should().BeNull();
        target.Formatting.Should().Be(beforeFormatting with { ListKind = ListKind.MultiLevel, ListStartOverride = null });
        fixture.Document.MultiLevelList.NumberFormats.Should().Equal(NondecimalFormats());
        editor.Document.MultiLevelList.NumberFormats.Should().Equal(fixture.Document.MultiLevelList.NumberFormats,
            "a note view must read the canonical numbering definition rather than retain a private default");
        fixture.Document.MultiLevelList.LevelTexts.Should().Equal(levelTexts);
        editor.Document.MultiLevelList.LevelTexts.Should().Equal(levelTexts);
        Snapshot(fixture.Document, target, omitNumberFormats: true).Should().Be(otherAndRaw,
            "only the selected paragraph list properties and the canonical number-format resource may change");
        AssertMarker(fixture); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        window.Editor.CanUndo.Should().BeTrue(); editor.CanUndo.Should().BeTrue();
        var after = Snapshot(fixture.Document);
        window.Editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before); window.Editor.CanUndo.Should().BeFalse();
        editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(after); window.Editor.CanRedo.Should().BeFalse();
        editor.Document.MultiLevelList.NumberFormats.Should().Equal(NondecimalFormats());
        AssertDocx(fixture, surface);
    });

    [Theory]
    [InlineData(false, "freew.multilevel-demote", 2)]
    [InlineData(true, "freew.multilevel-promote", 0)]
    public Task VisibleLevelCommandChangesOnlyTheCurrentNoteAndItsOwnerHistory(bool endnote, string command, int expectedLevel) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote); Body(fixture.Document, 0).Formatting = Body(fixture.Document, 0).Formatting with
            { ListKind = ListKind.MultiLevel, ListLevel = 4 };
        var target = Note(fixture.Document, endnote, 47); target.Formatting = target.Formatting with { ListKind = ListKind.MultiLevel };
        Load(window, fixture); var editor = SelectSurface(window, fixture, endnote ? "endnote" : "footnote");
        var before = Snapshot(fixture.Document); var formatting = target.Formatting;
        var unrelatedAndRaw = Snapshot(fixture.Document, target);
        Observe(endnote ? "endnote" : "footnote", command, "before-visible-command", window, editor);

        ClickMultilevelItem(window, command);
        Observe(endnote ? "endnote" : "footnote", command, "after-command-before-target", window, editor);

        target.Formatting.ListLevel.Should().Be(expectedLevel); target.Formatting.ListKind.Should().Be(ListKind.MultiLevel);
        target.Formatting.Should().Be(formatting with { ListLevel = expectedLevel });
        Snapshot(fixture.Document, target).Should().Be(unrelatedAndRaw,
            "the body level-4 trap, all list resources, raw note mark and character styles must remain unchanged");
        AssertMarker(fixture); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        var after = Snapshot(fixture.Document); window.Editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before);
        window.Editor.CanUndo.Should().BeFalse(); editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(after);
        window.Editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public Task DefineDialogCancelOrStaleNoteOkPreservesAuthoredDataAndExistingRedo(bool endnote, bool switchNote) => InWindow(window =>
    {
        var fixture = CreateDocument(endnote); Load(window, fixture);
        window.Editor.FindNext("HISTORY_TRAP").Should().BeTrue(); window.Editor.SelectedText.Should().Be("HISTORY_TRAP");
        window.Editor.InsertText("HISTORY_EDIT"); window.Editor.Undo(); Pump(); Body(fixture.Document, 3).PlainText.Should().Be("HISTORY_TRAP");
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        Select(window, window.Editor, "BODY_TARGET"); var editor = SelectSurface(window, fixture, endnote ? "endnote" : "footnote");
        var oldProjection = editor.Document; var oldOwner = Owner(fixture.Document, endnote, 47);
        var original = Snapshot(fixture.Document); var selected = editor.SelectedText;
        Observe(endnote ? "endnote" : "footnote", "define", "before-visible-command", window, editor);
        ClickMultilevelItem(window, "freew.multilevel-define");
        var dialog = window.OwnedWindows.OfType<MultilevelListDialog>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window);
        var panel = dialog.Content.Should().BeOfType<StackPanel>().Which;
        var combos = panel.Children.OfType<ComboBox>().ToArray(); var starts = panel.Children.OfType<TextBox>().ToArray();
        combos.Should().HaveCount(4); starts.Should().HaveCount(2);
        combos.Should().OnlyContain(control => control.IsVisible && control.IsEnabled);
        combos[1].SelectedIndex.Should().Be(4); combos[2].SelectedIndex.Should().Be(2); combos[3].SelectedIndex.Should().Be(4);
        combos[1].SelectedIndex = 0; combos[2].SelectedIndex = 1; combos[3].SelectedIndex = 3;
        starts[0].Text = "5"; starts[1].Text = "7";
        if (switchNote)
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(!endnote, 48); Layout(window); editor.Document.Should().NotBeSameAs(oldProjection);
            Owner(fixture.Document, endnote, 47).Should().BeSameAs(oldOwner);
        }
        Snapshot(fixture.Document).Should().Be(original, "opening, changing dialog fields or switching notes does not author list data");
        var beforeAction = Snapshot(fixture.Document); var oldBefore = Snapshot(oldProjection); var currentBefore = Snapshot(editor.Document);
        var undo = window.Editor.CanUndo; var redo = window.Editor.CanRedo;
        Observe(endnote ? "endnote" : "footnote", "define", "after-external-before-dialog-action", window, editor, dialog);
        var button = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(control => switchNote ? control.IsDefault : control.IsCancel);
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        dialog.IsVisible.Should().BeFalse();
        Observe(endnote ? "endnote" : "footnote", "define", "after-dialog-action-before-target", window, editor);
        Snapshot(fixture.Document).Should().Be(beforeAction); Snapshot(oldProjection).Should().Be(oldBefore); Snapshot(editor.Document).Should().Be(currentBefore);
        window.Editor.CanUndo.Should().Be(undo); window.Editor.CanRedo.Should().Be(redo);
        if (!switchNote) { editor.SelectedText.Should().Be(selected); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor); }
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue();
        window.Editor.Redo(); Pump(); Body(fixture.Document, 3).PlainText.Should().Be("HISTORY_EDIT");
        AssertMarker(fixture);
    });

    [Theory]
    [InlineData("body")]
    [InlineData("split")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task DefineDialogOkCommitsToItsCapturedStoryWithOneCanonicalHistory(string surface) => InWindow(window =>
    {
        var fixture = CreateDocument(surface == "endnote"); Load(window, fixture);
        var editor = SelectSurface(window, fixture, surface); var target = Target(fixture, surface);
        var before = Snapshot(fixture.Document); var beforeFormat = target.Formatting;
        var otherAndRaw = Snapshot(fixture.Document, target, omitNumberFormats: true);
        ClickMultilevelItem(window, "freew.multilevel-define");
        var dialog = window.OwnedWindows.OfType<MultilevelListDialog>().Should().ContainSingle().Which;
        var panel = dialog.Content.Should().BeOfType<StackPanel>().Which;
        var combos = panel.Children.OfType<ComboBox>().ToArray(); var starts = panel.Children.OfType<TextBox>().ToArray();
        combos[1].SelectedIndex = 0; combos[2].SelectedIndex = 1; combos[3].SelectedIndex = 3;
        starts[0].Text = "5"; starts[1].Text = "7";
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        dialog.IsVisible.Should().BeFalse();
        target.Formatting.Should().Be(beforeFormat with { ListKind = ListKind.MultiLevel, ListStartOverride = 7 });
        fixture.Document.MultiLevelList.NumberFormats.Should().Equal(NondecimalFormats());
        editor.Document.MultiLevelList.NumberFormats.Should().Equal(NondecimalFormats());
        Snapshot(fixture.Document, target, omitNumberFormats: true).Should().Be(otherAndRaw); AssertMarker(fixture);
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        var after = Snapshot(fixture.Document); editor.Undo(); Pump(); Snapshot(fixture.Document).Should().Be(before);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.Redo(); Pump(); Snapshot(fixture.Document).Should().Be(after);
        window.Editor.CanRedo.Should().BeFalse();
    });

    [Fact]
    public Task EqualDataParagraphReplacementWhileDefineIsOpenDoesNotRetargetTheDialog() => InWindow(window =>
    {
        var fixture = CreateDocument(false); Load(window, fixture);
        var editor = SelectSurface(window, fixture, "body"); var source = Target(fixture, "body");
        var index = fixture.Document.Blocks.IndexOf(source);
        ClickMultilevelItem(window, "freew.multilevel-define");
        var dialog = window.OwnedWindows.OfType<MultilevelListDialog>().Should().ContainSingle().Which;
        var replacement = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        fixture.Document.Blocks[index] = replacement;
        var before = Snapshot(fixture.Document); var orphan = JsonSerializer.Serialize(source);
        dialog.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        dialog.IsVisible.Should().BeFalse(); Snapshot(fixture.Document).Should().Be(before);
        JsonSerializer.Serialize(source).Should().Be(orphan); fixture.Document.Blocks[index].Should().BeSameAs(replacement);
        window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    });

    private sealed record Fixture(TextDocument Document, bool Endnote, NoteReferenceMarkKind Kind, RunFormatting Marker);
    private static Fixture CreateDocument(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var text = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 20, ColorHex = "#235F91" };
        var marker = DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        document.Styles.Add("ListTextCharacter", new DocumentStyle { Id = "ListTextCharacter", Name = "List text", Type = StyleType.Character, Run = text });
        document.Styles.Add("MarkerCharacter", new DocumentStyle { Id = "MarkerCharacter", Name = "Marker", Type = StyleType.Character, Run = marker });
        Paragraph Literal(string word, double indent)
        {
            var paragraph = new Paragraph { MarkFormatting = text,
                Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListLevel = 1, ListStartOverride = 3, IndentLeftPt = indent, IndentLeftIsSet = true } };
            paragraph.Runs.Add(new Run(word, text) { StyleId = "ListTextCharacter" }); paragraph.Runs.Add(new Run(" tail", text with { Italic = true })); return paragraph;
        }
        document.Blocks.Add(Literal("BODY_TARGET", 12)); document.Blocks.Add(Literal("SPLIT_TARGET", 18));
        var references = new Paragraph("references "); document.Blocks.Add(references); document.Blocks.Add(new Paragraph("HISTORY_TRAP"));
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 23; numbering.NumberFormat = NoteNumberFormat.Decimal;
        foreach (var id in new[] { 47, 48 })
        {
            references.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
            var paragraph = Literal(id == 47 ? "NOTE_TARGET" : "OTHER_NOTE", id == 47 ? 24 : 30);
            paragraph.Runs.Insert(0, new Run(string.Empty, marker) { NoteReferenceMark = kind, StyleId = "MarkerCharacter" });
            if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { paragraph } });
            else document.Footnotes.Add(id, new Footnote(id) { Content = { paragraph } });
        }
        document.MultiLevelList.SetNumberFormats(InitialFormats());
        return new(document, endnote, kind, marker);
    }
    private static ListNumberFormat[] InitialFormats() => new[]
    { ListNumberFormat.UpperRoman, ListNumberFormat.UpperLetter, ListNumberFormat.UpperRoman,
        ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal };
    private static ListNumberFormat[] NondecimalFormats() => new[]
    { ListNumberFormat.Decimal, ListNumberFormat.LowerLetter, ListNumberFormat.LowerRoman,
        ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal, ListNumberFormat.Decimal };
    private static Paragraph Body(TextDocument document, int index) => (Paragraph)document.Blocks[index];
    private static object Owner(TextDocument document, bool endnote, int id) => endnote ? document.Endnotes[id] : document.Footnotes[id];
    private static Paragraph Note(TextDocument document, bool endnote, int id) => (endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content).Single();
    private static Paragraph Target(Fixture fixture, string surface) => surface switch
    { "body" => Body(fixture.Document, 0), "split" => Body(fixture.Document, 1), _ => Note(fixture.Document, fixture.Endnote, 47) };
    private static void Load(MainWindow window, Fixture fixture)
    { window.Editor.LoadDocument(fixture.Document); Layout(window); Select(window, window.Editor, "BODY_TARGET"); window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeFalse(); }
    private static DocumentView SelectSurface(MainWindow window, Fixture fixture, string surface)
    {
        var editor = window.Editor;
        if (surface == "split")
        {
            SelectTab(window, "view", "W");
            var button = window.GetVisualDescendants().OfType<ToggleButton>().Single(item => Equals(item.Tag, "freew.split-window") && item.IsVisible);
            button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
            editor = window.GetVisualDescendants().OfType<DocumentView>().Single(view => !ReferenceEquals(view, window.Editor) && view.IsVisible);
            editor.Document.Should().BeSameAs(fixture.Document); Select(window, editor, "SPLIT_TARGET");
        }
        else if (surface is "footnote" or "endnote")
        {
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(!fixture.Endnote, 47); Layout(window);
            editor = pane.GetVisualDescendants().OfType<DocumentView>().Single(); editor.ShowRuler = false;
            editor.SelectAllText(); editor.SelectedText.Should().Be("23NOTE_TARGET tail"); Select(window, editor, "NOTE_TARGET");
        }
        else Select(window, editor, "BODY_TARGET");
        if (surface != "body") window.Editor.SelectedText.Should().Be("BODY_TARGET");
        return editor;
    }
    private static void AssertMarker(Fixture fixture)
    {
        foreach (var id in new[] { 47, 48 })
        {
            var paragraph = Note(fixture.Document, fixture.Endnote, id); var marker = paragraph.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null).Which;
            marker.Text.Should().BeEmpty(); marker.NoteReferenceMark.Should().Be(fixture.Kind); marker.StyleId.Should().Be("MarkerCharacter"); marker.Formatting.Should().Be(fixture.Marker);
            paragraph.Runs.Single(run => run.Text == (id == 47 ? "NOTE_TARGET" : "OTHER_NOTE")).StyleId.Should().Be("ListTextCharacter");
        }
    }
    private static object ParagraphState(Paragraph paragraph, Paragraph? omit) => new
    { paragraph.MarkFormatting, paragraph.StyleId, formatting = ReferenceEquals(paragraph, omit) ? null : paragraph.Formatting, runs = paragraph.Runs.ToArray() };
    private static string Snapshot(TextDocument document, Paragraph? omit = null, bool omitNumberFormats = false) => JsonSerializer.Serialize(new
    {
        body = document.Blocks.Cast<Paragraph>().Select(paragraph => ParagraphState(paragraph, omit)).ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omit)).ToArray() }).ToArray(),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.HasAutomaticReferenceMark, content = pair.Value.Content.Select(paragraph => ParagraphState(paragraph, omit)).ToArray() }).ToArray(),
        document.DefaultRun, document.DefaultParagraph, document.FootnoteNumbering, document.EndnoteNumbering,
        numberFormats = omitNumberFormats ? null : document.MultiLevelList.NumberFormats, document.MultiLevelList.LevelTexts,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }.Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });
    private static void AssertDocx(Fixture fixture, string surface)
    {
        var before = Snapshot(fixture.Document); using var stream = new MemoryStream(); DocxWriter.Write(fixture.Document, stream);
        stream.Position = 0; var reopened = DocxReader.Read(stream);
        var target = surface switch { "body" => Body(reopened, 0), "split" => Body(reopened, 1), _ => Note(reopened, fixture.Endnote, 47) };
        target.Formatting.ListKind.Should().Be(ListKind.MultiLevel); target.Formatting.ListLevel.Should().Be(1);
        reopened.MultiLevelList.NumberFormats.Should().Equal(NondecimalFormats());
        target.Runs.Single(run => run.Text == (surface == "body" ? "BODY_TARGET" : surface == "split" ? "SPLIT_TARGET" : "NOTE_TARGET")).StyleId.Should().Be("ListTextCharacter");
        if (surface is "footnote" or "endnote")
        {
            var marker = target.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null).Which;
            marker.Text.Should().BeEmpty(); marker.NoteReferenceMark.Should().Be(fixture.Kind); marker.StyleId.Should().Be("MarkerCharacter"); marker.Formatting.FontSizePt.Should().Be(7);
        }
        Snapshot(fixture.Document).Should().Be(before, "public write/read must not mutate the accepted source");
    }
    private static void Select(MainWindow window, DocumentView editor, string term)
    { editor.FindNext(term).Should().BeTrue(); editor.SelectedText.Should().Be(term); Focus(window, editor); }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void ClickMultilevelItem(MainWindow window, string command)
    {
        SelectTab(window, "home", "H"); MenuFlyout flyout; MenuItem? parent = null;
        if (window.GetVisualDescendants().OfType<Button>().SingleOrDefault(item => Equals(item.Tag, "freew.multilevel-list") && item.IsVisible) is { } anchor)
        {
            anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue(); TopLevel.GetTopLevel(anchor).Should().BeSameAs(window);
            flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which; flyout.ShowAt(anchor); Layout(window);
        }
        else
        {
            var collapsed = window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, "collapsed:paragraph") && item.IsVisible);
            collapsed.IsEnabled.Should().BeTrue(); collapsed.Focus().Should().BeTrue(); TopLevel.GetTopLevel(collapsed).Should().BeSameAs(window);
            flyout = collapsed.Flyout.Should().BeOfType<MenuFlyout>().Which; flyout.ShowAt(collapsed); Layout(window);
            parent = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "freew.multilevel-list"));
            parent.IsVisible.Should().BeTrue(); parent.IsEnabled.Should().BeTrue(); parent.IsSubMenuOpen = true; Layout(window); parent.IsSubMenuOpen.Should().BeTrue();
        }
        flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = (parent is null ? flyout.Items.OfType<MenuItem>() : parent.Items.OfType<MenuItem>()).Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); item.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull(); item.Focus().Should().BeTrue();
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { if (parent is not null) parent.IsSubMenuOpen = false; flyout.Hide(); }
        Layout(window);
    }
    private static void SelectTab(MainWindow window, string id, string keyTip)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        Layout(window); AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue(); Layout(window);
        tabs.SelectedItem.Should().BeSameAs(tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)));
    }
    private static void Observe(string surface, string operation, string stage, MainWindow window, DocumentView editor, Window? dialog = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, surface + "-multilevel-" + operation.Replace("freew.", string.Empty) + "-" + stage + ".json"), JsonSerializer.Serialize(new
        { surface, operation, stage, physicalInput = false, editor.SelectedText, bodySelection = window.Editor.SelectedText, editor.CanUndo, editor.CanRedo,
            dialogVisible = dialog?.IsVisible, owner = JsonSerializer.Deserialize<JsonElement>(Snapshot(window.Editor.Document)), projection = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)) }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void Layout(MainWindow window) { Pump(); window.UpdateLayout(); Pump(); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current ?? throw new InvalidOperationException("Normal Skia app is required.");
        var prior = app.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme(); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>(); app.Styles.Add(fluent);
        try
        {
            app.TryGetResource(typeof(TabControl), app.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); window.IsVisible.Should().BeTrue(); normal = app.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("List routing fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("List routing fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
