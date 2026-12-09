using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class QuickPartTableBlockWorkflowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public Task WholeBodyTableSelectionRetainsItsGridAndCellStylesThroughStorageInsertionAndHistory() =>
        Session.Dispatch(() =>
        {
            using var temporary = new TestTemporaryDirectory("freew-quickpart-table-");
            var source = Source(); var sourceBlocks = source.Blocks.ToArray();
            var sourceTable = (Table)sourceBlocks[1]; var sourceCell = sourceTable.Rows[0].Cells[0];
            var sourceParagraph = sourceCell.Paragraphs.Single(); var sourceRun = sourceParagraph.Runs.Single();
            var sourceStyles = source.Styles.ToArray(); var beforeSource = Snapshot(source);
            AssertTable(source, sourceTable, mapped: false); AssertDocx(source, "BEFORE", "AFTER", mapped: false);
            using var sourceOwner = new OpenDocumentEditingSession(source);
            var view = new DocumentView(); view.AttachDocument(sourceOwner); var window = Show(view);
            try
            {
                view.Focus().Should().BeTrue(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
                var sourceState = sourceOwner.GetCommittedState();
                view.SelectAll();
                view.CellCaretInfo.Should().BeNull(); view.ShapeTextCaretInfo.Should().BeNull();
                var selection = view.GetSelectionRichSnapshot(); selection.Document.Should().BeSameAs(source);
                // The public BODY endpoints bracket the whole table; a cell-only text range is insufficient.
                selection.Ranges.Should().HaveCount(2);
                selection.Ranges[0].Paragraph.Should().BeSameAs(sourceBlocks[0]);
                selection.Ranges[0].StartOffset.Should().Be(0); selection.Ranges[0].EndOffset.Should().Be(6);
                selection.Ranges[0].IncludesParagraphMark.Should().BeTrue();
                selection.Ranges[1].Paragraph.Should().BeSameAs(sourceBlocks[2]);
                selection.Ranges[1].StartOffset.Should().Be(0); selection.Ranges[1].EndOffset.Should().Be(5);
                selection.Ranges[1].IncludesParagraphMark.Should().BeFalse();
                source.Blocks[1].Should().BeSameAs(sourceTable);
                Snapshot(source).Should().Be(beforeSource); sourceOwner.GetCommittedState().Should().Be(sourceState);

                var captured = view.CaptureQuickPartSelection();
                captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured,
                    "the selected BODY block interval owns the complete table, not a flattened cell-text preview");
                captured.Content.Should().NotBeNull(); captured.Issues.Should().BeEmpty();
                var content = captured.Content!; var materialized = content.Materialize().Document;
                materialized.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
                var savedTable = materialized.Blocks.OfType<Table>().Single();
                AssertTable(materialized, savedTable, mapped: false);
                savedTable.Should().NotBeSameAs(sourceTable); savedTable.Rows[0].Cells[0].Should().NotBeSameAs(sourceCell);
                savedTable.Rows[0].Cells[0].Paragraphs.Single().Runs.Single().Should().NotBeSameAs(sourceRun);
                savedTable.Rows[0].Cells[0].Paragraphs.Single().Runs.Single().Text = "DETACHED";
                var independent = content.Materialize().Document;
                AssertTable(independent, independent.Blocks.OfType<Table>().Single(), mapped: false);
                Snapshot(source).Should().Be(beforeSource);

                var path = Path.Combine(temporary.Path, "quickparts.json");
                var library = QuickPartLibrary.LoadFromPath(path);
                library.TrySaveEntry(QuickPart.FromRichContent("Table block", content, "AutoText", "Tables")).Should().BeTrue();
                using (var json = JsonDocument.Parse(File.ReadAllText(path)))
                    json.RootElement[0].GetProperty("RichContent").GetProperty("Data").GetProperty("Version")
                        .GetInt32().Should().Be(3, "older paragraph-only readers must not reinterpret a structural block as literal text");
                var picker = new QuickPartInsertSession(QuickPartLibrary.LoadFromPath(path), supportsRichContent: true);
                picker.Current.CanInsert.Should().BeTrue(); var action = picker.AcceptSelection();
                action.Should().NotBeNull(); action!.RichContent.Should().NotBeNull();

                var target = DocumentEmbeddedFontTests.Document(); target.Blocks.Clear(); target.Styles.Clear();
                var original = new Paragraph("LEFTDROPRIGHT"); target.Blocks.Add(original);
                target.Styles["CellP"] = new DocumentStyle { Id = "CellP", Name = "Destination paragraph", Type = StyleType.Paragraph,
                    Run = new RunFormatting { FontFamily = "Carlito", FontSizePt = 9 } };
                target.Styles["CellC"] = new DocumentStyle { Id = "CellC", Name = "Destination character", Type = StyleType.Character,
                    Run = new RunFormatting { Strikethrough = true } };
                var oldStyles = target.Styles.ToArray(); var before = Snapshot(target);
                using var owner = new OpenDocumentEditingSession(target);
                var editor = new DocumentView(); editor.AttachDocument(owner); var targetWindow = Show(editor);
                try
                {
                    editor.FindNext("DROP").Should().BeTrue(); editor.SelectedText.Should().Be("DROP");
                    var initial = owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
                    var faults = new List<DocumentCommittedObserverFault>();
                    using var observe = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
                    var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
                    editor.TryInsertQuickPart(invocation!, action.RichContent!).Should().BeTrue();
                    target.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
                    ((Paragraph)target.Blocks[0]).PlainText.Should().Be("LEFTBEFORE");
                    ((Paragraph)target.Blocks[2]).PlainText.Should().Be("AFTERRIGHT");
                    var inserted = target.Blocks.OfType<Table>().Single(); AssertTable(target, inserted, mapped: true);
                    inserted.Should().NotBeSameAs(sourceTable); inserted.Should().NotBeSameAs(savedTable);
                    foreach (var pair in oldStyles) target.Styles[pair.Key].Should().BeSameAs(pair.Value);
                    var accepted = owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
                    transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
                    faults.Should().BeEmpty(); editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
                    var after = Snapshot(target); AssertDocx(target, "LEFTBEFORE", "AFTERRIGHT", mapped: true);

                    editor.Undo(); Snapshot(target).Should().Be(before);
                    target.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
                    owner.GetCommittedState().Identity.Should().Be(initial.Identity); editor.CanUndo.Should().BeFalse();
                    target.Styles.Keys.Should().Equal(oldStyles.Select(pair => pair.Key));
                    foreach (var pair in oldStyles) target.Styles[pair.Key].Should().BeSameAs(pair.Value);
                    editor.Redo(); Snapshot(target).Should().Be(after); target.Blocks[1].Should().BeSameAs(inserted);
                    owner.GetCommittedState().Identity.Should().Be(accepted.Identity); editor.CanRedo.Should().BeFalse();
                    AssertDocx(target, "LEFTBEFORE", "AFTERRIGHT", mapped: true);
                    transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                        DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
                    faults.Should().BeEmpty();
                }
                finally { targetWindow.Close(); }
                Snapshot(source).Should().Be(beforeSource); source.Blocks.Should().Equal(sourceBlocks);
                sourceTable.Rows[0].Cells[0].Should().BeSameAs(sourceCell);
                sourceCell.Paragraphs.Single().Should().BeSameAs(sourceParagraph); sourceParagraph.Runs.Single().Should().BeSameAs(sourceRun);
                foreach (var pair in sourceStyles) source.Styles[pair.Key].Should().BeSameAs(pair.Value);
                sourceOwner.GetCommittedState().Should().Be(sourceState); view.CanUndo.Should().BeFalse();
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static TextDocument Source()
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); source.Styles.Clear();
        source.Styles["CellP"] = new DocumentStyle { Id = "CellP", Name = "Cell paragraph", Type = StyleType.Paragraph,
            Run = new RunFormatting { FontFamily = "Carlito", FontSizePt = 14 },
            Paragraph = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true } };
        source.Styles["CellC"] = new DocumentStyle { Id = "CellC", Name = "Cell character", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]);
        table.PreferredWidthPt = 240; table.AutoFit = AutoFitMode.Fixed;
        var edge = new TableBorderEdge(BorderLineStyle.Single, "237345", 1);
        table.Borders = new TableBorders { Top = edge, Left = edge, Right = edge, Bottom = edge,
            InsideHorizontal = edge, InsideVertical = edge };
        for (var row = 0; row < 2; row++)
            for (var column = 0; column < 2; column++)
            {
                var cell = table.Rows[row].Cells[column];
                cell.PreferredWidth = new(TableCellWidthKind.Points, column == 0 ? 96 : 144);
                cell.Borders = new CellBorders { Bottom = new CellBorderEdge(BorderLineStyle.Double, "#C0A050", .75) };
                cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph { StyleId = "CellP",
                    Formatting = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true }, Runs =
                { new Run($"{(row == 0 ? "A" : "B")}{column + 1}", new RunFormatting
                    { Bold = row == 0, Italic = column == 1, ColorHex = "#602B80" }) { StyleId = "CellC" } } });
            }
        source.Blocks.Add(new Paragraph("BEFORE")); source.Blocks.Add(table); source.Blocks.Add(new Paragraph("AFTER"));
        return source;
    }

    private static void AssertTable(TextDocument document, Table table, bool mapped)
    {
        table.TableStyleId.Should().BeNull(); table.Rows.Should().HaveCount(2);
        table.ColumnWidthsPt.Should().Equal(96, 144); table.PreferredWidthPt.Should().Be(240);
        table.AutoFit.Should().Be(AutoFitMode.Fixed); table.Borders.Should().NotBeNull();
        foreach (var edge in new[] { table.Borders!.Top, table.Borders.Left, table.Borders.Right, table.Borders.Bottom,
                     table.Borders.InsideHorizontal, table.Borders.InsideVertical })
        { edge.Should().NotBeNull(); edge!.Style.Should().Be(BorderLineStyle.Single); edge.ColorToken.Should().Be("237345"); edge.WidthPt.Should().Be(1); }
        for (var row = 0; row < 2; row++)
        {
            table.Rows[row].Cells.Should().HaveCount(2);
            for (var column = 0; column < 2; column++)
            {
                var cell = table.Rows[row].Cells[column]; cell.NestedTables.Should().BeEmpty();
                cell.GridSpan.Should().Be(1); cell.VerticalMerge.Should().Be(VerticalMergeState.None);
                cell.PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Points, column == 0 ? 96 : 144));
                cell.Borders!.Bottom.Should().Be(new CellBorderEdge(BorderLineStyle.Double, "#C0A050", .75));
                var paragraph = cell.Paragraphs.Should().ContainSingle().Which;
                var run = paragraph.Runs.Should().ContainSingle().Which;
                run.Text.Should().Be($"{(row == 0 ? "A" : "B")}{column + 1}");
                paragraph.StyleId.Should().NotBeNull(); run.StyleId.Should().NotBeNull();
                if (mapped) { paragraph.StyleId.Should().NotBe("CellP"); run.StyleId.Should().NotBe("CellC"); }
                else { paragraph.StyleId.Should().Be("CellP"); run.StyleId.Should().Be("CellC"); }
                document.Styles.Should().ContainKey(paragraph.StyleId!); document.Styles.Should().ContainKey(run.StyleId!);
                ParagraphStyleCascade.Resolve(document, paragraph).SpaceAfterPt.Should().Be(2);
                var resolved = RunStyleCascade.Resolve(document, paragraph, run);
                resolved.FontFamily.Should().Be("Carlito"); resolved.FontSizePt.Should().Be(14);
                resolved.Underline.Should().BeTrue(); resolved.Strikethrough.Should().BeFalse();
                resolved.Bold.Should().Be(row == 0); resolved.Italic.Should().Be(column == 1); resolved.ColorHex.Should().Be("#602B80");
            }
        }
    }

    private static void AssertDocx(TextDocument document, string first, string last, bool mapped)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(input);
            var table = xml.Descendants(W + "tbl").Should().ContainSingle().Which;
            table.Elements(W + "tr").Should().HaveCount(2);
            table.Elements(W + "tr").Select(row => row.Elements(W + "tc").Count()).Should().Equal(2, 2);
            table.Descendants(W + "tblGrid").Single().Elements(W + "gridCol")
                .Select(column => (string?)column.Attribute(W + "w")).Should().Equal("1920", "2880");
            table.Descendants(W + "pStyle").Should().HaveCount(4); table.Descendants(W + "rStyle").Should().HaveCount(4);
        }
        bytes.Position = 0; var reopened = DocxReader.Read(bytes);
        reopened.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        ((Paragraph)reopened.Blocks[0]).PlainText.Should().Be(first); ((Paragraph)reopened.Blocks[2]).PlainText.Should().Be(last);
        AssertTable(reopened, (Table)reopened.Blocks[1], mapped);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private static Window Show(DocumentView view)
    {
        var window = new Window { Width = 900, Height = 750, Content = view }; window.Show(); window.UpdateLayout();
        view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750)); return window;
    }
}
