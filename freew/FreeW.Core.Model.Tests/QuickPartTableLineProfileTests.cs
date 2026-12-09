using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartTableLineProfileTests
{
    [Fact]
    public void ImportedOmittedCellLineProfileCannotSilentlyBecomeNativeDuringInsertion()
    {
        var source = Document("BEFORE");
        source.Preserved.DocumentDefaults = new PreservedDocumentDefaults(null, null, null);
        source.UseWordApplicationDefaultLineSpacing = true;
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0]; var paragraph = cell.Paragraphs.Single();
        var run = new Run("CELL"); paragraph.Runs.Add(run);
        source.Blocks.Add(table); source.Blocks.Add(new Paragraph("AFTER"));
        var destination = Document("LEFTdropRIGHT"); var original = (Paragraph)destination.Blocks.Single();
        var originalRun = original.Runs.Single();

        source.Preserved.DocumentDefaults.Should().NotBeNull();
        source.Preserved.DocumentDefaults!.HasSourceRoot.Should().BeFalse();
        source.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
        destination.Preserved.DocumentDefaults.Should().BeNull();
        destination.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        source.DefaultRun.Should().Be(destination.DefaultRun);
        source.DefaultParagraph.Should().Be(destination.DefaultParagraph);
        ParagraphStyleCascade.Resolve(source, paragraph).Should()
            .BeEquivalentTo(ParagraphStyleCascade.Resolve(destination, original));
        RunStyleCascade.Resolve(source, paragraph, run).Should()
            .Be(RunStyleCascade.Resolve(destination, original, originalRun));
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
        paragraph.Formatting.LineRule.Should().Be(LineSpacingRule.Multiple);
        paragraph.Formatting.LineSpacing.Should().Be(ParagraphFormatting.Default.LineSpacing);
        paragraph.MarkFormatting.Should().BeNull();
        cell.WrapText.Should().BeTrue(); cell.FitText.Should().BeFalse();
        cell.TextDirection.Should().Be(CellTextDirection.Horizontal);

        var captured = QuickPartRichCapture.CaptureBlocks(source,
            [new(source.Blocks[0], new((Paragraph)source.Blocks[0], 0, 6, true)),
             new(table), new(source.Blocks[2], new((Paragraph)source.Blocks[2], 0, 5, false))]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        var materialized = captured.Content!.Materialize();
        materialized.Document.Preserved.DocumentDefaults.Should().NotBeNull();
        materialized.Document.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
        ((Table)materialized.Document.Blocks[1]).Rows[0].Cells[0].Paragraphs[0]
            .Formatting.LineSpacingIsSet.Should().BeFalse();
        // This is a source-context contract, not a physical font/line-height measurement.
        var bus = new DocumentCommandBus(new Context(destination)); var state = bus.GetCommittedState();
        var sourceBlocks = source.Blocks.ToArray(); var destinationBlocks = destination.Blocks.ToArray();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, 4, 0, 8, out var target, out var refusal)
            .Should().BeTrue(refusal);
        QuickPartBodyInsertCommand.TryPrepare(target!, captured.Content, out var command, out refusal)
            .Should().BeFalse("the omitted imported cell profile has no source-preserving native projection");
        command.Should().BeNull(); refusal.Should().NotBeNullOrEmpty();
        destination.Blocks.Should().Equal(destinationBlocks);
        destination.Blocks[0].Should().BeSameAs(original); original.Runs.Single().Should().BeSameAs(originalRun);
        original.PlainText.Should().Be("LEFTdropRIGHT");
        destination.Styles.Should().BeEmpty(); destination.EmbeddedFonts.Should().BeEmpty();
        destination.Preserved.DocumentDefaults.Should().BeNull();
        destination.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        bus.GetCommittedState().Should().Be(state);
        source.Blocks.Should().Equal(sourceBlocks); source.Blocks[1].Should().BeSameAs(table);
        cell.Paragraphs.Single().Should().BeSameAs(paragraph); paragraph.Runs.Single().Should().BeSameAs(run);
        run.Text.Should().Be("CELL"); source.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
    }

    private static TextDocument Document(string text)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = "Test Face", FontSizePt = 11, LanguageTag = "en-US" };
        document.UseWordApplicationDefaultRunFormatting = false;
        document.UseWordApplicationDefaultLineSpacing = false;
        document.Preserved.DocumentDefaults = null;
        document.Blocks.Add(new Paragraph(text)); return document;
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
