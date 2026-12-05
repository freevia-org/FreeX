using FreeW.Core.Model;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Presentation.Tests;

public sealed class TableCellPreferredWidthUndoTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }

    [Fact]
    public void TablePropertiesPointEditsUndoToTheOriginalTypedCellPreferences()
    {
        var document = new TextDocument(); var table = Table.Create(1, 4); document.Blocks.Add(table);
        TableCellPreferredWidth?[] expected =
        [new(TableCellWidthKind.Points, 72), new(TableCellWidthKind.Percent, 33.3), new(TableCellWidthKind.Auto), new(TableCellWidthKind.Nil)];
        for (var index = 0; index < expected.Length; index++) table.Rows[0].Cells[index].PreferredWidth = expected[index];
        var values = new TablePropertiesValues(
            PreferredWidthPt: 300, Alignment: TableAlignment.Left, TextWrapping: false, IndentFromLeftPt: null,
            DefaultCellMargins: new TableCellMargins(0, 0, 0, 0), CellSpacingPt: null,
            RowHeightPt: null, RowHeightRule: TableRowHeightRule.Auto, AllowRowBreak: true, RepeatHeaderRow: false,
            ColumnWidthPt: 120, CellPreferredWidthPt: 140, CellVerticalAlignment: TableCellVerticalAlignment.Top,
            CellMargins: null, CellWrapText: true, CellFitText: false);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new ApplyTablePropertiesCommand(0, 0, 1, values));
        table.Rows[0].Cells[1].WidthPt.Should().Be(140);
        bus.Undo().Should().BeTrue(); table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
        bus.Redo().Should().BeTrue(); bus.Undo().Should().BeTrue();
        table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
    }
}
