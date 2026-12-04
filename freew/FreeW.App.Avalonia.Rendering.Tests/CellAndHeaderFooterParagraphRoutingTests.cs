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

/// <summary>Normal-app controls: actual native nested caret and visible ribbon/dialog, with no body fallback.</summary>
public sealed class CellAndHeaderFooterParagraphRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task RibbonAlignmentAndSpacingEditOnlyTheActualNestedParagraphWithOwnerHistory(string surface) => InWindow(window =>
    {
        var document = CreateDocument(); LoadAndSelect(window, document, surface);
        var editor = window.Editor; var original = Snapshot(document); var before = Current(document, surface).Formatting;
        var raw = Raw(Current(document, surface)); var body = JsonSerializer.Serialize(Body(document));
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
        var aligned = before with { Alignment = TextAlignment.Center };
        var expectedAlignment = Expected(document, surface, aligned);
        ClickParagraphCommand(window, "freew.align-center");
        Current(document, surface).Formatting.Should().Be(aligned);
        Snapshot(document).Should().Be(expectedAlignment); AssertRawAndBody();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        var afterAlignment = Snapshot(document);
        editor.Undo(); Pump(); Snapshot(document).Should().Be(original); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(afterAlignment);

        var spaced = aligned with { SpaceBeforePt = 0 };
        var expectedSpacing = Expected(document, surface, spaced);
        ClickParagraphCommand(window, "freew.space-before-toggle");
        Current(document, surface).Formatting.Should().Be(spaced);
        Snapshot(document).Should().Be(expectedSpacing); AssertRawAndBody();
        var afterSpacing = Snapshot(document);
        editor.Undo(); Pump(); Snapshot(document).Should().Be(afterAlignment);
        editor.Undo(); Pump(); Snapshot(document).Should().Be(original); editor.CanUndo.Should().BeFalse();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(afterAlignment);
        editor.Redo(); Pump(); Snapshot(document).Should().Be(afterSpacing); editor.CanRedo.Should().BeFalse(); AssertRawAndBody();

        void AssertRawAndBody()
        {
            Raw(Current(document, surface)).Should().Be(raw);
            JsonSerializer.Serialize(Body(document)).Should().Be(body);
        }
    });

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task ParagraphDialogSeedsAndAppliesTheActualNestedSourceWithOwnerUndoRedo(string surface) => InWindow(window =>
    {
        var document = CreateDocument(); LoadAndSelect(window, document, surface);
        var editor = window.Editor; var before = Snapshot(document); var formatting = Current(document, surface).Formatting;
        var raw = Raw(Current(document, surface)); var expectedFormatting = formatting with { IndentLeftPt = 42, IndentLeftIsSet = true, SpaceBeforePt = 14, SpaceBeforeIsSet = true };
        var expected = Expected(document, surface, expectedFormatting);
        var dialog = OpenParagraphDialog(window); AssertSeeds(dialog, formatting); SetFields(dialog); Accept(dialog);
        Current(document, surface).Formatting.Should().Be(expectedFormatting);
        Snapshot(document).Should().Be(expected, "only the source paragraph pPr may change; body, runs, cached fields and every other story remain authored as before");
        Raw(Current(document, surface)).Should().Be(raw); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        editor.CanUndo.Should().BeTrue(); editor.Undo(); Pump(); Snapshot(document).Should().Be(before);
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(expected); Raw(Current(document, surface)).Should().Be(raw);
        editor.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task DelayedParagraphDialogRefusesAReplacedContainerEvenWhenTheParagraphSurvives(string surface) => InWindow(window =>
    {
        var document = CreateDocument(); window.Editor.LoadDocument(document); window.UpdateLayout(); Pump();
        var editor = window.Editor;
        editor.FindNext("BODY_SENTINEL").Should().BeTrue(); editor.InsertText("HISTORY_EDIT"); editor.Undo(); Pump();
        Body(document).PlainText.Should().StartWith("BODY_SENTINEL"); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        SelectNested(window, document, surface); var source = Current(document, surface);
        var dialog = OpenParagraphDialog(window); AssertSeeds(dialog, source.Formatting); SetFields(dialog);
        var oldContainer = Container(document, surface); var oldContainerState = JsonSerializer.Serialize(oldContainer);
        ReplaceContainerPreservingParagraph(document, surface, source);
        Container(document, surface).Should().NotBeSameAs(oldContainer); Current(document, surface).Should().BeSameAs(source);
        var before = Snapshot(document); var sourceBefore = JsonSerializer.Serialize(source);
        Accept(dialog); Snapshot(document).Should().Be(before, "a delayed dialog must not authorize a new table/header/footer container by numeric address or paragraph identity alone");
        JsonSerializer.Serialize(source).Should().Be(sourceBefore); JsonSerializer.Serialize(oldContainer).Should().Be(oldContainerState);
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Body(document).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    [Theory]
    [InlineData("based-on", true, false)]
    [InlineData("default", false, false)]
    [InlineData("based-on", true, true)]
    [InlineData("default", false, true)]
    public Task BodyDialogUsesEffectiveSeedButAuthorsOnlyEditedFields(string inheritance, bool inherited, bool toggle) => InWindow(window =>
    {
        var document = CreateDocument(); ConfigureBodyInheritance(document, inheritance, inherited);
        var editor = window.Editor; editor.LoadDocument(document); window.UpdateLayout(); Pump();
        editor.FindNext("BODY_SENTINEL").Should().BeTrue(); Focus(window, editor);
        var source = Body(document); var before = Snapshot(document); var raw = Raw(source);
        var effective = FreeW.App.Presentation.DocumentView.DocumentParagraphFormattingResolver.Resolve(document, source);
        effective.ContextualSpacing.Should().Be(inherited); source.Formatting.ContextualSpacing.Should().BeNull();
        var expectedFormatting = source.Formatting with { IndentLeftPt = 42, IndentLeftIsSet = true,
            SpaceBeforePt = 14, SpaceBeforeIsSet = true, ContextualSpacing = toggle ? !inherited : (bool?)null };
        var expectedBlocks = DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve);
        ((Paragraph)expectedBlocks[0]).Formatting = expectedFormatting; var expected = Snapshot(document, expectedBlocks);
        var dialog = OpenParagraphDialog(window); AssertSeeds(dialog, effective);
        var contextual = dialog.GetVisualDescendants().OfType<CheckBox>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "paragraph-contextual-spacing");
        contextual.IsChecked.Should().Be(inherited);
        SetFields(dialog); if (toggle) contextual.IsChecked = !inherited; Accept(dialog);
        source.Formatting.Should().Be(expectedFormatting); Snapshot(document).Should().Be(expected); Raw(source).Should().Be(raw);
        editor.Undo(); Pump(); Snapshot(document).Should().Be(before);
        editor.Redo(); Pump(); Snapshot(document).Should().Be(expected); Raw(source).Should().Be(raw);
    });

    [Fact]
    public Task AnUneditedInheritedBodyDialogPreservesPendingRedo() => InWindow(window =>
    {
        var document = CreateDocument(); ConfigureBodyInheritance(document, "based-on", true);
        var editor = window.Editor; editor.LoadDocument(document); window.UpdateLayout(); Pump();
        editor.FindNext("BODY_SENTINEL").Should().BeTrue(); Focus(window, editor);
        editor.InsertText("HISTORY_EDIT"); editor.Undo(); Pump();
        var before = Snapshot(document); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        var dialog = OpenParagraphDialog(window); Accept(dialog);
        Snapshot(document).Should().Be(before); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Body(document).PlainText.Should().StartWith("HISTORY_EDIT");
    });

    private static void ConfigureBodyInheritance(TextDocument document, string inheritance, bool contextual)
    {
        var inherited = ParagraphFormatting.Default with { IndentLeftPt = 12, IndentLeftIsSet = true,
            IndentRightPt = 8, IndentRightIsSet = true, SpaceBeforePt = 4, SpaceBeforeIsSet = true,
            SpaceAfterPt = 6, SpaceAfterIsSet = true, LineSpacing = 1.5, LineSpacingIsSet = true,
            WidowControl = true, WidowControlIsSet = true, SuppressAutoHyphens = true, SuppressAutoHyphensIsSet = true,
            SuppressLineNumbers = true, SuppressLineNumbersIsSet = true, ContextualSpacing = contextual };
        var source = Body(document); source.Formatting = ParagraphFormatting.Default;
        if (inheritance == "based-on")
        {
            document.Styles.Add("InheritedBase", new DocumentStyle { Id = "InheritedBase", Name = "Inherited base", Paragraph = inherited });
            document.Styles.Add("InheritedLeaf", new DocumentStyle { Id = "InheritedLeaf", Name = "Inherited leaf", BasedOnStyleId = "InheritedBase" });
            source.StyleId = "InheritedLeaf";
        }
        else { source.StyleId = null; document.DefaultParagraph = inherited; }
    }

    private static RunFormatting TextFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14, ColorHex = "#235F91" };
    private static RunFormatting TargetFormat => DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 22, ColorHex = "#602B80", CharacterSpacingPt = 1.5 };
    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("TargetCharacter", new DocumentStyle { Id = "TargetCharacter", Name = "Target character", Type = StyleType.Character, Run = TargetFormat });
        document.Styles.Add("TargetParagraph", new DocumentStyle { Id = "TargetParagraph", Name = "Target paragraph", Paragraph = ParagraphFormatting.Default });
        document.Styles.Add("NoteMarker", new DocumentStyle { Id = "NoteMarker", Name = "Note marker", Type = StyleType.Character,
            Run = TextFormat with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript } });
        var body = new Paragraph { Formatting = Formatting(6), MarkFormatting = TextFormat };
        body.Runs.Add(new Run("BODY_SENTINEL body tail", TextFormat));
        body.Runs.Add(Run.FootnoteReference(47)); document.Blocks.Add(body);
        var note = new Paragraph { MarkFormatting = TextFormat };
        note.Runs.Add(new Run(string.Empty, TextFormat with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript })
            { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "NoteMarker" });
        note.Runs.Add(new Run("NOTE_SENTINEL", TextFormat));
        document.Footnotes[47] = new Footnote(47) { Content = { note } };
        Paragraph Text(double indent)
        {
            var paragraph = new Paragraph { StyleId = "TargetParagraph", MarkFormatting = TextFormat, Formatting = Formatting(indent) };
            paragraph.Runs.Add(new Run("before ", TextFormat));
            paragraph.Runs.Add(new Run("cached-source", TextFormat) { FieldKind = RunFieldKind.PageNumber });
            paragraph.Runs.Add(new Run("TARGET", TargetFormat) { StyleId = "TargetCharacter" });
            paragraph.Runs.Add(new Run(" after", TextFormat with { Italic = true })); return paragraph;
        }
        Paragraph Field()
        {
            var paragraph = new Paragraph { MarkFormatting = TextFormat };
            paragraph.Runs.Add(new Run("cached-source", TextFormat) { FieldKind = RunFieldKind.PageNumber }); return paragraph;
        }
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
        table.Rows[0].Cells[0].Paragraphs.Add(Text(18)); table.Rows[0].Cells[0].Paragraphs.Add(Field()); document.Blocks.Add(table);
        document.Header = new HeaderFooter { Paragraphs = { Text(24), Field() } };
        document.Footer = new HeaderFooter { Paragraphs = { Text(30), Field() } };
        return document;
    }
    private static ParagraphFormatting Formatting(double indent) => ParagraphFormatting.Default with
    {
        Alignment = TextAlignment.Left, AlignmentIsSet = true, IndentLeftPt = indent, IndentLeftIsSet = true,
        IndentRightPt = 6, IndentRightIsSet = true,
        SpaceBeforePt = indent / 6, SpaceBeforeIsSet = true, SpaceAfterPt = indent / 3, SpaceAfterIsSet = true,
        // These untouched direct flags deliberately remain unset: the dialog must not freeze inheritance.
        LineSpacing = 1.25, LineSpacingIsSet = true,
        ListKind = ListKind.Number, ListLevel = 0, ListMarkerText = "%1)", ListNumberFormat = ListNumberFormat.LowerLetter, ListStartOverride = 3,
    };
    private static Paragraph Body(TextDocument document) => (Paragraph)document.Blocks[0];
    private static TableCell Cell(IReadOnlyList<Block> blocks) => ((Table)blocks[1]).Rows[0].Cells[0];
    private static Paragraph Target(IReadOnlyList<Block> blocks, HeaderFooter header, HeaderFooter footer, string surface) => surface switch
    { "cell" => Cell(blocks).Paragraphs[0], "header" => header.Paragraphs[0], "footer" => footer.Paragraphs[0], _ => throw new ArgumentOutOfRangeException(nameof(surface)) };
    private static Paragraph Current(TextDocument document, string surface) => Target(document.Blocks, document.Header!, document.Footer!, surface);
    private static object Container(TextDocument document, string surface) => surface switch
    { "cell" => document.Blocks[1], "header" => document.Header!, "footer" => document.Footer!, _ => throw new ArgumentOutOfRangeException(nameof(surface)) };
    private static string Raw(Paragraph paragraph) => JsonSerializer.Serialize(new
    { paragraph.MarkFormatting, paragraph.StyleId, runs = paragraph.Runs.ToArray(), bookmarks = paragraph.BookmarkBoundaries.ToArray() });
    private static string Snapshot(TextDocument document, IReadOnlyList<Block>? blocks = null, HeaderFooter? header = null, HeaderFooter? footer = null) => JsonSerializer.Serialize(new
    {
        body = (blocks ?? document.Blocks).Cast<object>().ToArray(), header = (header ?? document.Header)!.Paragraphs.ToArray(), footer = (footer ?? document.Footer)!.Paragraphs.ToArray(),
        notes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), document.DefaultRun, document.DefaultParagraph, document.Page, document.FootnoteNumbering,
        document.MultiLevelList.NumberFormats, document.MultiLevelList.LevelTexts, styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }.Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });
    private static string Expected(TextDocument document, string surface, ParagraphFormatting formatting)
    {
        var blocks = DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve);
        var header = DocumentModelCloner.CloneHeaderFooter(document.Header, RevisionClonePolicy.Preserve)!;
        var footer = DocumentModelCloner.CloneHeaderFooter(document.Footer, RevisionClonePolicy.Preserve)!;
        Target(blocks, header, footer, surface).Formatting = formatting; return Snapshot(document, blocks, header, footer);
    }
    private static void LoadAndSelect(MainWindow window, TextDocument document, string surface)
    {
        window.Editor.LoadDocument(document); window.UpdateLayout(); Pump();
        window.Editor.FindNext("BODY_SENTINEL").Should().BeTrue(); window.Editor.SelectedText.Should().Be("BODY_SENTINEL");
        Focus(window, window.Editor); SelectNested(window, document, surface);
    }
    private static void SelectNested(MainWindow window, TextDocument document, string surface)
    {
        var editor = window.Editor;
        if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else editor.PlaceCaretInHeaderFooter(surface == "footer", 0, 0);
        editor.FindNext("TARGET").Should().BeTrue(); Focus(window, editor); editor.SelectedText.Should().Be("TARGET");
        if (surface == "cell") editor.CellCaretInfo.Should().NotBeNull(); else editor.HeaderFooterCaretInfo.Should().NotBeNull();
        var range = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(Current(document, surface)); range.StartOffset.Should().Be(20); range.EndOffset.Should().Be(26);
        Current(document, surface).Runs[1].FieldKind.Should().Be(RunFieldKind.PageNumber); Current(document, surface).Runs[1].Text.Should().Be("cached-source");
        Current(document, surface).MarkFormatting.Should().Be(TextFormat);
        Current(document, surface).Formatting.ListMarkerText.Should().Be("%1)"); editor.GetSelectionFormatting().Run.FontSizePt.Should().Be(22);
        var rawMarker = document.Footnotes[47].Content[0].Runs[0]; rawMarker.Text.Should().BeEmpty(); rawMarker.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
    }
    private static void ReplaceContainerPreservingParagraph(TextDocument document, string surface, Paragraph source)
    {
        if (surface == "cell")
        {
            var replacement = (Table)DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve)[1];
            replacement.Rows[0].Cells[0].Paragraphs[0] = source; document.Blocks[1] = replacement;
        }
        else
        {
            var replacement = DocumentModelCloner.CloneHeaderFooter(surface == "header" ? document.Header : document.Footer, RevisionClonePolicy.Preserve)!;
            replacement.Paragraphs[0] = source;
            if (surface == "header") document.Header = replacement; else document.Footer = replacement;
        }
    }
    private static ParagraphDialog OpenParagraphDialog(MainWindow window)
    { ClickParagraphCommand(window, "freew.paragraph-dialog"); window.UpdateLayout(); Pump(); return Owned<ParagraphDialog>(window); }
    private static readonly string[] FieldIds =
        ["paragraph-left-indent", "paragraph-right-indent", "paragraph-space-before", "paragraph-space-after", "paragraph-line-spacing"];
    private static TextBox Field(ParagraphDialog dialog, string id)
    {
        var field = dialog.GetLogicalDescendants().OfType<TextBox>().Distinct<TextBox>(ReferenceEqualityComparer.Instance)
            .Single(box => AutomationProperties.GetAutomationId(box) == id);
        field.IsVisible.Should().BeTrue(); field.IsEnabled.Should().BeTrue(); return field;
    }
    private static void AssertSeeds(ParagraphDialog dialog, ParagraphFormatting formatting)
    {
        var seed = ParagraphBreaksDialogPlanner.BuildInitialState(formatting, CultureInfo.CurrentCulture);
        FieldIds.Select(id => Field(dialog, id).Text).Should().Equal(seed.LeftText, seed.RightText, seed.SpaceBeforeText, seed.SpaceAfterText, seed.LineSpacingText);
    }
    private static void SetFields(ParagraphDialog dialog)
    { Field(dialog, "paragraph-left-indent").Text = "42"; Field(dialog, "paragraph-space-before").Text = "14"; }
    private static void Accept(ParagraphDialog dialog)
    {
        var ok = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance).Single(button => button.IsDefault);
        ok.IsVisible.Should().BeTrue(); ok.IsEnabled.Should().BeTrue(); ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); dialog.IsVisible.Should().BeFalse();
    }
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void ClickParagraphCommand(MainWindow window, string command)
    {
        SelectTab(window, "home", "H");
        if (window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(item => Equals(item.Tag, command) && item.IsVisible) is { } button)
        {
            TopLevel.GetTopLevel(button).Should().BeSameAs(window); button.IsVisible.Should().BeTrue();
            button.IsEnabled.Should().BeTrue("the established cell/header/footer paragraph must be an eligible paragraph target");
            button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); return;
        }
        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(item => Equals(item.Tag, "collapsed:paragraph") && item.IsVisible);
        anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue();
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump(); flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
            item.IsEnabled.Should().BeTrue("the established nested paragraph must not be refused or fall back to the body");
            item.Focus().Should().BeTrue(); item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { flyout.Hide(); }
        Pump();
    }
    private static void SelectTab(MainWindow window, string id, string keyTip)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, id)));
        tabs.ApplyTemplate(); var items = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        items.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(tabs, keyTip).Should().BeTrue(); Pump(); window.UpdateLayout(); Pump();
        var selected = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, id)); tabs.SelectedItem.Should().BeSameAs(selected);
        selected.Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
    }
    private static T Owned<T>(MainWindow window) where T : Window
    {
        var dialog = window.OwnedWindows.OfType<T>().Should().ContainSingle().Which;
        dialog.IsVisible.Should().BeTrue(); dialog.Owner.Should().BeSameAs(window); return dialog;
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var application = global::Avalonia.Application.Current ?? throw new InvalidOperationException("The normal Skia test app must be initialized.");
        var prior = application.Styles.ToArray(); var normal = prior; var fluent = new FluentTheme();
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>(); application.Styles.Add(fluent);
        try
        {
            application.TryGetResource(typeof(TabControl), application.ActualThemeVariant, out var theme).Should().BeTrue(); theme.Should().BeOfType<ControlTheme>();
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(), promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
            { Width = 1920, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); window.IsVisible.Should().BeTrue();
            normal = application.Styles.Where(style => !ReferenceEquals(style, fluent)).ToArray(); normal.Take(prior.Length).Should().Equal(prior);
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
            try { application.Styles.Should().Equal(normal); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Cell/header/footer paragraph fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Cell/header/footer paragraph fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
