using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSecondaryAxisFormatTests
{
    [Theory]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.Bar, true)]
    public void Gridline_colors_and_width_edit_clear_save_and_undo(ChartType type, bool horizontal)
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = type;
        var axis = new ChartElementRef(ChartElementKind.ValueMinorGridlines);
        SetChartLayoutCommand Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, axis, row, value)!;
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options);
            command.Apply(context).Success.Should().BeTrue();
            return command;
        }

        Apply(ChartFormatPanePlanner.RowGridlines, "true");
        Apply(ChartFormatPanePlanner.RowMinorGridlines, "true");
        Apply(ChartFormatPanePlanner.RowMajorGridlineColor, "#123456");
        Apply(ChartFormatPanePlanner.RowMinorGridlineColor, "#ABCDEF");
        Apply(ChartFormatPanePlanner.RowGridlineWidth, "2");
        var major = new CellColor(0x12, 0x34, 0x56);
        var minor = new CellColor(0xAB, 0xCD, 0xEF);
        (horizontal ? chart.XAxisMajorGridlineColor : chart.YAxisMajorGridlineColor).Should().Be(major);
        (horizontal ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor).Should().Be(minor);
        (horizontal ? chart.XAxisGridlineThickness : chart.YAxisGridlineThickness).Should().Be(2);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowMajorGridlineColor, "invalid").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowGridlineWidth, "NaN").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        (horizontal ? reopened.XAxisMajorGridlineColor : reopened.YAxisMajorGridlineColor).Should().Be(major);
        (horizontal ? reopened.XAxisMinorGridlineColor : reopened.YAxisMinorGridlineColor).Should().Be(minor);

        var thin = Apply(ChartFormatPanePlanner.RowGridlineWidth, "0.25");
        (horizontal ? chart.XAxisGridlineThickness : chart.YAxisGridlineThickness).Should().Be(0.25);
        thin.Revert(context);
        var clear = Apply(ChartFormatPanePlanner.RowMinorGridlineColor, "");
        (horizontal ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor).Should().BeNull();
        (horizontal ? chart.XAxisMajorGridlineColor : chart.YAxisMajorGridlineColor).Should().Be(major);
        clear.Revert(context);
        (horizontal ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor).Should().Be(minor);
    }

    [Theory]
    [InlineData(ChartElementKind.CategoryAxis)]
    [InlineData(ChartElementKind.ValueAxis)]
    [InlineData(ChartElementKind.SecondaryValueAxis)]
    public void Axis_text_and_ticks_edit_save_and_undo(ChartElementKind kind)
    {
        var (chart, context, sheet) = AddChart();
        var axis = new ChartElementRef(kind);
        SetChartLayoutCommand Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, axis, row, value)!;
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options);
            command.Apply(context).Success.Should().BeTrue();
            return command;
        }

        Apply(ChartFormatPanePlanner.RowLabelAngle, "-45");
        Apply(ChartFormatPanePlanner.RowMajorTickStyle, "Inside");
        Apply(ChartFormatPanePlanner.RowMinorTickStyle, "Cross");
        var secondary = kind == ChartElementKind.SecondaryValueAxis;
        var horizontal = kind == ChartElementKind.CategoryAxis;
        (secondary ? chart.SecondaryAxisLabelAngle : horizontal ? chart.XAxisLabelAngle : chart.YAxisLabelAngle).Should().Be(-45);
        (secondary ? chart.SecondaryAxisMajorTickStyle : horizontal ? chart.XAxisMajorTickStyle : chart.YAxisMajorTickStyle)
            .Should().Be(ChartAxisTickStyle.Inside);
        (secondary ? chart.SecondaryAxisMinorTickStyle : horizontal ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle)
            .Should().Be(ChartAxisTickStyle.Cross);
        if (!horizontal)
        {
            Apply(ChartFormatPanePlanner.RowMinorUnit, "0.00000001");
            var clear = Apply(ChartFormatPanePlanner.RowMinorUnit, "");
            (secondary ? chart.SecondaryAxisMinorUnit : chart.YAxisMinorUnit).Should().BeNull();
            clear.Revert(context);
            (secondary ? chart.SecondaryAxisMinorUnit : chart.YAxisMinorUnit).Should().Be(0.00000001);
        }
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowLabelAngle, "91").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowMajorTickStyle, "99").Should().BeNull();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowMinorUnit, "-1").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        (secondary ? reopened.SecondaryAxisLabelAngle : horizontal ? reopened.XAxisLabelAngle : reopened.YAxisLabelAngle).Should().Be(-45);
        (secondary ? reopened.SecondaryAxisMajorTickStyle : horizontal ? reopened.XAxisMajorTickStyle : reopened.YAxisMajorTickStyle)
            .Should().Be(ChartAxisTickStyle.Inside);
        (secondary ? reopened.SecondaryAxisMinorTickStyle : horizontal ? reopened.XAxisMinorTickStyle : reopened.YAxisMinorTickStyle)
            .Should().Be(ChartAxisTickStyle.Cross);

        var change = Apply(ChartFormatPanePlanner.RowMinorTickStyle, "None");
        change.Revert(context);
        (secondary ? chart.SecondaryAxisMinorTickStyle : horizontal ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle)
            .Should().Be(ChartAxisTickStyle.Cross);
    }

    [Theory]
    [InlineData(ChartElementKind.CategoryAxis)]
    [InlineData(ChartElementKind.ValueAxis)]
    [InlineData(ChartElementKind.SecondaryValueAxis)]
    public void Axis_label_position_edits_save_and_undo(ChartElementKind kind)
    {
        var (chart, context, sheet) = AddChart();
        chart.YAxisTickLabelPosition = ChartAxisTickLabelPosition.Low;
        var axis = new ChartElementRef(kind);
        var options = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowAxisLabelPosition, "High")!;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options);
        command.Apply(context).Success.Should().BeTrue();
        ChartAxisFormatPosition().Should().Be(ChartAxisTickLabelPosition.High);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowAxisLabelPosition, "99").Should().BeNull();
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        (kind == ChartElementKind.SecondaryValueAxis ? reopened.SecondaryAxisTickLabelPosition :
            kind == ChartElementKind.CategoryAxis ? reopened.XAxisTickLabelPosition : reopened.YAxisTickLabelPosition)
            .Should().Be(ChartAxisTickLabelPosition.High);
        if (kind == ChartElementKind.SecondaryValueAxis)
            reopened.YAxisTickLabelPosition.Should().Be(ChartAxisTickLabelPosition.Low);
        command.Revert(context);
        chart.SecondaryAxisTickLabelPosition.Should().BeNull();
        chart.YAxisTickLabelPosition.Should().Be(ChartAxisTickLabelPosition.Low);
        chart.XAxisTickLabelPosition.Should().Be(ChartAxisTickLabelPosition.NextTo);

        ChartAxisTickLabelPosition? ChartAxisFormatPosition() =>
            kind == ChartElementKind.SecondaryValueAxis ? chart.SecondaryAxisTickLabelPosition :
            kind == ChartElementKind.CategoryAxis ? chart.XAxisTickLabelPosition : chart.YAxisTickLabelPosition;
    }

    [Theory]
    [InlineData(ChartElementKind.CategoryAxis)]
    [InlineData(ChartElementKind.ValueAxis)]
    [InlineData(ChartElementKind.SecondaryValueAxis)]
    public void Axis_line_style_edits_clear_and_undo(ChartElementKind kind)
    {
        var (chart, context, sheet) = AddChart();
        chart.YAxisLineColor = new CellColor(1, 2, 3);
        var axis = new ChartElementRef(kind);
        SetChartLayoutCommand Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, axis, row, value)!;
            var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options);
            command.Apply(context).Success.Should().BeTrue();
            return command;
        }
        Apply(ChartFormatPanePlanner.RowAxisLineColor, "#123456");
        Apply(ChartFormatPanePlanner.RowAxisLineWidth, "3.5");
        var secondary = kind == ChartElementKind.SecondaryValueAxis;
        var horizontal = kind == ChartElementKind.CategoryAxis;
        (secondary ? chart.SecondaryAxisLineColor : horizontal ? chart.XAxisLineColor : chart.YAxisLineColor)
            .Should().Be(new CellColor(0x12, 0x34, 0x56));
        (secondary ? chart.SecondaryAxisLineThickness : horizontal ? chart.XAxisLineThickness : chart.YAxisLineThickness)
            .Should().Be(3.5);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowAxisLineWidth, "NaN").Should().BeNull();
        var clear = Apply(ChartFormatPanePlanner.RowAxisLineColor, "");
        (secondary ? chart.SecondaryAxisLineColor : horizontal ? chart.XAxisLineColor : chart.YAxisLineColor).Should().BeNull();
        clear.Revert(context);
        (secondary ? chart.SecondaryAxisLineColor : horizontal ? chart.XAxisLineColor : chart.YAxisLineColor)
            .Should().Be(new CellColor(0x12, 0x34, 0x56));
    }

    [Fact]
    public void Secondary_label_visibility_edits_independently_and_undoes_inheritance()
    {
        var (chart, context, sheet) = AddChart();
        chart.ShowYAxisLabels = false;
        var axis = new ChartElementRef(ChartElementKind.SecondaryValueAxis);
        var options = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowShowLabels, "true")!;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options);
        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisShowLabels.Should().BeTrue();
        chart.ShowYAxisLabels.Should().BeFalse();
        ChartFormatPanePlanner.Build(chart, axis).Rows.Single(row => row.Id == ChartFormatPanePlanner.RowShowLabels)
            .Value.Should().Be("true");
        command.Revert(context);
        chart.SecondaryAxisShowLabels.Should().BeNull();
        chart.ShowYAxisLabels.Should().BeFalse();
    }

    [Fact]
    public void Secondary_label_color_edit_and_clear_restore_theme_on_undo()
    {
        var (chart, context, sheet) = AddChart();
        var theme = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2);
        chart.SecondaryAxisLabelTextThemeColor = theme;
        var change = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            SecondaryAxisLabelTextColor = new CellColor(12, 34, 56)
        });
        change.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisLabelTextColor.Should().Be(new CellColor(12, 34, 56));
        chart.SecondaryAxisLabelTextThemeColor.Should().BeNull();
        var clear = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            ClearSecondaryAxisLabelTextColor = true
        });
        clear.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisLabelTextColor.Should().BeNull();
        clear.Revert(context);
        chart.SecondaryAxisLabelTextColor.Should().Be(new CellColor(12, 34, 56));
        change.Revert(context);
        chart.SecondaryAxisLabelTextThemeColor.Should().Be(theme);
        chart.SecondaryAxisLabelTextColor.Should().BeNull();
    }

    [Fact]
    public void Secondary_axis_dialog_preserves_inherited_ticks_and_applies_explicit_edits()
    {
        var (chart, context, sheet) = AddChart();
        chart.YAxisMajorTickStyle = ChartAxisTickStyle.Inside;
        chart.YAxisLabelAngle = 30;
        var original = ChartAxisPlanner.Read(chart, useXAxis: false, useSecondaryAxis: true);
        original.MajorTickStyle.Should().Be(ChartAxisTickStyle.Inside);
        original.LabelAngle.Should().Be(30);
        var unchanged = ChartAxisPlanner.PlanEdit(original, original with { Maximum = 2000 });
        unchanged.SecondaryAxisMajorTickStyle.Should().BeNull();
        unchanged.SecondaryAxisMinorTickStyle.Should().BeNull();
        unchanged.SecondaryAxisLabelAngle.Should().BeNull();

        var edited = ChartAxisPlanner.PlanEdit(original, original with
        {
            MajorTickStyle = ChartAxisTickStyle.Cross,
            MinorTickStyle = ChartAxisTickStyle.Outside,
            LabelAngle = -30,
        });
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, edited);
        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisMajorTickStyle.Should().Be(ChartAxisTickStyle.Cross);
        chart.SecondaryAxisMinorTickStyle.Should().Be(ChartAxisTickStyle.Outside);
        chart.SecondaryAxisLabelAngle.Should().Be(-30);
        command.Revert(context);
        chart.SecondaryAxisMajorTickStyle.Should().BeNull();
        chart.SecondaryAxisMinorTickStyle.Should().BeNull();
        chart.SecondaryAxisLabelAngle.Should().BeNull();
    }

    [Fact]
    public void SingleSeriesSecondaryAxisSurvivesXlsxRoundTrip()
    {
        var (chart, context, sheet) = AddChart();
        chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2));
        chart.Type = ChartType.Column;
        chart.ShowSecondaryAxis = true;
        chart.SecondaryAxisSeriesIndexes = [0];
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        reopened.ShowSecondaryAxis.Should().BeTrue();
        reopened.SecondaryAxisSeriesIndexes.Should().Equal(0);
    }

    [Fact]
    public void Format_pane_uses_secondary_scale_and_does_not_offer_primary_axis_controls()
    {
        var chart = ComboChart();
        var pane = ChartFormatPanePlanner.Build(chart, new ChartElementRef(ChartElementKind.SecondaryValueAxis));

        pane.Rows.Select(row => row.Id).Should().Equal(
            ChartFormatPanePlanner.RowAxisCrosses,
            ChartFormatPanePlanner.RowAxisReverseOrder,
            ChartFormatPanePlanner.RowMinimum,
            ChartFormatPanePlanner.RowMaximum,
            ChartFormatPanePlanner.RowMajorUnit,
            ChartFormatPanePlanner.RowMinorUnit,
            ChartFormatPanePlanner.RowLabelFontSize,
            ChartFormatPanePlanner.RowAxisLabelTextColor,
            ChartFormatPanePlanner.RowAxisLineColor,
            ChartFormatPanePlanner.RowAxisLineWidth,
            ChartFormatPanePlanner.RowShowLabels,
            ChartFormatPanePlanner.RowAxisLabelPosition,
            ChartFormatPanePlanner.RowLabelAngle,
            ChartFormatPanePlanner.RowMajorTickStyle,
            ChartFormatPanePlanner.RowMinorTickStyle,
            ChartFormatPanePlanner.RowLogScale,
            ChartFormatPanePlanner.RowResetBounds,
            ChartFormatPanePlanner.RowDisplayUnit);
        pane.Rows.Select(row => row.Value).Should().Equal("AutoZero", "false", "1", "1000", "100", "10", "11", "", "", "1", "true", "NextTo", "0", "Outside", "None", "true", "", "Auto");
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.SecondaryAxis);
    }

    [Theory]
    [InlineData(ChartElementKind.CategoryAxis)]
    [InlineData(ChartElementKind.ValueAxis)]
    [InlineData(ChartElementKind.SecondaryValueAxis)]
    public void Axis_position_edits_round_trip_and_undo(ChartElementKind kind)
    {
        var (chart, context, sheet) = AddChart();
        var axis = new ChartElementRef(kind);
        var horizontal = kind == ChartElementKind.CategoryAxis;
        var secondary = kind == ChartElementKind.SecondaryValueAxis;
        var before = ChartAxisPositionSettings.Read(chart, horizontal, secondary);
        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, axis, row, value)!;
            new SetChartLayoutCommand(sheet.Id, chart.Id, options).Apply(context).Success.Should().BeTrue();
        }

        Apply(ChartFormatPanePlanner.RowAxisCrosses, "Custom");
        Apply(ChartFormatPanePlanner.RowAxisCrossesAt, "2.5");
        var reverse = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowAxisReverseOrder, "true")!);
        reverse.Apply(context).Success.Should().BeTrue();
        var expected = new ChartAxisPositionSettings(ChartAxisCrosses.Custom, 2.5, true);
        ChartAxisPositionSettings.Read(chart, horizontal, secondary).Should().Be(expected);
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowAxisCrossesAt, "NaN").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        ChartAxisPositionSettings.Read(reopened, horizontal, secondary).Should().Be(expected);
        reverse.Revert(context);
        ChartAxisPositionSettings.Read(chart, horizontal, secondary).ReverseOrder.Should().Be(before.ReverseOrder);
    }

    [Theory]
    [InlineData(ChartElementKind.ValueAxis)]
    [InlineData(ChartElementKind.SecondaryValueAxis)]
    public void Display_units_edit_clear_round_trip_and_undo(ChartElementKind kind)
    {
        var (chart, context, sheet) = AddChart();
        var axis = new ChartElementRef(kind);
        var secondary = kind == ChartElementKind.SecondaryValueAxis;
        void Apply(string row, string value)
        {
            var options = ChartFormatPanePlanner.Plan(chart, axis, row, value)!;
            new SetChartLayoutCommand(sheet.Id, chart.Id, options).Apply(context).Success.Should().BeTrue();
        }

        Apply(ChartFormatPanePlanner.RowDisplayUnit, "Millions");
        Apply(ChartFormatPanePlanner.RowShowDisplayUnitLabel, "true");
        Apply(ChartFormatPanePlanner.RowDisplayUnit, "Custom");
        var custom = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCustomDisplayUnit, "2500")!;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, custom);
        command.Apply(context).Success.Should().BeTrue();
        ChartAxisDisplayUnitSettings.Read(chart, false, secondary).CustomUnit.Should().Be(2500);
        ChartAxisDisplayUnitSettings.Read(chart, false, secondary).ShowLabel.Should().BeTrue();
        ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowCustomDisplayUnit, "-1").Should().BeNull();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        ChartAxisDisplayUnitSettings.Read(reopened, false, secondary).CustomUnit.Should().Be(2500);
        ChartAxisDisplayUnitSettings.Read(reopened, false, secondary).ShowLabel.Should().BeTrue();

        var clear = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowDisplayUnit, "Auto")!);
        clear.Apply(context).Success.Should().BeTrue();
        ChartAxisDisplayUnitSettings.Read(chart, false, secondary).CustomUnit.Should().BeNull();
        clear.Revert(context);
        command.Revert(context);
        ChartAxisDisplayUnitSettings.Read(chart, false, secondary).CustomUnit.Should().Be(1000);
    }

    [Fact]
    public void Secondary_title_and_label_font_edits_are_independent_and_undoable()
    {
        var (chart, context, sheet) = AddChart();
        chart.SecondaryAxisTitle = "Growth";
        const string originalTitleXml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>Sheet1!$A$1</c:f></c:strRef></c:tx>
            </c:title>
            """;
        chart.SecondaryAxisTitleVerbatimXml = originalTitleXml;
        var title = new ChartElementRef(ChartElementKind.SecondaryAxisTitle);
        var axis = new ChartElementRef(ChartElementKind.SecondaryValueAxis);
        var titleOptions = ChartFormatPanePlanner.Plan(chart, title, ChartFormatPanePlanner.RowFontSize, "24")!;
        var labelOptions = ChartFormatPanePlanner.Plan(chart, axis, ChartFormatPanePlanner.RowLabelFontSize, "17")!;
        var titleCommand = new SetChartLayoutCommand(sheet.Id, chart.Id, titleOptions);
        var labelCommand = new SetChartLayoutCommand(sheet.Id, chart.Id, labelOptions);
        titleCommand.Apply(context).Success.Should().BeTrue();
        labelCommand.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisTitleFontSize.Should().Be(24);
        chart.SecondaryAxisLabelFontSize.Should().Be(17);
        var titleXml = System.Xml.Linq.XElement.Parse(chart.SecondaryAxisTitleVerbatimXml!);
        System.Xml.Linq.XNamespace chartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        System.Xml.Linq.XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        titleXml.Descendants(chartNs + "f").Single().Value.Should().Be("Sheet1!$A$1");
        ((string?)titleXml.Descendants(drawing + "defRPr").Single().Attribute("sz")).Should().Be("2400");
        chart.YAxisLabelFontSize.Should().Be(11);
        labelCommand.Revert(context);
        titleCommand.Revert(context);
        chart.SecondaryAxisTitleFontSize.Should().BeNull();
        chart.SecondaryAxisLabelFontSize.Should().BeNull();
        chart.SecondaryAxisTitleVerbatimXml.Should().Be(originalTitleXml);
    }

    [Fact]
    public void Series_transparency_without_explicit_colors_round_trips_and_undoes()
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = ChartType.Column;
        var element = ChartElementRef.ForSeries(0);
        var fill = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillTransparency, "60")!);
        fill.Apply(context).Success.Should().BeTrue();
        var line = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesLineTransparency, "75")!);
        line.Apply(context).Success.Should().BeTrue();

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var format = adapter.Load(stream).Sheets.Single().Charts.Single().SeriesFormats.Single();
        format.FillAlpha.Should().BeApproximately(0.4, 0.00001);
        format.StrokeAlpha.Should().BeApproximately(0.25, 0.00001);
        format.FillThemeColor.Should().NotBeNull();
        format.StrokeThemeColor.Should().NotBeNull();

        line.Revert(context);
        fill.Revert(context);
        chart.SeriesFormats.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Column)]
    public void Point_transparency_round_trips_and_undoes(ChartType type)
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = type;
        var theme = context.Workbook.Theme;
        var input = ChartPointFormatPlanner.Read(chart, 0, 1, theme) with
        {
            FillTransparency = 60,
            MarkerFillTransparency = 25,
            MarkerBorderTransparency = 75,
            MarkerStyle = ChartMarkerStyle.Circle,
            MarkerSize = 12
        };
        var command = ChartPointFormatPlanner.Plan(sheet.Id, chart, 0, 1, theme, input);
        command.Apply(context).Success.Should().BeTrue();
        chart.PointFillColors.Single().FillAlpha.Should().BeApproximately(0.4, 0.00001);
        chart.PointMarkerFormats.Single().FillAlpha.Should().BeApproximately(0.75, 0.00001);
        chart.PointMarkerFormats.Single().BorderAlpha.Should().BeApproximately(0.25, 0.00001);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single();
        if (type == ChartType.Column)
            reopened.PointFillColors.Single().FillAlpha.Should().BeApproximately(0.4, 0.00001);
        else
        {
            var marker = reopened.PointMarkerFormats.Single();
            marker.FillAlpha.Should().BeApproximately(0.75, 0.00001);
            marker.BorderAlpha.Should().BeApproximately(0.25, 0.00001);
        }
        command.Revert(context);
        chart.PointFillColors.Should().BeEmpty();
        chart.PointMarkerFormats.Should().BeEmpty();
    }

    [Fact]
    public void Point_pane_edits_only_the_selected_point_and_undo_preserves_labels_and_other_points()
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = ChartType.Column;
        var other = new ChartPointFillFormat(0, 1) { FillColor = new CellColor(10, 20, 30) };
        var selected = new ChartPointFillFormat(1, 2) { FillColor = new CellColor(40, 50, 60) };
        chart.PointFillColors = [other, selected];
        var label = new ChartPointDataLabelFormat(1, 2, IsDeleted: true);
        chart.PointDataLabelFormats.Add(label);
        var element = ChartElementRef.ForDataPoint(1, 2);

        var pane = ChartFormatPanePlanner.Build(chart, element, theme: context.Workbook.Theme);
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.DataPoint);
        pane.Rows.Select(row => row.Id).Should().Equal(ChartPointFormatPanePlanner.Fill, ChartPointFormatPanePlanner.FillTransparency,
            ChartPointFormatPanePlanner.Border, ChartPointFormatPanePlanner.BorderWidth,
            ChartPointFormatPanePlanner.BorderTransparency, ChartPointFormatPanePlanner.NoBorder);
        pane.Rows[0].Value.Should().Be("#28323C");
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowShowDataLabels, "true").Should().BeNull();
        var command = ChartPointFormatPanePlanner.Plan(sheet.Id, chart, 1, 2, context.Workbook.Theme,
            ChartPointFormatPanePlanner.Fill, "#AABBCC");
        command.Should().NotBeNull();
        command!.Apply(context).Success.Should().BeTrue();
        chart.PointFillColors.Should().Contain(other);
        chart.PointFillColors.Should().ContainSingle(p => p.SeriesIndex == 1 && p.PointIndex == 2 && p.FillColor == new CellColor(0xAA, 0xBB, 0xCC));
        chart.PointDataLabelFormats.Should().Equal(label);
        chart.SeriesFormats.Should().BeEmpty();
        command.Revert(context);
        chart.PointFillColors.Should().Equal(other, selected);
        chart.PointDataLabelFormats.Should().Equal(label);

        var labels = ChartFormatPanePlanner.Build(chart, ChartElementRef.ForDataLabel(1, 2));
        labels.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.DataLabels);
        labels.Rows.Should().Contain(row => row.Id == ChartFormatPanePlanner.RowShowDataLabels);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void Point_border_edits_round_trip_and_undo_without_affecting_other_points(ChartType type)
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = type;
        var other = new ChartPointFillFormat(0, 0, FillColor: new CellColor(1, 2, 3));
        var selected = new ChartPointFillFormat(0, 1, FillColor: new CellColor(4, 5, 6),
            StrokeThemeColor: new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2), StrokeThickness: 1);
        chart.PointFillColors = [other, selected];
        var theme = context.Workbook.Theme;
        var commands = new List<SetChartPointFormatCommand>();
        void Edit(string row, string value)
        {
            var command = ChartPointFormatPanePlanner.Plan(sheet.Id, chart, 0, 1, theme, row, value)!;
            command.Apply(context).Success.Should().BeTrue();
            commands.Add(command);
        }
        ChartPointFillFormat Selected() => chart.PointFillColors.Single(p => p.SeriesIndex == 0 && p.PointIndex == 1);

        Edit(ChartPointFormatPanePlanner.BorderTransparency, "60");
        Selected().StrokeThemeColor.Should().Be(selected.StrokeThemeColor);
        Selected().StrokeAlpha.Should().BeApproximately(0.4, 0.00001);
        Edit(ChartPointFormatPanePlanner.BorderWidth, "2");
        Selected().StrokeThickness.Should().Be(2);
        Edit(ChartPointFormatPanePlanner.Border, "#D21E28");
        Selected().StrokeColor.Should().Be(new CellColor(210, 30, 40));
        Selected().StrokeThemeColor.Should().BeNull();
        Edit(ChartPointFormatPanePlanner.NoBorder, "true");
        Selected().NoLine.Should().BeTrue();
        Edit(ChartPointFormatPanePlanner.NoBorder, "false");
        Selected().NoLine.Should().BeFalse();
        Selected().StrokeColor.Should().Be(new CellColor(210, 30, 40));
        chart.PointFillColors.Should().Contain(other);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream).Sheets.Single().Charts.Single().PointFillColors.Single(p => p.PointIndex == 1);
        reopened.StrokeColor.Should().Be(new CellColor(210, 30, 40));
        reopened.StrokeThickness.Should().Be(2);
        reopened.StrokeAlpha.Should().BeApproximately(0.4, 0.00001);
        for (var i = commands.Count - 1; i >= 0; i--)
            commands[i].Revert(context);
        chart.PointFillColors.Should().Equal(other, selected);
    }

    [Fact]
    public void Point_border_transparency_only_resolves_inherited_series_stroke()
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = ChartType.Column;
        var stroke = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3);
        chart.SeriesFormats = [new ChartSeriesFormat(0, StrokeThemeColor: stroke)];
        var command = ChartPointFormatPanePlanner.Plan(sheet.Id, chart, 0, 1, context.Workbook.Theme,
            ChartPointFormatPanePlanner.BorderTransparency, "75")!;
        command.Apply(context).Success.Should().BeTrue();
        var point = chart.PointFillColors.Single();
        point.StrokeThemeColor.Should().Be(stroke);
        point.StrokeAlpha.Should().BeApproximately(0.25, 0.00001);
        command.Revert(context);
        chart.PointFillColors.Should().BeEmpty();
    }

    [Fact]
    public void Point_transparency_rejects_nonfinite_and_out_of_range_values()
    {
        var (chart, context, sheet) = AddChart();
        ChartPointFormatPlanner.IsValidTransparency(double.NaN).Should().BeFalse();
        ChartPointFormatPlanner.IsValidTransparency(101).Should().BeFalse();
        var command = new SetChartPointFormatCommand(sheet.Id, chart.Id, 0, 0, null,
            new ChartPointMarkerFormat(0, 0) { BorderAlpha = double.PositiveInfinity });
        command.Apply(context).Success.Should().BeFalse();
        chart.PointMarkerFormats.Should().BeEmpty();
    }

    [Fact]
    public void Gradient_transparency_edit_preserves_stops_and_resets_after_reopen()
    {
        var (chart, context, sheet) = AddChart();
        chart.Type = ChartType.Column;
        chart.SeriesFormats =
        [
            new ChartSeriesFormat(0, RawFillXml: """
                <a:gradFill xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <a:gsLst>
                    <a:gs pos="0"><a:srgbClr val="FF0000"><a:alpha val="50000"/></a:srgbClr></a:gs>
                    <a:gs pos="100000"><a:srgbClr val="0000FF"><a:alpha val="50000"/></a:srgbClr></a:gs>
                  </a:gsLst>
                </a:gradFill>
                """, FillAlpha: 0.5)
        ];
        var element = ChartElementRef.ForSeries(0);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id,
            ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowSeriesFillTransparency, "75")!);
        command.Apply(context).Success.Should().BeTrue();
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(context.Workbook, stream);
        stream.Position = 0;
        var reopened = adapter.Load(stream);
        var reopenedSheet = reopened.Sheets.Single();
        var reopenedChart = reopenedSheet.Charts.Single();
        var format = reopenedChart.SeriesFormats.Single();
        format.RawFillXml.Should().Contain("gradFill").And.Contain("FF0000").And.Contain("0000FF");
        format.FillAlpha.Should().BeApproximately(0.25, 0.00001);
        var reset = ChartFormatPanePlanner.Plan(reopenedChart, element,
            ChartFormatPanePlanner.RowSeriesFillTransparency, "")!.SeriesFormats!.Single();
        reset.FillAlpha.Should().BeNull();
        reset.RawFillXml.Should().NotContain("alpha");
    }

    [Fact]
    public void Format_pane_plans_secondary_scale_edits_and_reset_without_touching_primary_scale()
    {
        var chart = ComboChart();
        var element = new ChartElementRef(ChartElementKind.SecondaryValueAxis);

        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMinimum, "2")!
            .SecondaryAxisMinimum.Should().Be(2);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMaximum, "2000")!
            .SecondaryAxisMaximum.Should().Be(2000);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMajorUnit, "200")!
            .SecondaryAxisMajorUnit.Should().Be(200);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowLogScale, "false")!
            .SecondaryAxisLogScale.Should().BeFalse();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowResetBounds, "")!
            .ClearSecondaryAxisBounds.Should().BeTrue();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMajorUnit, "0").Should().BeNull();
    }

    [Fact]
    public void Full_axis_dialog_planner_reads_and_plans_only_secondary_axis_properties()
    {
        var chart = ComboChart();

        var input = ChartAxisPlanner.Read(chart, useXAxis: false, useSecondaryAxis: true);
        input.UseSecondaryAxis.Should().BeTrue();
        input.Minimum.Should().Be(1);
        input.Maximum.Should().Be(1000);
        input.MajorUnit.Should().Be(100);
        input.MinorUnit.Should().Be(10);
        input.LogScale.Should().BeTrue();
        input.NumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);

        var options = ChartAxisPlanner.Plan(input with { Minimum = 2, Maximum = 2000, LogScale = false });
        options.SecondaryAxisMinimum.Should().Be(2);
        options.SecondaryAxisMaximum.Should().Be(2000);
        options.SecondaryAxisMajorUnit.Should().Be(100);
        options.SecondaryAxisMinorUnit.Should().Be(10);
        options.SecondaryAxisLogScale.Should().BeFalse();
        options.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);
        options.YAxisMinimum.Should().BeNull();
        options.YAxisMaximum.Should().BeNull();
        options.YAxisMajorUnit.Should().BeNull();
        options.ShowYAxisMajorGridlines.Should().BeNull();
    }

    [Fact]
    public void Secondary_axis_selection_routes_to_the_secondary_axis_format_dialog()
    {
        ChartElementCommandPlanner.GetFormatTarget(
            ComboChart(),
            new ChartElementRef(ChartElementKind.SecondaryValueAxis))
            .Should().Be(ChartElementFormatTarget.SecondaryAxis);
    }

    [Fact]
    public void Layout_command_applies_and_undoes_secondary_scale_independently()
    {
        var (chart, context, sheet) = AddChart();
        var originalMinimum = chart.SecondaryAxisMinimum;
        var originalMaximum = chart.SecondaryAxisMaximum;
        var originalMajorUnit = chart.SecondaryAxisMajorUnit;
        var originalMinorUnit = chart.SecondaryAxisMinorUnit;
        var originalLogScale = chart.SecondaryAxisLogScale;
        var originalLogBase = chart.SecondaryAxisLogBase;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            SecondaryAxisMinimum = 2,
            SecondaryAxisMaximum = 2000,
            SecondaryAxisMajorUnit = 200,
            SecondaryAxisMinorUnit = 20,
            SecondaryAxisLogScale = false,
            SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.Number,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisMinimum.Should().Be(2);
        chart.SecondaryAxisMaximum.Should().Be(2000);
        chart.SecondaryAxisMajorUnit.Should().Be(200);
        chart.SecondaryAxisMinorUnit.Should().Be(20);
        chart.SecondaryAxisLogScale.Should().BeFalse();
        chart.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Number);
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);

        command.Revert(context);
        chart.SecondaryAxisMinimum.Should().Be(originalMinimum);
        chart.SecondaryAxisMaximum.Should().Be(originalMaximum);
        chart.SecondaryAxisMajorUnit.Should().Be(originalMajorUnit);
        chart.SecondaryAxisMinorUnit.Should().Be(originalMinorUnit);
        chart.SecondaryAxisLogScale.Should().Be(originalLogScale);
        chart.SecondaryAxisLogBase.Should().Be(originalLogBase);
        chart.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);
    }

    [Fact]
    public void Resetting_secondary_bounds_clears_only_the_secondary_scale()
    {
        var (chart, context, sheet) = AddChart();
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            ClearSecondaryAxisBounds = true,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisMinimum.Should().BeNull();
        chart.SecondaryAxisMaximum.Should().BeNull();
        chart.SecondaryAxisMajorUnit.Should().BeNull();
        chart.SecondaryAxisMinorUnit.Should().BeNull();
        chart.SecondaryAxisLogScale.Should().BeFalse();
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);

        command.Revert(context);
        chart.SecondaryAxisMinimum.Should().Be(1);
        chart.SecondaryAxisMaximum.Should().Be(1000);
        chart.SecondaryAxisMajorUnit.Should().Be(100);
        chart.SecondaryAxisMinorUnit.Should().Be(10);
        chart.SecondaryAxisLogScale.Should().BeTrue();
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);
    }

    [Fact]
    public void Undo_preserves_an_unspecified_secondary_log_scale()
    {
        var (chart, context, sheet) = AddChart();
        chart.SecondaryAxisLogScale = null;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            SecondaryAxisMinimum = 2,
        });

        command.Apply(context).Success.Should().BeTrue();
        command.Revert(context);

        chart.SecondaryAxisLogScale.Should().BeNull();
    }

    private static ChartModel ComboChart() => new()
    {
        Type = ChartType.Column,
        ShowSecondaryAxis = true,
        SecondaryAxisSeriesIndexes = [1],
        YAxisMinimum = -10,
        YAxisMaximum = 10,
        YAxisMajorUnit = 2,
        YAxisLogScale = false,
        SecondaryAxisMinimum = 1,
        SecondaryAxisMaximum = 1000,
        SecondaryAxisMajorUnit = 100,
        SecondaryAxisMinorUnit = 10,
        SecondaryAxisLogScale = true,
        SecondaryAxisLogBase = 10,
        SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.Percent,
    };

    private static (ChartModel Chart, InMemoryCommandContext Context, Sheet Sheet) AddChart()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = ComboChart();
        chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 4));
        sheet.Charts.Add(chart);
        return (chart, new InMemoryCommandContext(workbook), sheet);
    }

    private sealed class InMemoryCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
