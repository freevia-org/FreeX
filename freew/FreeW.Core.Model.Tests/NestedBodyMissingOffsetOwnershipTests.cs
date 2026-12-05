using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class NestedBodyMissingOffsetOwnershipTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void MissingHintsCaptureTheOriginalPathAndReplayWithoutAuthoringAnyOffsets(int depth)
    {
        var f = Create(depth); var before = Snapshot(f.Document);
        var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(Command(f));
        f.Source.PlainText.Should().Be("cached-sourceafter"); var after = Snapshot(f.Document);
        f.Source.Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
        f.Source.Runs[0].Text.Should().Be("cached-source");
        foreach (var cell in f.Ancestors) cell.NestedTableParagraphOffsets.Should().BeEmpty();
        bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        bus.Redo().Should().BeTrue(); Snapshot(f.Document).Should().Be(after);
        foreach (var cell in f.Ancestors) cell.NestedTableParagraphOffsets.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AShortHintListDoesNotDisqualifyTheCapturedSourceOrMaterializeTheMissingTail(int authored)
    {
        var f = Create(1); var cell = f.Ancestors[0]; cell.NestedTables.Add(Table.Create(1, 1));
        cell.NestedTableParagraphOffsets.Add(authored); var before = Snapshot(f.Document);
        var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(Command(f));
        cell.NestedTableParagraphOffsets.Should().Equal(authored);
        bus.Undo().Should().BeTrue(); Snapshot(f.Document).Should().Be(before);
        bus.Redo().Should().BeTrue(); cell.NestedTableParagraphOffsets.Should().Equal(authored);
    }

    [Fact]
    public void AuthoringAnEquivalentZeroDoesNotAcquireThePreviousMissingHintHistory()
    {
        var f = Create(1); var bus = new DocumentCommandBus(new Context(f.Document)); bus.Execute(Command(f));
        var cell = f.Ancestors[0]; cell.NestedTableParagraphOffsets.Add(0); var before = Snapshot(f.Document);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        cell.NestedTableParagraphOffsets.Clear(); bus.Undo().Should().BeTrue();
        f.Source.PlainText.Should().Be("cached-sourcebefore");
    }

    [Theory]
    [InlineData(0, 2)]
    public void ExplicitOutOfRangeHintsStillRefuseWithoutChangingTheSource(int first, int second)
    {
        var f = Create(1); var cell = f.Ancestors[0]; cell.NestedTables.Add(Table.Create(1, 1));
        cell.NestedTableParagraphOffsets.AddRange([first, second]); var before = Snapshot(f.Document);
        Action capture = () => Command(f); capture.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before);
    }

    [Fact]
    public void ExtraHintsStillRefuseWithoutChangingTheSource()
    {
        var f = Create(1); var cell = f.Ancestors[0]; cell.NestedTables.Add(Table.Create(1, 1));
        cell.NestedTableParagraphOffsets.AddRange([0, 0, 0]); var before = Snapshot(f.Document);
        Action capture = () => Command(f); capture.Should().Throw<InvalidOperationException>();
        Snapshot(f.Document).Should().Be(before);
    }

    private sealed record Fixture(TextDocument Document, Paragraph Source, TableCell[] Ancestors,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> Path);
    private static Fixture Create(int depth)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); var root = Table.Create(1, 1);
        document.Blocks.Add(root); var current = root; var ancestors = new List<TableCell>();
        for (var index = 0; index < depth; index++)
        {
            var cell = current.Rows[0].Cells[0]; ancestors.Add(cell); cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("first parent")); cell.Paragraphs.Add(new Paragraph("final parent"));
            var nested = Table.Create(1, 1); cell.NestedTables.Add(nested); current = nested;
        }
        var source = new Paragraph { StyleId = "RawNestedSource", MarkFormatting = RunFormatting.Default with { Italic = true } };
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); source.Runs.Add(new Run("before"));
        current.Rows[0].Cells[0].Paragraphs.Clear(); current.Rows[0].Cells[0].Paragraphs.Add(source);
        return new(document, source, ancestors.ToArray(), Enumerable.Repeat((0, 0, 0), depth).ToArray());
    }
    private static SourceBoundParagraphRunEditCommand Command(Fixture f) => SourceBoundParagraphRunEditCommand.ForCellPath(
        f.Document, 0, f.Path, 0, 0, 0, f.Source, StoryParagraphRunEditPlanner.PlanReplace(f.Source, 13, 19, [new Run("after")])!);
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
