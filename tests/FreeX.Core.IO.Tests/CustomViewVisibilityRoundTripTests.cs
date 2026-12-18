using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class CustomViewVisibilityRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoundTrip_RestoresFilterOwnershipForSubsequentChanges(bool xlsx)
    {
        var workbook = new Workbook("Filters");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        string[,] values = { { "Region", "Type" }, { "East", "A" }, { "West", "A" }, { "East", "B" } };
        for (uint row = 1; row <= 4; row++)
            for (uint col = 1; col <= 2; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new TextValue(values[row - 1, col - 1]));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:B4", null);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2));
        new FilterCommand(sheet.Id, range, 0, ["East"]).Apply(context).Success.Should().BeTrue();
        // Another filter mechanism owns a separate row and must survive the view snapshot.
        sheet.ColumnFilterOwnedRows[2] = [4];
        sheet.FilterHiddenRows.Add(4);
        new SaveCustomViewCommand("View").Apply(context).Success.Should().BeTrue();
        new FilterCommand(sheet.Id, range, 0, ["West"]).Apply(context).Success.Should().BeTrue();

        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var live = loaded.GetSheet("Data")!;
        var loadedContext = new TestCommandContext(loaded);
        var previousColumns = live.ActiveValueFilterColumns.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        var previousHiddenRows = live.FilterHiddenRows.ToArray();
        var show = new ApplyCustomViewCommand("View");
        show.Apply(loadedContext).Success.Should().BeTrue();
        live.ActiveValueFilterColumns[1].Should().Equal("East");
        live.ValueFilterHiddenRows.Should().Contain(3u);
        live.ColumnFilterOwnedRows[2].Should().Contain(4u);
        live.FilterHiddenRows.Should().Contain([3u, 4u]);

        var liveRange = new GridRange(new CellAddress(live.Id, 1, 1), new CellAddress(live.Id, 4, 2));
        new FilterCommand(live.Id, liveRange, 0, []).Apply(loadedContext).Success.Should().BeTrue();
        live.FilterHiddenRows.Should().Contain(4u);
        live.FilterHiddenRows.Should().NotContain(3u);
        show.Revert(loadedContext);
        live.ActiveValueFilterColumns.Keys.Should().BeEquivalentTo(previousColumns.Keys);
        foreach (var (column, valuesBefore) in previousColumns)
            live.ActiveValueFilterColumns[column].Should().Equal(valuesBefore);
        live.FilterHiddenRows.Should().BeEquivalentTo(previousHiddenRows);
    }

    [Fact]
    public void XlsxRoundTrip_RestoresHiddenAndCollapsedRowsAndColumns()
    {
        var workbook = new Workbook("Visibility");
        var sheet = workbook.AddSheet("Data");
        sheet.HiddenRows.Add(9);
        sheet.HiddenCols.Add(8);
        sheet.FilterHiddenRows.Add(7);
        sheet.GroupHiddenRows.UnionWith([2, 3]);
        sheet.GroupHiddenCols.Add(2);
        sheet.CollapsedAnchorRows.Add(4);
        sheet.CollapsedAnchorCols.Add(3);
        new SaveCustomViewCommand("View").Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var live = loaded.GetSheet("Data")!;
        live.HiddenRows.Clear();
        live.HiddenCols.Clear();
        live.FilterHiddenRows.Clear();
        live.GroupHiddenRows.Clear();
        live.GroupHiddenCols.Clear();
        live.CollapsedAnchorRows.Clear();
        live.CollapsedAnchorCols.Clear();

        new ApplyCustomViewCommand("View").Apply(new TestCommandContext(loaded)).Success.Should().BeTrue();
        live.HiddenRows.Should().BeEquivalentTo([9u]);
        live.HiddenCols.Should().BeEquivalentTo([8u]);
        live.FilterHiddenRows.Should().BeEquivalentTo([7u]);
        live.GroupHiddenRows.Should().BeEquivalentTo([2u, 3u]);
        live.GroupHiddenCols.Should().BeEquivalentTo([2u]);
        live.CollapsedAnchorRows.Should().BeEquivalentTo([4u]);
        live.CollapsedAnchorCols.Should().BeEquivalentTo([3u]);
    }
}
