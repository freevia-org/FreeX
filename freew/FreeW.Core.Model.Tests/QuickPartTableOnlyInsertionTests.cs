using System.Text.Json;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartTableOnlyInsertionTests
{
    [Fact]
    public void CompleteTableWithoutOuterParagraphsInsertsBetweenTheOriginalPrefixAndSuffix()
    {
        var source = Source(); var table = (Table)source.Blocks.Single();
        var cell = table.Rows[0].Cells[0]; var paragraph = cell.Paragraphs.Single(); var run = paragraph.Runs.Single();
        var sourceStyles = source.Styles.ToArray(); var beforeSource = Snapshot(source);
        var captured = QuickPartRichCapture.CaptureBlocks(source, [new(table)]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured); captured.Issues.Should().BeEmpty();
        var content = captured.Content!;
        content.ExportData().Paragraphs.Should().BeEmpty();
        content.ExportData().Blocks.Should().ContainSingle().Which.Kind.Should().Be(QuickPartBlockKind.Table);
        var detached = content.Materialize().Document;
        detached.Blocks.Should().ContainSingle().Which.Should().BeOfType<Table>();
        AssertTable(detached, (Table)detached.Blocks[0]);
        detached.Blocks[0].Should().NotBeSameAs(table);

        var destination = TextDocument.CreateEmpty(); destination.Blocks.Clear(); destination.Styles.Clear();
        var original = new Paragraph("LEFTRIGHT"); destination.Blocks.Add(original);
        var before = Snapshot(destination); var bus = new DocumentCommandBus(new Context(destination));
        var initial = bus.GetCommittedState();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 4, out var target, out var refusal).Should().BeTrue(refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out refusal).Should().BeTrue(
            "a captured whole table owns structural before/after sides and needs no authored outer paragraph: {0}", refusal);
        command.Should().NotBeNull(); Snapshot(destination).Should().Be(before);
        bus.Execute(command!); command!.IsApplied.Should().BeTrue();
        destination.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        ((Paragraph)destination.Blocks[0]).PlainText.Should().Be("LEFT");
        ((Paragraph)destination.Blocks[2]).PlainText.Should().Be("RIGHT");
        var inserted = (Table)destination.Blocks[1]; AssertTable(destination, inserted);
        inserted.Should().NotBeSameAs(table); inserted.Rows[0].Cells[0].Should().NotBeSameAs(cell);
        command.CaretBlockIndex.Should().Be(2); command.CaretOffset.Should().Be(0);
        var accepted = bus.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
        var after = Snapshot(destination);
        bus.Undo().Should().BeTrue(); destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        Snapshot(destination).Should().Be(before); bus.GetCommittedState().Identity.Should().Be(initial.Identity);
        destination.Styles.Should().BeEmpty();
        bus.Redo().Should().BeTrue(); destination.Blocks[1].Should().BeSameAs(inserted);
        Snapshot(destination).Should().Be(after); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        AssertTable(destination, inserted);
        Snapshot(source).Should().Be(beforeSource); source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        table.Rows[0].Cells[0].Should().BeSameAs(cell); cell.Paragraphs.Single().Should().BeSameAs(paragraph);
        paragraph.Runs.Single().Should().BeSameAs(run);
        foreach (var pair in sourceStyles) source.Styles[pair.Key].Should().BeSameAs(pair.Value);
        var independent = content.Materialize().Document; AssertTable(independent, (Table)independent.Blocks.Single());
    }

    private static TextDocument Source()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = "Source Face", FontSizePt = 11 };
        document.Styles["CellP"] = new DocumentStyle { Id = "CellP", Name = "Cell paragraph", Type = StyleType.Paragraph,
            Run = new RunFormatting { FontFamily = "Source Face", FontSizePt = 14 } };
        document.Styles["CellC"] = new DocumentStyle { Id = "CellC", Name = "Cell character", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } };
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([96, 144]); table.PreferredWidthPt = 240;
        for (var row = 0; row < 2; row++) for (var column = 0; column < 2; column++)
        {
            var cell = table.Rows[row].Cells[column];
            cell.Borders = new CellBorders { Bottom = new(BorderLineStyle.Double, "#224466", .75) };
            cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph { StyleId = "CellP", Runs =
                { new Run($"{row}:{column}", new RunFormatting { Bold = row == 0, ColorHex = "#602B80" }) { StyleId = "CellC" } } });
        }
        document.Blocks.Add(table); return document;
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
                effective.FontFamily.Should().Be("Source Face"); effective.FontSizePt.Should().Be(14);
                effective.Underline.Should().BeTrue(); effective.Bold.Should().Be(row == 0); effective.ColorHex.Should().Be("#602B80");
            }
        }
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
