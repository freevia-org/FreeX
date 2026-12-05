using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class TableCellPreferredWidthTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }

    [Theory]
    [InlineData(TableCellWidthKind.Points, 72)]
    [InlineData(TableCellWidthKind.Percent, 33.3)]
    [InlineData(TableCellWidthKind.Auto, 0)]
    [InlineData(TableCellWidthKind.Nil, 0)]
    public void TypedJsonSurvivesLegacyPropertiesInEitherOrder(TableCellWidthKind kind, double value)
    {
        var expected = new TableCellPreferredWidth(kind, value);
        var typed = JsonSerializer.Serialize(expected);
        foreach (var legacy in new[] { "null", "123" })
            foreach (var json in new[]
            {
                "{\"PreferredWidth\":" + typed + ",\"WidthPt\":" + legacy + "}",
                "{\"WidthPt\":" + legacy + ",\"PreferredWidth\":" + typed + "}",
            })
            {
                var cell = JsonSerializer.Deserialize<TableCell>(json)!;
                cell.PreferredWidth.Should().Be(expected);
                cell.WidthPt.Should().Be(kind == TableCellWidthKind.Points ? value : null);
                JsonSerializer.Deserialize<TableCell>(JsonSerializer.Serialize(cell))!.PreferredWidth.Should().Be(expected);
            }
    }

    [Fact]
    public void ExplicitTypedNullWinsOverLegacyPositiveInBothOrders()
    {
        foreach (var json in new[]
        {
            "{\"PreferredWidth\":null,\"WidthPt\":123}",
            "{\"WidthPt\":123,\"PreferredWidth\":null}",
        })
            JsonSerializer.Deserialize<TableCell>(json)!.PreferredWidth.Should().BeNull();
    }

    [Theory]
    [InlineData("123", 123d)]
    [InlineData("0", 0d)]
    [InlineData("null", null)]
    public void OldJsonPointAndNullValuesKeepTheirCompatibilityContract(string value, double? expected)
    {
        var cell = JsonSerializer.Deserialize<TableCell>("{\"WidthPt\":" + value + "}")!;
        cell.WidthPt.Should().Be(expected);
        cell.PreferredWidth.Should().Be(expected is { } points ? new TableCellPreferredWidth(TableCellWidthKind.Points, points) : null);
        JsonSerializer.Deserialize<TableCell>(JsonSerializer.Serialize(cell))!.WidthPt.Should().Be(expected);
    }

    [Fact]
    public void PointFacadeExplicitlyReplacesOrClearsAPercentage()
    {
        var cell = new TableCell { PreferredWidth = new(TableCellWidthKind.Percent, 50) };
        cell.WidthPt.Should().BeNull();
        cell.WidthPt = 72;
        cell.PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Points, 72));
        cell.WidthPt = null;
        cell.PreferredWidth.Should().BeNull();
    }

    [Fact]
    public void NestedCloneAndComparisonKeepEveryUnitWithoutAliasingCellOwners()
    {
        var document = new TextDocument(); var table = Table.Create(1, 4); document.Blocks.Add(table);
        var expected = Preferences();
        for (var index = 0; index < expected.Length; index++) table.Rows[0].Cells[index].PreferredWidth = expected[index];
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 37.5);
        table.Rows[0].Cells[0].NestedTables.Add(nested); table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        foreach (var clone in new[]
        {
            (Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve),
            DocumentCompare.Compare(new TextDocument(), document, "Reviewer", "2026-01-01T00:00:00Z").Blocks.OfType<Table>().Single(),
        })
        {
            clone.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
            clone.Rows[0].Cells[0].Should().NotBeSameAs(table.Rows[0].Cells[0]);
            clone.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Percent, 37.5));
        }
        table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoFitAndDistributeUndoRestoreTypedWidths(bool distribute)
    {
        var document = new TextDocument(); var table = Table.Create(1, 4); document.Blocks.Add(table);
        var expected = Preferences();
        for (var index = 0; index < expected.Length; index++) table.Rows[0].Cells[index].PreferredWidth = expected[index];
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(distribute ? new DistributeTableColumnsCommand(0) : new SetTableAutoFitCommand(0, AutoFitMode.Contents));
        bus.Undo().Should().BeTrue();
        table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
        bus.Redo().Should().BeTrue(); bus.Undo().Should().BeTrue();
        table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(expected);
    }

    [Fact]
    public void AutoFitWindowUndoRestoresTheTablePercentageToo()
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        table.PreferredWidthPercent = 75;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SetTableAutoFitCommand(0, AutoFitMode.Window)); table.PreferredWidthPercent.Should().BeNull();
        bus.Undo().Should().BeTrue(); table.PreferredWidthPercent.Should().Be(75);
    }

    [Theory]
    [InlineData(TableCellWidthKind.Points, 120)]
    [InlineData(TableCellWidthKind.Percent, 60)]
    [InlineData(TableCellWidthKind.Auto, 0)]
    [InlineData(TableCellWidthKind.Nil, 0)]
    public void SubdivisionKeepsUnitsAndUndoRestoresTheExactPreference(TableCellWidthKind kind, double value)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var expected = new TableCellPreferredWidth(kind, value); table.Rows[0].Cells[0].PreferredWidth = expected;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SplitCellCommand(0, 0, 0, rows: 1, columns: 2));
        table.Rows[0].Cells.Should().HaveCount(2);
        var split = kind is TableCellWidthKind.Points or TableCellWidthKind.Percent ? expected with { Value = value / 2 } : expected;
        table.Rows[0].Cells.Select(cell => cell.PreferredWidth).Should().Equal(split, split);
        bus.Undo().Should().BeTrue(); table.Rows[0].Cells.Should().ContainSingle().Which.PreferredWidth.Should().Be(expected);
    }

    [Fact]
    public void SubdivisionKeepsAnUnsetPreferenceDistinctFromExplicitAuto()
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var bus = new DocumentCommandBus(new Context(document)); bus.Execute(new SplitCellCommand(0, 0, 0, columns: 2));
        table.Rows[0].Cells.Should().HaveCount(2);
        table.Rows[0].Cells[0].PreferredWidth.Should().BeNull(); table.Rows[0].Cells[1].PreferredWidth.Should().BeNull();
        bus.Undo().Should().BeTrue(); table.Rows[0].Cells[0].PreferredWidth.Should().BeNull();
    }

    private static TableCellPreferredWidth?[] Preferences() =>
    [new(TableCellWidthKind.Points, 72), new(TableCellWidthKind.Percent, 33.3), new(TableCellWidthKind.Auto), new(TableCellWidthKind.Nil)];
}
