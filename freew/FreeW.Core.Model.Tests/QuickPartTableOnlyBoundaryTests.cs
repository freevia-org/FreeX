using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartTableOnlyBoundaryTests
{
    [Theory]
    [InlineData(0, 0, "", "ABCDEF")]
    [InlineData(6, 6, "ABCDEF", "")]
    [InlineData(0, 6, "", "")]
    public void WholeBlocksKeepRealDestinationEdgesAtStartEndAndWholeTextReplacement(int from, int to, string prefix, string suffix)
    {
        var content = CaptureTable(out var source); var sourceTable = source.Blocks.Single();
        var destination = TextDocument.CreateEmpty(); destination.Blocks.Clear(); destination.Styles.Clear();
        var original = new Paragraph("ABCDEF") { Formatting = new ParagraphFormatting { IndentLeftPt = 9, IndentLeftIsSet = true },
            MarkFormatting = new RunFormatting { FontSizePt = 15 } };
        destination.Blocks.Add(original); var bus = new DocumentCommandBus(new Context(destination));
        var initial = bus.GetCommittedState();
        QuickPartBodyInsertTarget.TryCapture(destination, 0, from, 0, to, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content, out var command, out var refusal).Should().BeTrue(refusal);
        destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        bus.Execute(command!); command!.IsApplied.Should().BeTrue();
        destination.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        var first = (Paragraph)destination.Blocks[0]; var last = (Paragraph)destination.Blocks[2];
        first.PlainText.Should().Be(prefix); last.PlainText.Should().Be(suffix);
        first.Formatting.Should().Be(original.Formatting); last.Formatting.Should().Be(original.Formatting);
        first.MarkFormatting.Should().Be(original.MarkFormatting); last.MarkFormatting.Should().Be(original.MarkFormatting);
        command.CaretBlockIndex.Should().Be(2); command.CaretOffset.Should().Be(0);
        var inserted = (Table)destination.Blocks[1]; inserted.ColumnWidthsPt.Should().Equal(96, 144);
        inserted.Rows[1].Cells[1].PlainText.Should().Be("B2"); inserted.Should().NotBeSameAs(sourceTable);
        var accepted = bus.GetCommittedState(); bus.Undo().Should().BeTrue();
        destination.Blocks.Should().ContainSingle().Which.Should().BeSameAs(original);
        bus.GetCommittedState().Identity.Should().Be(initial.Identity);
        bus.Redo().Should().BeTrue(); destination.Blocks[1].Should().BeSameAs(inserted);
        bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        source.Blocks.Should().ContainSingle().Which.Should().BeSameAs(sourceTable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualDestinationOwnerReplacementCannotRetargetPreparationOrRedo(bool afterUndo)
    {
        var content = CaptureTable(out _); var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var original = new Paragraph("TARGET"); document.Blocks.Add(original);
        var bus = new DocumentCommandBus(new Context(document));
        QuickPartBodyInsertTarget.TryCapture(document, 0, 3, 0, 3, out var target, out _).Should().BeTrue();
        QuickPartBodyInsertCommand? command = null;
        if (afterUndo)
        {
            QuickPartBodyInsertCommand.TryPrepare(target!, content, out command, out _).Should().BeTrue();
            bus.Execute(command!); bus.Undo().Should().BeTrue();
        }
        var replacement = DocumentModelCloner.CloneParagraph(original, RevisionClonePolicy.Preserve);
        document.Blocks[0] = replacement; var state = bus.GetCommittedState();
        if (afterUndo)
        {
            Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
            bus.CanRedo.Should().BeTrue();
        }
        else QuickPartBodyInsertCommand.TryPrepare(target!, content, out command, out _).Should().BeFalse();
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(replacement);
        replacement.PlainText.Should().Be("TARGET"); bus.GetCommittedState().Identity.Should().Be(state.Identity);
    }

    [Fact]
    public void PhysicalSelectionOwnsBothSidesOfOneTextlessBlockAndRefusesAnEqualReplacement()
    {
        _ = CaptureTable(out var document); var table = document.Blocks.Single();
        DocumentBlockSelection.TryCapture(document, table, table, out var selection).Should().BeTrue();
        selection!.IsCurrent.Should().BeTrue(); selection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        selection.Start.Should().Be(new DocumentBlockBoundary(table, DocumentBlockSide.Before));
        selection.End.Should().Be(new DocumentBlockBoundary(table, DocumentBlockSide.After));
        var replacement = DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve); document.Blocks[0] = replacement;
        selection.IsCurrent.Should().BeFalse();
        DocumentBlockSelection.TryCapture(document, table, table, out _).Should().BeFalse();
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(replacement);
    }
    private static QuickPartRichContent CaptureTable(out TextDocument source)
    {
        source = QuickPartTableBlockContractTests.Source(); var table = source.Blocks.OfType<Table>().Single();
        source.Blocks.Clear(); source.Blocks.Add(table);
        var captured = QuickPartRichCapture.CaptureBlocks(source, [new(table)]);
        captured.Status.Should().Be(QuickPartRichCaptureStatus.Captured); return captured.Content!;
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
