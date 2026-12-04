using System.Runtime.ExceptionServices;
using System.Text.Json;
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
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class CellAndHeaderHyperlinkModalLifetimeTests
{
    private const string Url = "https://example.invalid/delayed-story-link";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("cell", "paragraph")]
    [InlineData("header", "paragraph")]
    [InlineData("cell", "container")]
    [InlineData("header", "container")]
    [InlineData("cell", "cancel")]
    [InlineData("header", "cancel")]
    [InlineData("cell", "readonly")]
    [InlineData("header", "readonly")]
    public Task ModalLifetimePreservesItsExactStoryOwnerAndNeverConsumesUnrelatedRedo(string surface, string change) => InWindow(window =>
    {
        var document = CreateDocument(); window.Editor.LoadDocument(document); window.UpdateLayout(); Pump();
        var editor = window.Editor; editor.FindNext("BODY_LINK").Should().BeTrue(); Focus(window, editor);
        editor.IsCaretOnHyperlink().Should().BeTrue(); editor.InsertText("BODY_HISTORY"); editor.Undo(); Pump();
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.FindNext("BODY_LINK").Should().BeTrue(); editor.SelectedText.Should().Be("BODY_LINK");
        if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else editor.PlaceCaretInHeaderFooter(false, 0, 0);
        editor.FindNext("TARGET").Should().BeTrue(); Focus(window, editor);
        Observe(surface, change, "find-before-selection-prerequisites", editor);
        editor.SelectedText.Should().Be("TARGET");
        var originalParagraph = Target(document.Blocks, document.Header!, surface);
        originalParagraph.Runs[1].FieldKind.Should().Be(RunFieldKind.PageNumber);
        originalParagraph.Runs[1].Text.Should().Be("cached-source");
        originalParagraph.Runs[2].StyleId.Should().Be("TargetCharacter");
        var range = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(originalParagraph); range.StartOffset.Should().Be(20); range.EndOffset.Should().Be(26);
        if (surface == "cell")
        {
            editor.TryGetDisplaySelectionProjection(out var paragraph, out var projection).Should().BeTrue();
            paragraph.Should().BeSameAs(originalParagraph); projection.DisplayText.Should().Be("before 1TARGET after");
            projection.DisplayStart.Should().Be(8); projection.DisplayEnd.Should().Be(14);
        }
        var rootBefore = Snapshot(document); var oldParagraphBefore = JsonSerializer.Serialize(originalParagraph);
        object originalContainer = surface == "cell" ? Cell(document.Blocks) : document.Header!;
        var protection = editor.Protection;
        ClickRibbon(window, "freew.hyperlink"); var dialog = Owned<HyperlinkDialog>(window);
        var display = dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1);
        var address = dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(box => box.Parent is Grid && Grid.GetRow(box) == 1 && Grid.GetColumn(box) == 1);
        Observe(surface, change, "dialog-open-before-seed", editor, dialog);
        display.Text.Should().Be("TARGET"); address.Text = Url;
        try
        {
            if (change == "paragraph")
            {
                var replacement = DocumentModelCloner.CloneParagraph(originalParagraph, RevisionClonePolicy.Preserve);
                if (surface == "cell") Cell(document.Blocks).Paragraphs[0] = replacement;
                else document.Header!.Paragraphs[0] = replacement;
                Target(document.Blocks, document.Header!, surface).Should().NotBeSameAs(originalParagraph);
            }
            else if (change == "container")
            {
                if (surface == "cell")
                {
                    var table = (Table)document.Blocks[1]; var oldCell = Cell(document.Blocks);
                    var clonedCell = ((Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
                    clonedCell.Paragraphs.Clear(); clonedCell.Paragraphs.AddRange(oldCell.Paragraphs);
                    table.Rows[0].Cells[0] = clonedCell; Cell(document.Blocks).Should().NotBeSameAs(originalContainer);
                }
                else
                {
                    var replacement = new HeaderFooter(); replacement.Paragraphs.AddRange(document.Header!.Paragraphs);
                    document.Header = replacement; document.Header.Should().NotBeSameAs(originalContainer);
                }
                // The same paragraph now belongs to a different canonical container. A paragraph-only
                // witness cannot authorize this delayed action at the otherwise unchanged address.
                Target(document.Blocks, document.Header!, surface).Should().BeSameAs(originalParagraph);
            }
            else if (change == "cancel")
            {
                editor.FindNext("after").Should().BeTrue(); editor.SelectedText.Should().Be("after");
            }
            else { editor.SetProtection(ProtectionMode.ReadOnly); editor.IsEditingLocked.Should().BeTrue(); }
            (Snapshot(document) == rootBefore).Should().BeTrue("external identity, selection or protection changes retain all authored story data");
            var afterExternal = Snapshot(document); var oldContainerAfterExternal = JsonSerializer.Serialize(originalContainer);
            var selected = editor.SelectedText; var cellCaret = editor.CellCaretInfo; var hfCaret = editor.HeaderFooterCaretInfo;
            var undo = editor.CanUndo; var redo = editor.CanRedo; var currentProtection = editor.Protection;
            Observe(surface, change, "after-external-before-dialog-action", editor, dialog, originalParagraph, originalContainer);
            if (change == "cancel") ClickDialog(dialog, accept: false);
            else if (dialog.IsVisible) ClickDialog(dialog, accept: true);
            else window.OwnedWindows.Should().NotContain(dialog);
            Pump(); Observe(surface, change, "after-dialog-action-before-target", editor, oldParagraph: originalParagraph, oldContainer: originalContainer);
            editor.Document.Should().BeSameAs(document);
            (Snapshot(document) == afterExternal).Should().BeTrue("stale or locked OK and Cancel must not mutate any accepted story");
            (JsonSerializer.Serialize(originalParagraph) == oldParagraphBefore).Should().BeTrue("an orphaned original paragraph must not receive the link either");
            (JsonSerializer.Serialize(originalContainer) == oldContainerAfterExternal).Should().BeTrue();
            editor.CanUndo.Should().Be(undo); editor.CanRedo.Should().Be(redo); editor.Protection.Should().Be(currentProtection);
            if (change is "cancel" or "readonly")
            {
                editor.SelectedText.Should().Be(selected); editor.CellCaretInfo.Should().Be(cellCaret); editor.HeaderFooterCaretInfo.Should().Be(hfCaret);
                editor.IsEnabled.Should().BeTrue(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            }
        }
        finally { if (change == "readonly") editor.SetProtection(protection); }
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue("the refused modal gesture must not consume the earlier body redo");
        editor.Redo(); Pump(); document.Blocks[0].Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_HISTORY body tail");
    });

    private static RunFormatting TextFormat => DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 14, ColorHex = "#235F91" };
    private static RunFormatting TargetFormat => DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 22, ColorHex = "#602B80", CharacterSpacingPt = 1.5 };
    private static TextDocument CreateDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles.Add("TargetCharacter", new DocumentStyle { Id = "TargetCharacter", Name = "Target character", Type = StyleType.Character, Run = TargetFormat });
        document.Styles.Add("TargetParagraph", new DocumentStyle { Id = "TargetParagraph", Name = "Target paragraph", Paragraph = ParagraphFormatting.Default });
        var body = new Paragraph { MarkFormatting = TextFormat };
        body.Runs.Add(new Run("BODY_LINK", TextFormat) { HyperlinkUrl = "https://example.invalid/body", HyperlinkTooltip = "Body tip" });
        body.Runs.Add(new Run(" body tail", TextFormat)); document.Blocks.Add(body);
        Paragraph Text()
        {
            var paragraph = new Paragraph { StyleId = "TargetParagraph", MarkFormatting = TextFormat };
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
        table.Rows[0].Cells[0].Paragraphs.Add(Text()); table.Rows[0].Cells[0].Paragraphs.Add(Field()); document.Blocks.Add(table);
        document.Header = new HeaderFooter { Paragraphs = { Text(), Field() } };
        document.Footer = new HeaderFooter { Paragraphs = { new Paragraph("FOOTER_SENTINEL"), Field() } };
        return document;
    }
    private static TableCell Cell(IReadOnlyList<Block> blocks) => blocks[1].Should().BeOfType<Table>().Which.Rows[0].Cells[0];
    private static Paragraph Target(IReadOnlyList<Block> blocks, HeaderFooter header, string surface) =>
        surface == "cell" ? Cell(blocks).Paragraphs[0] : header.Paragraphs[0];
    private static string Snapshot(TextDocument document, IReadOnlyList<Block>? blocks = null, HeaderFooter? header = null) => JsonSerializer.Serialize(new
    {
        body = (blocks ?? document.Blocks).Cast<object>().ToArray(),
        header = (header ?? document.Header)!.Paragraphs.ToArray(), footer = document.Footer!.Paragraphs.ToArray(),
        document.DefaultRun, document.DefaultParagraph, document.Page,
        styles = document.Styles.OrderBy(pair => pair.Key).ToArray(),
        fonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold, font.Italic, font.BoldItalic }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray(),
    });
    private static void Focus(MainWindow window, DocumentView editor)
    {
        editor.IsVisible.Should().BeTrue(); editor.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        editor.Focus().Should().BeTrue(); Pump(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
    }
    private static void ClickRibbon(MainWindow window, string command)
    {
        SelectTab(window, "insert", "N");
        if (window.GetVisualDescendants().OfType<Button>()
            .SingleOrDefault(item => Equals(item.Tag, command) && item.IsVisible) is { } button)
        {
            TopLevel.GetTopLevel(button).Should().BeSameAs(window); button.IsEnabled.Should().BeTrue();
            button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            return;
        }
        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(item => Equals(item.Tag, "collapsed:links") && item.IsVisible);
        TopLevel.GetTopLevel(anchor).Should().BeSameAs(window); anchor.IsEnabled.Should().BeTrue();
        anchor.Focus().Should().BeTrue();
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        flyout.ShowAt(anchor); Pump(); window.UpdateLayout(); Pump();
        flyout.IsOpen.Should().BeTrue();
        try
        {
            var item = flyout.Items.OfType<MenuItem>().Single(control => Equals(control.Tag, command));
            item.IsVisible.Should().BeTrue(); item.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(item).Should().NotBeNull();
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
    private static void ClickDialog(HyperlinkDialog dialog, bool accept)
    {
        dialog.IsVisible.Should().BeTrue();
        var button = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance)
            .Single(control => accept ? control.IsDefault : control.IsCancel);
        button.IsVisible.Should().BeTrue(); if (!accept) button.IsEnabled.Should().BeTrue();
        // Explicit routed OK also exercises the refusal guard if protection disables the UI action.
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); dialog.IsVisible.Should().BeFalse();
    }
    private static void Observe(string surface, string change, string stage, DocumentView editor,
        HyperlinkDialog? dialog = null, Paragraph? oldParagraph = null, object? oldContainer = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, surface + "-" + change + "-modal-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            surface, change, stage, physicalInput = false, editor.SelectedText, editor.CellCaretInfo, editor.HeaderFooterCaretInfo,
            editor.CanUndo, editor.CanRedo, editor.Protection, dialogVisible = dialog?.IsVisible,
            source = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)), oldParagraph, oldContainer,
        }, new JsonSerializerOptions { WriteIndented = true }));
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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Cell/header hyperlink modal fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Cell/header hyperlink modal fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
