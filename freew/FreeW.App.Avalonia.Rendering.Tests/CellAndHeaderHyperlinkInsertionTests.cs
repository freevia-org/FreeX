using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Xml.Linq;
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
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class CellAndHeaderHyperlinkInsertionTests
{
    private const string Url = "https://example.invalid/story-link";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("cell", false)]
    [InlineData("header", false)]
    [InlineData("cell", true)]
    [InlineData("header", true)]
    public Task InsertionPreservesTheCurrentStoryLinkStylesFieldsAndOwnerHistory(string surface, bool shell) => InWindow(window =>
    {
        var document = CreateDocument(); window.Editor.LoadDocument(document); window.UpdateLayout(); Pump();
        var editor = window.Editor;
        editor.FindNext("BODY_LINK").Should().BeTrue(); editor.SelectedText.Should().Be("BODY_LINK");
        editor.IsCaretOnHyperlink().Should().BeTrue(); Focus(window, editor);
        var bodyTrap = JsonSerializer.Serialize(document.Blocks[0].Should().BeOfType<Paragraph>().Which);
        if (surface == "cell") editor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else editor.PlaceCaretInHeaderFooter(false, 0, 0);
        editor.FindNext("TARGET").Should().BeTrue(); Focus(window, editor);
        Observe(surface, shell, "find-before-selection-prerequisites", editor);
        editor.SelectedText.Should().Be("TARGET");
        Paragraph Current() => Target(document.Blocks, document.Header!, surface);
        if (surface == "cell") editor.CellCaretInfo.Should().NotBeNull();
        else editor.HeaderFooterCaretInfo.Should().NotBeNull();
        var range = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(Current()); range.StartOffset.Should().Be(20); range.EndOffset.Should().Be(26);
        Current().Runs[1].FieldKind.Should().Be(RunFieldKind.PageNumber); Current().Runs[1].Text.Should().Be("cached-source");
        Current().Runs[2].Formatting.FontSizePt.Should().Be(22); Current().Runs[2].StyleId.Should().Be("TargetCharacter");
        editor.GetSelectionFormatting().Run.FontSizePt.Should().Be(22);
        if (surface == "cell")
        {
            editor.TryGetDisplaySelectionProjection(out var paragraph, out var projection).Should().BeTrue();
            paragraph.Should().BeSameAs(Current()); projection.DisplayText.Should().Be("before 1TARGET after");
            projection.DisplayStart.Should().Be(8); projection.DisplayEnd.Should().Be(14);
            var literal = projection.LiteralRanges.Should().ContainSingle().Which;
            literal.ModelStart.Should().Be(0); literal.ModelLength.Should().Be(6); literal.Span.SourceRun.Should().BeSameAs(Current().Runs[2]);
        }
        Cell(document.Blocks).Paragraphs[1].Runs.Single().FieldKind.Should().Be(RunFieldKind.PageNumber);
        document.Header!.Paragraphs[1].Runs.Single().FieldKind.Should().Be(RunFieldKind.PageNumber);
        var before = Snapshot(document); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
        var expectedBlocks = DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve);
        var expectedHeader = DocumentModelCloner.CloneHeaderFooter(document.Header, RevisionClonePolicy.Preserve)!;
        Target(expectedBlocks, expectedHeader, surface).Runs[2].HyperlinkUrl = Url;
        var expected = Snapshot(document, expectedBlocks, expectedHeader);
        Observe(surface, shell, "selected-before-insert", editor);
        if (shell)
        {
            ClickRibbon(window, "freew.hyperlink");
            var dialog = Owned<HyperlinkDialog>(window);
            var display = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => box.Parent is Grid && Grid.GetRow(box) == 0 && Grid.GetColumn(box) == 1);
            var address = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => box.Parent is Grid && Grid.GetRow(box) == 1 && Grid.GetColumn(box) == 1);
            Observe(surface, shell, "dialog-open-before-seed", editor);
            display.Text.Should().Be("TARGET"); display.Text = "TARGET"; address.Text = Url;
            var ok = dialog.GetLogicalDescendants().OfType<Button>().Distinct<Button>(ReferenceEqualityComparer.Instance).Single(button => button.IsDefault);
            ok.IsVisible.Should().BeTrue(); ok.IsEnabled.Should().BeTrue(); ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            dialog.IsVisible.Should().BeFalse();
        }
        else editor.InsertHyperlink("TARGET", Url);
        Pump(); Observe(surface, shell, "after-insert-before-link-target", editor);
        Current().PlainText.Should().Be("before cached-sourceTARGET after");
        var link = Current().Runs.Should().ContainSingle(run => run.Text == "TARGET").Which;
        link.HyperlinkUrl.Should().Be(Url, "cell/header insertion must author a hyperlink rather than silently insert plain text");
        link.StyleId.Should().Be("TargetCharacter"); link.Formatting.Should().Be(TargetFormat);
        (Snapshot(document) == expected).Should().BeTrue("only the selected run's hyperlink metadata may change in any story");
        (JsonSerializer.Serialize(document.Blocks[0].Should().BeOfType<Paragraph>().Which) == bodyTrap).Should().BeTrue();
        editor.Undo(); Pump(); (Snapshot(document) == before).Should().BeTrue("one owner Undo restores the link operation");
        editor.Redo(); Pump(); (Snapshot(document) == expected).Should().BeTrue(); editor.CanRedo.Should().BeFalse();
        AssertDocxRelationship(document, surface);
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
    private static void AssertDocxRelationship(TextDocument document, string surface)
    {
        var before = Snapshot(document); using var stream = new MemoryStream(); DocxWriter.Write(document, stream);
        stream.Position = 0; var reopened = DocxReader.Read(stream);
        var reopenedTarget = Target(reopened.Blocks, reopened.Header!, surface);
        var link = reopenedTarget.Runs.Should().ContainSingle(run => run.Text == "TARGET").Which;
        link.HyperlinkUrl.Should().Be(Url); link.StyleId.Should().Be("TargetCharacter");
        link.Formatting.FontSizePt.Should().Be(22); link.Formatting.Bold.Should().BeTrue(); link.Formatting.ColorHex.Should().Be("#602B80");
        var field = reopenedTarget.Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber).Which;
        field.Text.Should().Be("cached-source"); field.StyleId.Should().BeNull(); field.Formatting.FontSizePt.Should().Be(14);
        Cell(reopened.Blocks).Paragraphs[1].Runs.Single().FieldKind.Should().Be(RunFieldKind.PageNumber);
        reopened.Header!.Paragraphs[1].Runs.Single().FieldKind.Should().Be(RunFieldKind.PageNumber);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var parts = zip.Entries.Where(entry => surface == "cell" ? entry.FullName == "word/document.xml"
            : entry.FullName.StartsWith("word/header", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .Select(entry => { using var input = entry.Open(); return (Entry: entry, Xml: XDocument.Load(input)); }).ToArray();
        var found = parts.SelectMany(part => part.Xml.Descendants(w + "hyperlink")
            .Where(element => string.Concat(element.Descendants(w + "t").Select(text => text.Value)) == "TARGET")
            .Select(element => (part.Entry, Element: element))).Should().ContainSingle().Which;
        var id = found.Element.Attribute(r + "id")?.Value; id.Should().NotBeNullOrEmpty();
        var relationshipsPath = "word/_rels/" + found.Entry.FullName.Substring("word/".Length) + ".rels";
        var relationshipsEntry = zip.GetEntry(relationshipsPath); relationshipsEntry.Should().NotBeNull();
        using var relationships = relationshipsEntry!.Open();
        var relationship = XDocument.Load(relationships).Root!.Elements(rel + "Relationship").Single(element => (string?)element.Attribute("Id") == id);
        ((string?)relationship.Attribute("Type")).Should().Be("http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink");
        ((string?)relationship.Attribute("Target")).Should().Be(Url); ((string?)relationship.Attribute("TargetMode")).Should().Be("External");
        (Snapshot(document) == before).Should().BeTrue("public DOCX write/read cannot mutate the source");
    }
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
    private static void Observe(string surface, bool shell, string stage, DocumentView editor)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, surface + (shell ? "-shell-" : "-primitive-") + stage + ".json"), JsonSerializer.Serialize(new
        {
            surface, shell, stage, physicalInput = false, editor.SelectedText, editor.CellCaretInfo, editor.HeaderFooterCaretInfo,
            editor.CanUndo, editor.CanRedo, source = JsonSerializer.Deserialize<JsonElement>(Snapshot(editor.Document)),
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
        if (primary is not null && cleanup.Count > 0) throw new AggregateException("Cell/header hyperlink fixture and cleanup failed.", new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException("Cell/header hyperlink fixture cleanup failed.", cleanup);
    }, CancellationToken.None);
}
