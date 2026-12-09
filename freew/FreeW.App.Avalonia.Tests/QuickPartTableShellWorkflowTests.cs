using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Free.Shared.AppServices;
using Free.Shared.Ribbon;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.QuickParts;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// This project's authored test-support reference is intentional. This verifies the actual headless
// shell/dialog route, not a shipping support=false binary or physical Cocoa input.
public sealed class QuickPartTableShellWorkflowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public Task RegisteredSaveAndFreshPickerRetainAWholeTableThroughOneReplacementGesture() => Session.Dispatch(async () =>
    {
        using var temporary = new TestTemporaryDirectory("freew-table-shell-");
        var path = Path.Combine(temporary.Path, "quickparts.json"); var library = QuickPartLibrary.LoadFromPath(path);
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        var windows = new List<MainWindow>(); var autosaves = new List<FreeWAutosaveSession>();
        var source = Source(); var sourceBlocks = source.Blocks.ToArray(); var sourceTable = (Table)sourceBlocks[1];
        var sourceCell = sourceTable.Rows[0].Cells[0]; var sourceParagraph = sourceCell.Paragraphs.Single();
        var sourceRun = sourceParagraph.Runs.Single(); var sourceStyles = source.Styles.ToDictionary(p => p.Key, p => p.Value);
        AssertTable(source, sourceTable); AssertDocx(source, "BEFORE", "AFTER");
        try
        {
            var sourceWindow = CreateWindow(library, source, "source"); sourceWindow.Editor.Focus().Should().BeTrue();
            sourceWindow.Editor.SelectAll(); sourceWindow.Editor.CanUndo.Should().BeFalse(); sourceWindow.Editor.CanRedo.Should().BeFalse();
            var selection = sourceWindow.Editor.GetSelectionRichSnapshot(); selection.Document.Should().BeSameAs(source);
            selection.Ranges.Should().HaveCount(2); selection.Ranges[0].Paragraph.Should().BeSameAs(sourceBlocks[0]);
            selection.Ranges[0].StartOffset.Should().Be(0); selection.Ranges[0].EndOffset.Should().Be(6);
            selection.Ranges[0].IncludesParagraphMark.Should().BeTrue();
            selection.Ranges[1].Paragraph.Should().BeSameAs(sourceBlocks[2]); selection.Ranges[1].EndOffset.Should().Be(5);
            source.Blocks[1].Should().BeSameAs(sourceTable);
            Command(sourceWindow, "freew.save-quickpart").Execute(RibbonCommandContext.Empty);
            var naming = await OwnedDialog<QuickPartNameDialog>(sourceWindow);
            // The real handler must own the complete rich snapshot BEFORE awaiting the name.
            sourceRun.Text = "LATER_SOURCE_CELL"; var sourceAfterChange = Snapshot(source);
            naming.GetLogicalDescendants().OfType<TextBox>().Single().Text = "SavedTable";
            DefaultButton(naming).IsEnabled.Should().BeTrue(); DefaultButton(naming).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => library.Get("SavedTable") is not null && sourceWindow.OwnedWindows.Count == 0);
            sourceWindow.Editor.CanUndo.Should().BeFalse(); Snapshot(source).Should().Be(sourceAfterChange);
            source.Blocks.Should().Equal(sourceBlocks); sourceTable.Rows[0].Cells[0].Should().BeSameAs(sourceCell);
            sourceCell.Paragraphs.Single().Should().BeSameAs(sourceParagraph); sourceParagraph.Runs.Single().Should().BeSameAs(sourceRun);
            AssertCatalog(source, sourceStyles);
            using (var json = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var entry = json.RootElement.EnumerateArray().Should().ContainSingle().Which;
                entry.GetProperty("Name").GetString().Should().Be("SavedTable");
                var rich = entry.GetProperty("RichContent"); rich.GetProperty("Kind").GetString().Should().Be("BlockFragment");
                var data = rich.GetProperty("Data"); data.GetProperty("Version").GetInt32().Should().Be(3);
                data.GetProperty("Paragraphs").GetArrayLength().Should().Be(0); data.GetProperty("Blocks").GetArrayLength().Should().Be(3);
            }
            await Close(sourceWindow);
            var fresh = QuickPartLibrary.LoadFromPath(path); var saved = fresh.Get("SavedTable");
            saved.Should().NotBeNull(); saved!.RichContent.Should().NotBeNull();
            var materialized = saved.RichContent!.Materialize().Document; var savedTable = (Table)materialized.Blocks[1];
            AssertTable(materialized, savedTable); savedTable.Should().NotBeSameAs(sourceTable);
            savedTable.Rows[0].Cells[0].Paragraphs.Single().Runs.Single().Should().NotBeSameAs(sourceRun);
            var fileBefore = File.ReadAllBytes(path);

            var destination = Document(); var original = new Paragraph("LEFTDROPRIGHT"); destination.Blocks.Add(original);
            var originalRun = original.Runs.Single(); var originalStyles = destination.Styles.ToDictionary(p => p.Key, p => p.Value);
            var before = Snapshot(destination); var targetWindow = CreateWindow(fresh, destination, "target");
            targetWindow.Editor.FindNext("DROP").Should().BeTrue(); targetWindow.Editor.SelectedText.Should().Be("DROP");
            targetWindow.Editor.CanUndo.Should().BeFalse(); targetWindow.Editor.CanRedo.Should().BeFalse();
            Command(targetWindow, "freew.insert-quickpart").Execute(RibbonCommandContext.Empty);
            var picker = await OwnedDialog<QuickPartDialog>(targetWindow); DefaultButton(picker).IsEnabled.Should().BeTrue();
            DefaultButton(picker).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => targetWindow.OwnedWindows.Count == 0 && targetWindow.Editor.CanUndo);
            destination.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
            ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("LEFTBEFORE");
            ((Paragraph)destination.Blocks[2]).PlainText.Should().Be("AFTERRIGHT");
            var inserted = (Table)destination.Blocks[1]; AssertTable(destination, inserted);
            inserted.Should().NotBeSameAs(sourceTable).And.NotBeSameAs(savedTable); targetWindow.Editor.SelectedText.Should().BeEmpty();
            targetWindow.Editor.CanRedo.Should().BeFalse(); var after = Snapshot(destination);
            AssertDocx(destination, "LEFTBEFORE", "AFTERRIGHT");
            targetWindow.Editor.Undo(); Snapshot(destination).Should().Be(before);
            destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original); original.Runs.Single().Should().BeSameAs(originalRun);
            targetWindow.Editor.SelectedText.Should().Be("DROP"); targetWindow.Editor.CanUndo.Should().BeFalse("import and replacement are one history gesture");
            targetWindow.Editor.CanRedo.Should().BeTrue(); AssertCatalog(destination, originalStyles);
            targetWindow.Editor.Redo(); Snapshot(destination).Should().Be(after); destination.Blocks[1].Should().BeSameAs(inserted);
            targetWindow.Editor.CanRedo.Should().BeFalse(); AssertTable(destination, inserted);
            AssertDocx(destination, "LEFTBEFORE", "AFTERRIGHT");
            File.ReadAllBytes(path).Should().Equal(fileBefore); Snapshot(source).Should().Be(sourceAfterChange);
            sourceRun.Text.Should().Be("LATER_SOURCE_CELL"); sourceParagraph.Runs.Single().Should().BeSameAs(sourceRun);
            AssertCatalog(source, sourceStyles);
            var finalSaved = fresh.Get("SavedTable")!.RichContent!.Materialize().Document;
            AssertTable(finalSaved, (Table)finalSaved.Blocks[1]);
        }
        finally
        {
            foreach (var window in windows) await Close(window);
            foreach (var autosave in autosaves) autosave.Dispose(); application.Styles.Remove(theme);
        }

        MainWindow CreateWindow(QuickPartLibrary parts, TextDocument document, string id)
        {
            var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, id + "-recovery"));
            var window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, id + "-recent.json")),
                createAutosaveSession: ports =>
                { var session = new FreeWAutosaveSession(ports, store, id); autosaves.Add(session); return session; }, quickPartLibrary: parts)
                { Width = 1000, Height = 900 };
            windows.Add(window); window.Editor.LoadDocument(document); window.Show(); window.UpdateLayout();
            window.Editor.Measure(new Size(900, 750)); window.Editor.Arrange(new Rect(0, 0, 900, 750)); return window;
        }
    }, CancellationToken.None);

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = "Cambria", FontSizePt = 12 }; return document;
    }
    private static TextDocument Source()
    {
        var source = Document();
        source.Styles["CellP"] = new DocumentStyle { Id = "CellP", Name = "Cell paragraph", Type = StyleType.Paragraph,
            Run = new RunFormatting { FontFamily = "Cambria", FontSizePt = 14 },
            Paragraph = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true } };
        source.Styles["CellC"] = new DocumentStyle { Id = "CellC", Name = "Cell character", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]); table.PreferredWidthPt = 240;
        var edge = new TableBorderEdge(BorderLineStyle.Single, "237345", 1);
        table.Borders = new TableBorders { Top = edge, Left = edge, Bottom = edge, Right = edge, InsideHorizontal = edge, InsideVertical = edge };
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
        {
            var cell = table.Rows[row].Cells[column]; cell.PreferredWidth = new(TableCellWidthKind.Points, column == 0 ? 96 : 144);
            cell.Borders = new CellBorders { Bottom = new(BorderLineStyle.Double, "#C0A050", .75) };
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph { StyleId = "CellP",
                Formatting = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true }, Runs =
                { new Run($"{(row == 0 ? "A" : "B")}{column + 1}", new RunFormatting
                    { Bold = row == 0, Italic = column == 1, ColorHex = "#734126" }) { StyleId = "CellC" } } });
        }
        source.Blocks.Add(new Paragraph("BEFORE")); source.Blocks.Add(table); source.Blocks.Add(new Paragraph("AFTER")); return source;
    }
    private static void AssertTable(TextDocument document, Table table)
    {
        table.Rows.Should().HaveCount(2); table.ColumnWidthsPt.Should().Equal(96, 144); table.PreferredWidthPt.Should().Be(240);
        table.TableStyleId.Should().BeNull(); table.AutoFit.Should().Be(AutoFitMode.Fixed);
        foreach (var edge in new[] { table.Borders!.Top, table.Borders.Left, table.Borders.Right, table.Borders.Bottom,
            table.Borders.InsideHorizontal, table.Borders.InsideVertical })
        { edge.Should().NotBeNull(); edge!.ColorToken.Should().Be("237345"); edge.Style.Should().Be(BorderLineStyle.Single); edge.WidthPt.Should().Be(1); }
        for (var row = 0; row < 2; row++)
        {
            table.Rows[row].Cells.Should().HaveCount(2);
            for (var column = 0; column < 2; column++)
            {
                var cell = table.Rows[row].Cells[column]; cell.GridSpan.Should().Be(1); cell.VerticalMerge.Should().Be(VerticalMergeState.None);
                cell.NestedTables.Should().BeEmpty(); cell.PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Points, column == 0 ? 96 : 144));
                cell.Borders!.Bottom.Should().Be(new CellBorderEdge(BorderLineStyle.Double, "#C0A050", .75));
                var p = cell.Paragraphs.Should().ContainSingle().Which; var run = p.Runs.Should().ContainSingle().Which;
                p.StyleId.Should().Be("CellP"); run.StyleId.Should().Be("CellC");
                run.Text.Should().Be($"{(row == 0 ? "A" : "B")}{column + 1}");
                var format = RunStyleCascade.Resolve(document, p, run);
                format.FontFamily.Should().Be("Cambria"); format.FontSizePt.Should().Be(14); format.Underline.Should().BeTrue();
                format.Bold.Should().Be(row == 0); format.Italic.Should().Be(column == 1); format.ColorHex.Should().Be("#734126");
                ParagraphStyleCascade.Resolve(document, p).SpaceAfterPt.Should().Be(2);
            }
        }
    }
    private static void AssertDocx(TextDocument document, string first, string last)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open(); var body = XDocument.Load(input).Root!.Element(W + "body")!;
            body.Elements().Where(e => e.Name != W + "sectPr").Select(e => e.Name.LocalName).Should().Equal("p", "tbl", "p");
            var table = body.Elements(W + "tbl").Single(); table.Elements(W + "tr").Should().HaveCount(2);
            table.Elements(W + "tr").Select(row => row.Elements(W + "tc").Count()).Should().Equal(2, 2);
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); fresh.Blocks.Should().HaveCount(3);
        ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be(first); ((Paragraph)fresh.Blocks[2]).PlainText.Should().Be(last);
        AssertTable(fresh, (Table)fresh.Blocks[1]);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private static void AssertCatalog(TextDocument document, Dictionary<string, DocumentStyle> original)
    { document.Styles.Keys.Should().BeEquivalentTo(original.Keys); foreach (var pair in original) document.Styles[pair.Key].Should().BeSameAs(pair.Value); }
    private static IRibbonCommand Command(MainWindow window, string id)
    {
        var registry = (IRibbonCommandRegistry)typeof(MainWindow).GetField("_ribbonRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static Button DefaultButton(Window window) => window.GetLogicalDescendants().OfType<Button>().Single(button => button.IsDefault);
    private static async Task<T> OwnedDialog<T>(MainWindow window) where T : Window
    { await Until(() => window.OwnedWindows.OfType<T>().Any()); return window.OwnedWindows.OfType<T>().Single(); }
    private static async Task Until(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        { await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); await Task.Delay(1); }
        ready().Should().BeTrue("the registered shell must reach the expected dialog/model boundary");
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
    private static async Task Close(MainWindow window)
    { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); if (window.IsVisible) window.Close(); await Until(() => !window.IsVisible); }
}
