using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class ChartMixedDrawingZOrderRoundTripTests
{
    [Fact]
    public void MoveChartAcrossShape_SurvivesSaveInBothDirections()
    {
        var adapter = new XlsxFileAdapter();
        var workbook = CreateLoadedWorkbook(adapter);
        var sheet = workbook.Sheets[0];
        var original = DrawingObjectZOrder.GetNormalizedOrder(sheet).Select(entry => entry.Kind).ToArray();
        original.Should().HaveCount(2);
        var chart = sheet.Charts.Single();
        var chartWasBehind = original[0] == SelectionPaneObjectKind.Chart;

        new MoveSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.Chart, chart.Id, chartWasBehind)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        workbook = SaveAndReload(adapter, workbook);
        sheet = workbook.Sheets[0];
        DrawingObjectZOrder.GetNormalizedOrder(sheet).Select(entry => entry.Kind)
            .Should().Equal(original.Reverse());

        chart = sheet.Charts.Single();
        new MoveSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.Chart, chart.Id, !chartWasBehind)
            .Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        workbook = SaveAndReload(adapter, workbook);
        DrawingObjectZOrder.GetNormalizedOrder(workbook.Sheets[0]).Select(entry => entry.Kind)
            .Should().Equal(original);
    }

    [Fact]
    public void UnrelatedCellEdit_PreservesChartAndShapeOrder()
    {
        var adapter = new XlsxFileAdapter();
        var workbook = CreateLoadedWorkbook(adapter);
        var sheet = workbook.Sheets[0];
        var original = DrawingObjectZOrder.GetNormalizedOrder(sheet).Select(entry => entry.Kind).ToArray();
        sheet.SetCell(new CellAddress(sheet.Id, 10, 10), new TextValue("changed"));

        var reloaded = SaveAndReload(adapter, workbook);

        DrawingObjectZOrder.GetNormalizedOrder(reloaded.Sheets[0]).Select(entry => entry.Kind)
            .Should().Equal(original);
    }

    private static Workbook CreateLoadedWorkbook(XlsxFileAdapter adapter)
    {
        var workbook = new Workbook("MixedDrawingOrder");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2));
        new AddChartCommand(sheet.Id, range, ChartType.Column, "Chart 1")
            .Apply(context).Success.Should().BeTrue();
        new AddDrawingShapeCommand(sheet.Id, new CellAddress(sheet.Id, 2, 2), DrawingShapeKind.Rectangle, 100, 60)
            .Apply(context).Success.Should().BeTrue();
        return SaveAndReload(adapter, workbook);
    }

    private static Workbook SaveAndReload(XlsxFileAdapter adapter, Workbook workbook)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        return adapter.Load(stream);
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
