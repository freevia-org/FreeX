using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartCategoryLabelFormatTests
{
    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Area)]
    [InlineData(ChartType.Bar)]
    public void Missing_category_source_uses_numbered_axis_labels(ChartType type)
    {
        var chart = ChartLayoutTestData.Chart(type);
        var request = ChartLayoutTestData.Request(chart, [],
            [ChartLayoutTestData.Series(0, "S", 1, 2, 3, 4)]);
        var layout = ChartLayoutEngine.Layout(request);
        layout.CategoryAxis!.Ticks.Select(tick => tick.Label).Should().Equal("1", "2", "3", "4");
    }

    [Fact]
    public void Explicit_blank_category_labels_remain_blank()
    {
        var request = ChartLayoutTestData.Request(ChartLayoutTestData.Chart(ChartType.Line),
            ["", "B", ""], [ChartLayoutTestData.Series(0, "S", 1, 2, 3)]);
        ChartLayoutEngine.Layout(request).CategoryAxis!.Ticks.Select(tick => tick.Label)
            .Should().Equal("", "B", "");
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    public void Category_label_edits_round_trip_and_undo(ChartType type)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3)),
            XAxisLabelAlignment = ChartAxisLabelAlignment.Left,
            XAxisLabelOffset = 125
        };
        sheet.Charts.Add(chart);
        var context = new TestContext(workbook);
        var axis = new ChartElementRef(ChartElementKind.CategoryAxis);
        var pane = ChartFormatPanePlanner.Build(chart, axis);
        pane.Rows.Single(r => r.Id == ChartFormatPanePlanner.RowCategoryLabelAlignment).Value.Should().Be("Left");
        pane.Rows.Single(r => r.Id == ChartFormatPanePlanner.RowCategoryLabelOffset).Value.Should().Be("125");

        var alignment = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelAlignment, "Right")!;
        var offset = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelOffset, "250")!;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, alignment with { XAxisLabelOffset = offset.XAxisLabelOffset });
        command.Apply(context).Success.Should().BeTrue();
        chart.XAxisLabelAlignment.Should().Be(ChartAxisLabelAlignment.Right);
        chart.XAxisLabelOffset.Should().Be(250);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).Sheets.Single().Charts.Single();
        loaded.XAxisLabelAlignment.Should().Be(ChartAxisLabelAlignment.Right);
        loaded.XAxisLabelOffset.Should().Be(250);

        command.Revert(context);
        chart.XAxisLabelAlignment.Should().Be(ChartAxisLabelAlignment.Left);
        chart.XAxisLabelOffset.Should().Be(125);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    public void Category_intervals_are_editable_and_undoable(ChartType type)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel { Type = type, XAxisLabelSkip = 2, XAxisTickMarkSkip = 3 };
        chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3));
        sheet.Charts.Add(chart);
        var context = new TestContext(workbook);
        var axis = new ChartElementRef(ChartElementKind.CategoryAxis);
        var pane = ChartFormatPanePlanner.Build(chart, axis);
        pane.Rows.Single(r => r.Id == ChartFormatPanePlanner.RowCategoryLabelInterval).Value.Should().Be("2");
        pane.Rows.Single(r => r.Id == ChartFormatPanePlanner.RowCategoryTickInterval).Value.Should().Be("3");
        var labels = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelInterval, "1")!;
        var ticks = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryTickInterval, "4")!;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, labels with { XAxisTickMarkSkip = ticks.XAxisTickMarkSkip });
        command.Apply(context).Success.Should().BeTrue();
        chart.XAxisLabelSkip.Should().Be(1);
        chart.XAxisTickMarkSkip.Should().Be(4);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).Sheets.Single().Charts.Single();
        loaded.XAxisLabelSkip.Should().Be(1);
        loaded.XAxisTickMarkSkip.Should().Be(4);
        command.Revert(context);
        chart.XAxisLabelSkip.Should().Be(2);
        chart.XAxisTickMarkSkip.Should().Be(3);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelInterval, "-1").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryTickInterval, "1.5").Should().BeNull();
    }

    [Fact]
    public void Explicit_interval_one_keeps_every_label_on_a_crowded_axis()
    {
        var labels = Enumerable.Range(0, 20).Select(i => $"Long category {i}").ToArray();
        var chart = ChartLayoutTestData.Chart(ChartType.Column);
        var request = ChartLayoutTestData.Request(chart, labels,
            [ChartLayoutTestData.Series(0, "S", Enumerable.Repeat<double?>(10, 20).ToArray())],
            new PlotRect(0, 0, 160, 200));
        var automatic = ChartLayoutEngine.Layout(request);
        automatic.CategoryAxis!.Ticks.Count(t => !string.IsNullOrEmpty(t.Label)).Should().BeLessThan(labels.Length);
        chart.XAxisLabelSkip = 1;
        var explicitInterval = ChartLayoutEngine.Layout(request);
        explicitInterval.CategoryAxis!.Ticks.Select(t => t.Label).Should().Equal(labels);
    }

    [Fact]
    public void Invalid_values_are_rejected_and_numeric_axes_do_not_offer_category_controls()
    {
        var chart = new ChartModel { Type = ChartType.Column };
        var axis = new ChartElementRef(ChartElementKind.CategoryAxis);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelAlignment, "42").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelOffset, "1001").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCategoryLabelOffset, "-1").Should().BeNull();
        chart.Type = ChartType.Scatter;
        ChartFormatPanePlanner.Build(chart, axis).Rows.Select(r => r.Id)
            .Should().NotContain(ChartFormatPanePlanner.RowCategoryLabelAlignment);
        chart.Type = ChartType.Column;
        ChartFormatPanePlanner.Build(chart, new ChartElementRef(ChartElementKind.ValueAxis)).Rows.Select(r => r.Id)
            .Should().NotContain(ChartFormatPanePlanner.RowCategoryLabelOffset);
    }

    private sealed class TestContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }
}
