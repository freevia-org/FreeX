using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class FormatParagraphRunsReplayTests
{
    [Theory]
    [InlineData("paragraph")]
    [InlineData("wrapper")]
    [InlineData("control")]
    [InlineData("kind")]
    public void FormattingRetainsItsActualSourceAcrossUndoAndRedoInsteadOfAcquiringEqualData(string kind)
    {
        var f = Create(); var command = new FormatParagraphRunsCommand(0, format => format with { Bold = true });
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        bus.Execute(command); var after = Snapshot(f.Document);
        var restore = Replace(f, kind); var foreignAfter = Snapshot(f.Document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignAfter);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        restore(); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        restore = Replace(f, kind); var foreignBefore = Snapshot(f.Document);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        restore(); bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
    }

    [Fact]
    public void AnAcceptedFormattingCommandCannotBeReusedInAForeignDocumentEvenWhenTheParagraphIsShared()
    {
        var f = Create(); var command = new FormatParagraphRunsCommand(0, format => format with { Bold = true });
        var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(command); bus.Undo().Should().BeTrue();
        var foreign = TextDocument.CreateEmpty(); foreign.Blocks.Clear(); foreign.Blocks.Add(f.Source);
        var before = Snapshot(f.Document); var otherBefore = Snapshot(foreign);
        Action apply = () => new DocumentCommandBus(new Context(foreign)).Execute(command);
        apply.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(before); Snapshot(foreign).Should().Be(otherBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void CapturedFormattingOwnerPreflightProtectsAnEarlierSiblingFromAPartialApply()
    {
        var f = Create(); var format = new FormatParagraphRunsCommand(0, run => run with { Bold = true });
        var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(format); bus.Undo().Should().BeTrue();
        var compound = new CompositeDocumentCommand("sibling and format", [
            new SourceBoundParagraphFormattingCommand(f.Document, 1, f.Sibling,
                f.Sibling.Formatting with { Alignment = TextAlignment.Center }), format]);
        var restore = Replace(f, "paragraph"); var before = Snapshot(f.Document);
        Action apply = () => bus.Execute(compound); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before); f.Sibling.Formatting.Alignment.Should().Be(TextAlignment.Left);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        restore(); bus.Redo().Should().BeTrue(); f.Source.Runs[0].Formatting.Bold.Should().BeTrue();
        f.Sibling.Formatting.Alignment.Should().Be(TextAlignment.Left);
    }

    [Fact]
    public void ARecordedFormattingGroupChecksEveryOwnerBeforeChangingEitherSiblingOnUndoOrRedo()
    {
        var f = Create(); var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        bus.BeginUndoGroup(); bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        bus.Execute(new SourceBoundParagraphFormattingCommand(f.Document, 1, f.Sibling,
            f.Sibling.Formatting with { Alignment = TextAlignment.Center })); bus.CommitUndoGroup("format both");
        var after = Snapshot(f.Document); var restore = Replace(f, "paragraph"); var foreignAfter = Snapshot(f.Document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignAfter);
        f.Sibling.Formatting.Alignment.Should().Be(TextAlignment.Center); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        restore(); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        restore = Replace(f, "control"); var foreignBefore = Snapshot(f.Document);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignBefore);
        f.Sibling.Formatting.Alignment.Should().Be(TextAlignment.Left); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        restore(); bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
    }

    [Fact]
    public void FormattingCapturesTheCreatedParagraphAtItsActualExecutionStageAndReplaysAfterItIsRestored()
    {
        var f = Create(); var created = new Paragraph("created"); var original = created.Runs[0].Formatting;
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        bus.BeginUndoGroup();
        bus.Execute(new InsertParagraphCommand(1, created));
        bus.Execute(new FormatParagraphRunsCommand(1, format => format with { Bold = true }));
        bus.Execute(new DeleteParagraphCommand(1)); bus.CommitUndoGroup("create format remove");
        var after = Snapshot(f.Document); created.Runs[0].Formatting.Bold.Should().BeTrue();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before); created.Runs[0].Formatting.Should().Be(original);
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
            bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after); created.Runs[0].Formatting.Bold.Should().BeTrue();
            bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        }
    }

    [Fact]
    public void AManualCompositeDoesNotInventRecordedAuthorityForUnexecutedIntermediateCellOwners()
    {
        var f = Create(); var context = new Context(f.Document); var split = Split(f)!;
        split.Apply(context); var head = f.Cell.Paragraphs[0]; var tail = f.Cell.Paragraphs[1];
        var joined = new Paragraph("joined");
        var join = SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 2, [], 0, 0, 0, [head, tail], [joined])!;
        split.Revert(context); var before = Snapshot(f.Document); var calls = 0;
        var manual = new CompositeDocumentCommand("manual", [
            new FormatParagraphRunsCommand(0, format => { calls++; return format with { Bold = true }; }), split, join]);
        var bus = new DocumentCommandBus(context); Action apply = () => bus.Execute(manual);
        apply.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(before); calls.Should().Be(0);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void AnUnknownSiblingStillPreventsAnOuterGroupFromClaimingRecordedIntermediateAuthority()
    {
        var f = Create(); var bus = new DocumentCommandBus(new Context(f.Document));
        bus.BeginUndoGroup(); bus.Execute(new Unknown(new FormatParagraphRunsCommand(0, format => format with { Bold = true })));
        bus.Execute(Split(f)!); var head = f.Cell.Paragraphs[0]; var tail = f.Cell.Paragraphs[1];
        bus.Execute(SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 2, [], 0, 0, 0,
            [head, tail], [new Paragraph("joined")])!); bus.CommitUndoGroup("unknown and structural");
        var after = Snapshot(f.Document); Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(after); f.Source.Runs[0].Formatting.Bold.Should().BeTrue();
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void MissingOrTrulyRunlessParagraphFormattingDoesNotConsumeAnExistingRedo()
    {
        var f = Create(); var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true })); bus.Undo().Should().BeTrue();
        f.Document.Blocks.Add(new Paragraph()); var before = Snapshot(f.Document);
        bus.Execute(new FormatParagraphRunsCommand(100, format => format with { Bold = true }));
        bus.Execute(new FormatParagraphRunsCommand(f.Document.Blocks.Count - 1, format => format with { Bold = true }));
        Snapshot(f.Document).Should().Be(before); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    private sealed record Fixture(TextDocument Document, Paragraph Source, Paragraph Sibling, TableCell Cell);
    private static Fixture Create()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var source = new Paragraph("format source") { BlockContentControl = new(BlockContentControlKind.Group, Tag: "source-region") };
        source.Runs[0].Control = new(ContentControlKind.RichText, Tag: "run-owner");
        var sibling = new Paragraph("ordinary sibling"); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([new Paragraph("structural"), new Paragraph("AFTER")]);
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        document.Blocks.AddRange([source, sibling, table]); return new(document, source, sibling, cell);
    }
    private static SourceBoundCellParagraphSpliceCommand? Split(Fixture f) =>
        SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 2, [], 0, 0, 0,
            [f.Cell.Paragraphs[0]], [new Paragraph("head"), new Paragraph("tail")]);
    private static Action Replace(Fixture f, string kind)
    {
        if (kind == "paragraph")
        { f.Document.Blocks[0] = DocumentModelCloner.CloneParagraph(f.Source, RevisionClonePolicy.Preserve); return () => f.Document.Blocks[0] = f.Source; }
        if (kind == "wrapper")
        { var original = f.Source.BlockContentControl!; f.Source.BlockContentControl = original with { }; return () => f.Source.BlockContentControl = original; }
        if (kind == "control")
        { var original = f.Source.Runs[0].Control!; f.Source.Runs[0].Control = original with { }; return () => f.Source.Runs[0].Control = original; }
        kind.Should().Be("kind"); f.Document.Blocks[0] = Table.Create(1, 1); return () => f.Document.Blocks[0] = f.Source;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private sealed class Unknown(IDocumentCommand source) : IDocumentCommand
    {
        public string Label => source.Label;
        public void Apply(IDocumentCommandContext context) => source.Apply(context);
        public void Revert(IDocumentCommandContext context) => source.Revert(context);
    }
}
