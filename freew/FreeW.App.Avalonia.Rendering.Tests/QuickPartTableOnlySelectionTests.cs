using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class QuickPartTableOnlySelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task PublicSelectAllOwnsAWholeTableWithoutInventingOuterParagraphs() => Session.Dispatch(() =>
    {
        var source = Source(); var table = (Table)source.Blocks.Single();
        var cell = table.Rows[0].Cells[0]; var paragraph = cell.Paragraphs.Single(); var run = paragraph.Runs.Single();
        var sourceStyles = source.Styles.ToArray(); var beforeSource = Snapshot(source);
        AssertTable(source, table); AssertDocx(source, expectedFirst: null, expectedLast: null);
        using var sourceOwner = new OpenDocumentEditingSession(source);
        var view = new DocumentView(); view.AttachDocument(sourceOwner); var window = Show(view);
        try
        {
            view.Focus().Should().BeTrue(); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var sourceState = sourceOwner.GetCommittedState();
            // Select All is the complete physical block action. Equal numeric text endpoints alone
            // cannot prove before/after sides of a textless top-level table.
            view.SelectAll();
            source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            Snapshot(source).Should().Be(beforeSource); sourceOwner.GetCommittedState().Should().Be(sourceState);
            var captured = view.CaptureQuickPartSelection();
            captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured,
                "public Select All must own the complete physical table even when there are no BODY paragraph endpoints");
            captured.Content.Should().NotBeNull(); captured.Issues.Should().BeEmpty();
            var content = captured.Content!; var materialized = content.Materialize().Document;
            materialized.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>();
            AssertTable(materialized, (Table)materialized.Blocks[0]);
            materialized.Blocks[0].Should().NotBeSameAs(table);
            AssertDocx(materialized, expectedFirst: null, expectedLast: null);

            var target = DocumentEmbeddedFontTests.Document(); target.Blocks.Clear(); target.Styles.Clear();
            var original = new Paragraph("LEFTDROPRIGHT"); target.Blocks.Add(original); var before = Snapshot(target);
            using var owner = new OpenDocumentEditingSession(target);
            var editor = new DocumentView(); editor.AttachDocument(owner); var targetWindow = Show(editor);
            try
            {
                editor.Focus().Should().BeTrue(); editor.FindNext("DROP").Should().BeTrue(); editor.SelectedText.Should().Be("DROP");
                var initial = owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
                var faults = new List<DocumentCommittedObserverFault>();
                using var observe = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
                var invocation = editor.CaptureQuickPartInsertion(); invocation.Should().NotBeNull();
                editor.TryInsertQuickPart(invocation!, content).Should().BeTrue();
                target.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
                ((Paragraph)target.Blocks[0]).PlainText.Should().Be("LEFT");
                ((Paragraph)target.Blocks[2]).PlainText.Should().Be("RIGHT");
                var inserted = (Table)target.Blocks[1]; AssertTable(target, inserted); inserted.Should().NotBeSameAs(table);
                var accepted = owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
                transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
                faults.Should().BeEmpty(); editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
                AssertDocx(target, "LEFT", "RIGHT"); var after = Snapshot(target);
                editor.Undo(); Snapshot(target).Should().Be(before);
                target.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
                target.Styles.Should().BeEmpty(); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
                editor.Redo(); Snapshot(target).Should().Be(after); target.Blocks[1].Should().BeSameAs(inserted);
                owner.GetCommittedState().Identity.Should().Be(accepted.Identity); editor.CanRedo.Should().BeFalse();
                AssertDocx(target, "LEFT", "RIGHT");
                transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                    DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
                faults.Should().BeEmpty();
            }
            finally { targetWindow.Close(); }
            Snapshot(source).Should().Be(beforeSource); source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            table.Rows[0].Cells[0].Should().BeSameAs(cell); cell.Paragraphs.Single().Should().BeSameAs(paragraph);
            paragraph.Runs.Single().Should().BeSameAs(run);
            foreach (var pair in sourceStyles) source.Styles[pair.Key].Should().BeSameAs(pair.Value);
            sourceOwner.GetCommittedState().Should().Be(sourceState); view.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static TextDocument Source()
    {
        var source = DocumentEmbeddedFontTests.Document(); source.Blocks.Clear(); source.Styles.Clear();
        source.Styles["CellP"] = new DocumentStyle { Id = "CellP", Name = "Cell paragraph", Type = StyleType.Paragraph,
            Run = new RunFormatting { FontFamily = "Carlito", FontSizePt = 14 } };
        source.Styles["CellC"] = new DocumentStyle { Id = "CellC", Name = "Cell character", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]); table.PreferredWidthPt = 240;
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
        {
            var cell = table.Rows[row].Cells[column];
            cell.Borders = new CellBorders { Bottom = new(BorderLineStyle.Double, "#224466", .75) };
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph { StyleId = "CellP", Runs =
                { new Run($"{row}:{column}", new RunFormatting { Bold = row == 0, ColorHex = "#602B80" }) { StyleId = "CellC" } } });
        }
        source.Blocks.Add(table); return source;
    }
    private static void AssertTable(TextDocument document, Table table)
    {
        table.ColumnWidthsPt.Should().Equal(96, 144); table.Rows.Should().HaveCount(2); table.PreferredWidthPt.Should().Be(240);
        for (var row = 0; row < 2; row++)
        {
            table.Rows[row].Cells.Should().HaveCount(2);
            for (var column = 0; column < 2; column++)
            {
                var cell = table.Rows[row].Cells[column]; cell.Borders!.Bottom.Should().Be(new CellBorderEdge(BorderLineStyle.Double, "#224466", .75));
                var paragraph = cell.Paragraphs.Should().ContainSingle().Which; var run = paragraph.Runs.Should().ContainSingle().Which;
                run.Text.Should().Be($"{row}:{column}"); paragraph.StyleId.Should().Be("CellP"); run.StyleId.Should().Be("CellC");
                var effective = RunStyleCascade.Resolve(document, paragraph, run);
                effective.FontFamily.Should().Be("Carlito"); effective.FontSizePt.Should().Be(14);
                effective.Underline.Should().BeTrue(); effective.Bold.Should().Be(row == 0); effective.ColorHex.Should().Be("#602B80");
            }
        }
    }
    private static void AssertDocx(TextDocument document, string? expectedFirst, string? expectedLast)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(input);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var table = xml.Descendants(w + "tbl").Should().ContainSingle().Which;
            table.Elements(w + "tr").Select(row => row.Elements(w + "tc").Count()).Should().Equal(2, 2);
            table.Descendants(w + "gridCol").Select(column => (string?)column.Attribute(w + "w")).Should().Equal("1920", "2880");
            table.Descendants(w + "rStyle").Should().HaveCount(4); table.Descendants(w + "pStyle").Should().HaveCount(4);
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); AssertTable(fresh, fresh.Blocks.OfType<Table>().Single());
        if (expectedFirst is not null)
        {
            fresh.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
            ((Paragraph)fresh.Blocks[0]).PlainText.Should().Be(expectedFirst); ((Paragraph)fresh.Blocks[2]).PlainText.Should().Be(expectedLast);
        }
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private static Window Show(DocumentView view)
    {
        var window = new Window { Width = 900, Height = 750, Content = view }; window.Show(); window.UpdateLayout();
        view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750)); return window;
    }
}
