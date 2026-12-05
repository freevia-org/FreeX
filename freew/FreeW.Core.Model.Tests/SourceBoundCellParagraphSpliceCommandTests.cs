using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class SourceBoundCellParagraphSpliceCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SplitMapsChildHintsAndPreservesRawFieldMetadataWithoutAliasingCallerOrOrphanedRuns(bool nested)
    {
        var f = Create(nested); var before = Snapshot(f.Document); var rawSource = JsonSerializer.Serialize(f.Source);
        var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(f.Source, 1, "cached-source".Length, afterAtomic: true)!;
        split.Should().HaveCount(2); var command = Command(f, split); command.Should().NotBeNull();
        split[0].Runs[1].Text = "CALLER_CHANGED_CACHE"; split[0].StyleId = "CallerStyle";
        var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(command!);
        f.Cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("head cached-source", "tail", "AFTER");
        f.Cell.NestedTableParagraphOffsets.Should().Equal(2);
        var accepted = f.Cell.Paragraphs.ToArray(); var field = accepted[0].Runs[1];
        field.Text.Should().Be("cached-source"); field.FieldKind.Should().Be(RunFieldKind.PageNumber); field.FieldLocked.Should().BeTrue();
        field.StyleId.Should().Be("FieldCharacter"); field.HyperlinkTooltip.Should().Be("field metadata");
        accepted.Take(2).Should().OnlyContain(paragraph => paragraph.StyleId == "SourceStyle"
            && paragraph.MarkFormatting == f.Source.MarkFormatting && ReferenceEquals(paragraph.BlockContentControl, f.Source.BlockContentControl));
        accepted.SelectMany(paragraph => paragraph.BookmarkNames).Should().ContainSingle(name => name == "source_mark");
        JsonSerializer.Serialize(f.Source).Should().Be(rawSource, "the removed source graph is not edited by planning or publication");
        var after = Snapshot(f.Document); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        f.Cell.Paragraphs.Should().Equal(f.Source, f.After); f.Cell.NestedTableParagraphOffsets.Should().Equal(1);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        field.Text = "ORPHANED_ACCEPTED_CACHE";
        bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
        f.Cell.Paragraphs.Should().Equal(accepted); f.Cell.Paragraphs[0].Runs[1].Text.Should().Be("cached-source");
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("ancestor")]
    [InlineData("cell")]
    [InlineData("row")]
    [InlineData("paragraph")]
    [InlineData("child")]
    [InlineData("hint")]
    [InlineData("wrapper")]
    [InlineData("control")]
    public void EqualDataOrAddressChangesAfterPlanningCannotAcquireTheSpliceAndDoNotClearRedo(string kind)
    {
        var f = Create(nested: true); var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true })); bus.Undo().Should().BeTrue();
        var command = Command(f, Split(f.Source))!; var restore = Replace(f, kind); var foreignBefore = Snapshot(f.Document);
        var rawBefore = JsonSerializer.Serialize(f.Source); var notifications = 0; bus.Changed += () => notifications++;
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(foreignBefore); JsonSerializer.Serialize(f.Source).Should().Be(rawBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue(); notifications.Should().Be(0);
        restore(); bus.Execute(command); f.Cell.Paragraphs.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("ancestor")]
    [InlineData("cell")]
    [InlineData("row")]
    [InlineData("paragraph")]
    [InlineData("child")]
    [InlineData("hint")]
    [InlineData("wrapper")]
    [InlineData("control")]
    public void ForeignOwnershipRefusesUndoAndRedoWithoutTouchingEitherGraph(string kind)
    {
        var f = Create(nested: true); var bus = new DocumentCommandBus(new Context(f.Document));
        var before = Snapshot(f.Document); bus.Execute(Command(f, Split(f.Source))!); var after = Snapshot(f.Document);
        var restore = Replace(f, kind); var foreignAfter = Snapshot(f.Document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignAfter);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        restore(); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        restore = Replace(f, kind); var foreignBefore = Snapshot(f.Document);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(foreignBefore);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        restore(); bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordedOuterGroupRestoresSplitSourcesBeforeTheirFormattingAndLaterSpliceReplays(bool decorated)
    {
        var f = Create(nested: true); var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        bus.BeginUndoGroup(); bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true }));
        using (var scope = decorated ? bus.BeginCommandScope() : null)
        {
            bus.Execute(Command(f, Split(f.Source))!);
            var head = f.Cell.Paragraphs[0]; var tail = f.Cell.Paragraphs[1];
            var owner = ParagraphFormattingTarget.ForCellPath(f.Document, 1, f.Ancestors, 0, 0, 1, tail);
            bus.Execute(new SourceBoundParagraphFormattingCommand(owner, tail.Formatting with { Alignment = TextAlignment.Center }));
            var joined = DocumentModelCloner.CloneParagraph(head, RevisionClonePolicy.Preserve);
            joined.Runs.AddRange(tail.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
            bus.Execute(SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 1, f.Ancestors, 0, 0, 0,
                [head, tail], [joined], "join accepted paragraphs")!);
            if (scope is not null) scope.Commit("decorated edit", child => new Opaque(child)).Should().BeTrue();
        }
        bus.CommitUndoGroup("outer editing gesture"); var after = Snapshot(f.Document);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
            f.Cell.Paragraphs.Should().Equal(f.Source, f.After); f.Cell.NestedTableParagraphOffsets.Should().Equal(1);
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
            bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
            bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        }
    }

    [Fact]
    public void MissingAndTiedHintsKeepTheirRawRepresentationAcrossSplitHistory()
    {
        var f = Create(nested: false); var a = f.Cell.NestedTables[0]; var b = Table.Create(1, 1); var missing = Table.Create(1, 1);
        f.Cell.NestedTables.AddRange([b, missing]); f.Cell.NestedTableParagraphOffsets.Add(1);
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        bus.Execute(Command(f, Split(f.Source))!);
        f.Cell.NestedTableParagraphOffsets.Should().Equal(2, 2); f.Cell.NestedTables.Should().Equal(a, b, missing);
        var after = Snapshot(f.Document); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        f.Cell.NestedTableParagraphOffsets.Should().Equal(1, 1); bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
    }

    [Fact]
    public void DestructiveCrossChildSpliceAndExplicitSameNodeNoOpHaveNoHistoryEffect()
    {
        var f = Create(nested: false); var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(new FormatParagraphRunsCommand(0, format => format with { Bold = true })); bus.Undo().Should().BeTrue();
        var before = Snapshot(f.Document);
        SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 1, f.Ancestors, 0, 0, 0,
            [f.Source, f.After], [new Paragraph("joined")]).Should().BeNull("the child lies inside the removed range");
        Command(f, [f.Source]).Should().BeNull("the exact same source node is an explicit no-op");
        Snapshot(f.Document).Should().Be(before); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void AForeignDocumentCannotApplyTheCommandEvenIfItSharesTheOriginalTable()
    {
        var f = Create(nested: true); var command = Command(f, Split(f.Source))!;
        var foreign = TextDocument.CreateEmpty(); foreign.Blocks.Clear(); foreign.Blocks.AddRange(f.Document.Blocks);
        var before = Snapshot(f.Document); var otherBefore = Snapshot(foreign);
        Action apply = () => new DocumentCommandBus(new Context(foreign)).Execute(command);
        apply.Should().Throw<InvalidOperationException>(); Snapshot(f.Document).Should().Be(before); Snapshot(foreign).Should().Be(otherBefore);
    }

    [Fact]
    public void LaterLockedSourceRefusesTheWholeCompositeBeforeAnEarlierOrdinarySibling()
    {
        var f = Create(nested: true); var command = Command(f, Split(f.Source))!;
        var sourceWrapper = f.Source.BlockContentControl!;
        f.Source.BlockContentControl = sourceWrapper with { LockMode = ContentControlLockMode.ContentLocked };
        var before = Snapshot(f.Document); var bus = new DocumentCommandBus(new Context(f.Document));
        var composite = new CompositeDocumentCommand("edit", [new FormatParagraphRunsCommand(0, format => format with { Bold = true }), command]);
        Action apply = () => bus.Execute(composite); apply.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        f.Source.BlockContentControl = sourceWrapper; bus.Execute(composite); bus.Undo().Should().BeTrue();
        ((Paragraph)f.Document.Blocks[0]).Runs[0].Formatting.Bold.Should().BeFalse();
    }

    [Fact]
    public void AnEmptyLegacyCellCanReceiveItsFirstParagraphWithoutMaterializingMissingHints()
    {
        var f = Create(nested: true); f.Cell.Paragraphs.Clear(); f.Cell.NestedTableParagraphOffsets.Clear();
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = Snapshot(f.Document);
        var command = SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 1, f.Ancestors, 0, 0, 0, [], [new Paragraph("authored")]);
        command.Should().NotBeNull(); f.Cell.Paragraphs.Should().BeEmpty(); f.Cell.NestedTableParagraphOffsets.Should().BeEmpty();
        bus.Execute(command!); f.Cell.Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("authored");
        f.Cell.NestedTableParagraphOffsets.Should().BeEmpty(); bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
    }

    private sealed record Fixture(TextDocument Document, Table Top, Table Table, TableCell Cell,
        Paragraph Source, Paragraph After, IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> Ancestors);
    private static Fixture Create(bool nested)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("ordinary sibling"));
        var mark = RunFormatting.Default with { Italic = true, FontSizePt = 15 };
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "source-region");
        var source = new Paragraph { StyleId = "SourceStyle", MarkFormatting = mark, BlockContentControl = wrapper,
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 9, SpaceAfterIsSet = true } };
        source.Runs.Add(new Run("head "));
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber, FieldLocked = true,
            StyleId = "FieldCharacter", HyperlinkTooltip = "field metadata" });
        source.Runs.Add(new Run("tail") { Control = new(ContentControlKind.RichText, Tag: "tail-owner") });
        source.BookmarkNames.Add("source_mark");
        var after = new Paragraph("AFTER"); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([source, after]); cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        var top = table;
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors = [];
        if (nested)
        {
            top = Table.Create(1, 1); var outer = top.Rows[0].Cells[0]; outer.Paragraphs.Clear();
            outer.Paragraphs.AddRange([new Paragraph("OUTERBEFORE"), new Paragraph("OUTERAFTER")]);
            outer.NestedTables.Add(table); outer.NestedTableParagraphOffsets.Add(1); ancestors = [(0, 0, 0)];
        }
        document.Blocks.Add(top); return new(document, top, table, cell, source, after, ancestors);
    }
    private static IReadOnlyList<Paragraph> Split(Paragraph source) =>
        StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(source, 1, "cached-source".Length, afterAtomic: true)!;
    private static SourceBoundCellParagraphSpliceCommand? Command(Fixture f, IReadOnlyList<Paragraph> replacement) =>
        SourceBoundCellParagraphSpliceCommand.TryCreate(f.Document, 1, f.Ancestors, 0, 0, 0, [f.Source], replacement);
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());

    private static Action Replace(Fixture f, string kind)
    {
        if (kind == "ancestor")
        {
            var original = f.Top.Rows[0].Cells[0];
            var copy = ((Table)DocumentModelCloner.CloneBlock(f.Top, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
            copy.NestedTables.Clear(); copy.NestedTables.Add(f.Table); f.Top.Rows[0].Cells[0] = copy;
            return () => f.Top.Rows[0].Cells[0] = original;
        }
        if (kind == "cell")
        {
            var copy = ((Table)DocumentModelCloner.CloneBlock(f.Table, RevisionClonePolicy.Preserve)).Rows[0].Cells[0];
            copy.Paragraphs.Clear(); copy.Paragraphs.AddRange(f.Cell.Paragraphs); copy.NestedTables.Clear(); copy.NestedTables.AddRange(f.Cell.NestedTables);
            f.Table.Rows[0].Cells[0] = copy; return () => f.Table.Rows[0].Cells[0] = f.Cell;
        }
        if (kind == "row")
        {
            var original = f.Table.Rows[0]; var copy = ((Table)DocumentModelCloner.CloneBlock(f.Table, RevisionClonePolicy.Preserve)).Rows[0];
            copy.Cells.Clear(); copy.Cells.AddRange(original.Cells); f.Table.Rows[0] = copy; return () => f.Table.Rows[0] = original;
        }
        if (kind == "paragraph")
        {
            var original = f.Cell.Paragraphs[0]; f.Cell.Paragraphs[0] = DocumentModelCloner.CloneParagraph(original, RevisionClonePolicy.Preserve);
            return () => f.Cell.Paragraphs[0] = original;
        }
        if (kind == "child")
        {
            var original = f.Cell.NestedTables[0]; f.Cell.NestedTables[0] = (Table)DocumentModelCloner.CloneBlock(original, RevisionClonePolicy.Preserve);
            return () => f.Cell.NestedTables[0] = original;
        }
        if (kind == "hint")
        { var original = f.Cell.NestedTableParagraphOffsets[0]; f.Cell.NestedTableParagraphOffsets[0] = 0; return () => f.Cell.NestedTableParagraphOffsets[0] = original; }
        var source = f.Cell.Paragraphs[0];
        if (kind == "wrapper")
        { var original = source.BlockContentControl!; source.BlockContentControl = original with { }; return () => source.BlockContentControl = original; }
        kind.Should().Be("control");
        var run = f.Cell.Paragraphs.SelectMany(paragraph => paragraph.Runs).First(item => item.Control is not null);
        var control = run.Control!; run.Control = control with { }; return () => run.Control = control;
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private sealed class Opaque(IDocumentCommand source) : IDocumentCommand
    {
        public string Label => source.Label;
        public void Apply(IDocumentCommandContext context) => source.Apply(context);
        public void Revert(IDocumentCommandContext context) => source.Revert(context);
    }
}
