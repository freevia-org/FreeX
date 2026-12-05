using System.Text.Json;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class BodyTableCellParagraphSpliceTests
{
    [Fact]
    public void IndependentWrittenHintsAndMissingZeroRetainTheirOwnMembershipAndStoredOrder()
    {
        var cell = Cell(4); var first = cell.Paragraphs.ToArray();
        var a = Table.Create(1, 1); var b = Table.Create(1, 1); var missing = Table.Create(1, 1);
        cell.NestedTables.AddRange([a, b, missing]); cell.NestedTableParagraphOffsets.AddRange([2, 0]);
        var inserted = new Paragraph("inserted");
        BodyTableCellOrder.TrySpliceParagraphs(cell, 1, 0, [inserted]).Should().BeTrue();
        cell.NestedTableParagraphOffsets.Should().Equal(3, 0); cell.NestedTables.Should().Equal(a, b, missing);
        cell.Paragraphs.Should().Equal(first[0], inserted, first[1], first[2], first[3]);
        BodyTableCellOrder.Blocks(cell).Should().Equal(b, missing, first[0], inserted, first[1], a, first[2], first[3]);
    }

    [Fact]
    public void TiedChildBoundariesShiftTogetherWithoutSortingTheirChildren()
    {
        var cell = Cell(3); var paragraphs = cell.Paragraphs.ToArray();
        var a = Table.Create(1, 1); var b = Table.Create(1, 1); var tail = new Paragraph("tail");
        cell.NestedTables.AddRange([a, b]); cell.NestedTableParagraphOffsets.AddRange([1, 1]);
        BodyTableCellOrder.TrySpliceParagraphs(cell, 1, 0, [tail]).Should().BeTrue();
        cell.NestedTableParagraphOffsets.Should().Equal(2, 2);
        BodyTableCellOrder.Blocks(cell).Should().Equal(paragraphs[0], tail, a, b, paragraphs[1], paragraphs[2]);
    }

    [Fact]
    public void SpliceAcrossAnInterveningChildIsRefusedWithoutChangingRawData()
    {
        var cell = Cell(3); cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        var before = JsonSerializer.Serialize(cell);
        BodyTableCellOrder.TrySpliceParagraphs(cell, 0, 2, [new Paragraph("joined")]).Should().BeFalse();
        JsonSerializer.Serialize(cell).Should().Be(before);
    }

    [Fact]
    public void RemovingTheAuthoredFinalParagraphCannotStrandAChildAtCellEnd()
    {
        var cell = Cell(2); cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        var before = JsonSerializer.Serialize(cell);
        BodyTableCellOrder.TrySpliceParagraphs(cell, 1, 1, []).Should().BeFalse();
        JsonSerializer.Serialize(cell).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyEmptyCellReadsStayEmptyAndFirstAuthoredParagraphDoesNotMaterializeMissingHints(bool explicitHint)
    {
        var cell = Cell(0); var child = Table.Create(1, 1); cell.NestedTables.Add(child);
        if (explicitHint) cell.NestedTableParagraphOffsets.Add(0);
        BodyTableCellOrder.Blocks(cell).Should().Equal(child); cell.Paragraphs.Should().BeEmpty();
        var paragraph = new Paragraph("authored");
        BodyTableCellOrder.TrySpliceParagraphs(cell, 0, 0, [paragraph]).Should().BeTrue();
        BodyTableCellOrder.Blocks(cell).Should().Equal(child, paragraph);
        cell.NestedTableParagraphOffsets.Should().Equal(explicitHint ? new[] { 0 } : Array.Empty<int>());
    }

    private static TableCell Cell(int count)
    {
        var cell = new TableCell();
        for (var index = 0; index < count; index++) cell.Paragraphs.Add(new Paragraph("p" + index));
        return cell;
    }
}
