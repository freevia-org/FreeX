using FluentAssertions;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentNoteAnchorPlannerTests
{
    [Fact]
    public void ReferencesInBlock_ProjectsNestedReferencesWithoutInventingDirectCellCoordinates()
    {
        var table = new Table();
        var row = new TableRow { GridBefore = 1 };
        var cell = new TableCell { GridSpan = 2 };
        cell.Paragraphs.Add(new Paragraph { Runs = { new Run("abc"), new Run("") { FootnoteId = 7 } } });
        var nested = new Table();
        var nestedRow = new TableRow();
        var nestedCell = new TableCell();
        nestedCell.Paragraphs.Add(new Paragraph { Runs = { Run.FootnoteReference(8) } });
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);
        cell.NestedTables.Add(nested);
        row.Cells.Add(cell);
        table.Rows.Add(row);

        var anchors = DocumentNoteAnchorPlanner.ReferencesInBlock(table, 4, footnote: true).ToArray();
        anchors.Should().HaveCount(2);
        anchors[0].Id.Should().Be(7);
        anchors[0].Position.Should().Be(DocumentNoteMarkerPosition.TableCell(4, 0, 1, 0, 3));
        anchors[1].Id.Should().Be(8);
        anchors[1].Position.Should().BeNull();
    }

    [Theory]
    [InlineData(2, 0, 1, 2)]
    [InlineData(null, 1, 1, 1)]
    [InlineData(null, 1, 2, null)]
    [InlineData(null, null, 2, null)]
    [InlineData(null, 1, null, null)]
    public void ResolvePage_RequiresAnAnchorOrAgreeingNeighbors(int? anchor, int? before, int? after, int? expected)
    {
        DocumentNoteAnchorPlanner.ResolvePage(anchor, before, after).Should().Be(expected);
    }
}
