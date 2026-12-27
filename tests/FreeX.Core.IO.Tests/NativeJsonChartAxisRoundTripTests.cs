using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class NativeJsonChartAxisRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeSavePreservesIndependentAxisFormatting(bool customUnit)
    {
        var workbook = new Workbook("Axis formatting");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Growth"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(100));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:C3", sheet.Id),
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            XAxisTitleFontSize = 15,
            XAxisTitleRotation = 30 * 60000,
            XAxisTitleTextColor = new CellColor(12, 34, 56),
            XAxisTitleTextThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            XAxisTitleVerbatimXml = "<title>Horizontal</title>",
            YAxisTitleFontSize = 19,
            YAxisTitleRotation = -45 * 60000,
            YAxisTitleTextColor = new CellColor(65, 43, 21),
            YAxisTitleTextThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent2),
            YAxisTitleVerbatimXml = "<title>Vertical</title>",
            XAxisDisplayUnit = ChartAxisDisplayUnit.Thousands,
            ShowXAxisDisplayUnitLabel = true,
            YAxisDisplayUnit = ChartAxisDisplayUnit.Millions,
            ShowYAxisDisplayUnitLabel = true,
            SecondaryAxisTitle = "Growth",
            SecondaryAxisTitleVerbatimXml = "<title>Growth</title>",
            SecondaryAxisTitleLayout = new ChartManualLayoutModel { X = 0.2, Y = 0.4 },
            SecondaryAxisTitleFontSize = 17,
            SecondaryAxisTitleRotation = 90 * 60000,
            SecondaryAxisTitleTextColor = new CellColor(11, 22, 33),
            SecondaryAxisTitleTextThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3),
            SecondaryAxisLabelFontSize = 14,
            SecondaryAxisLabelAngle = 35,
            SecondaryAxisShowLabels = !customUnit,
            SecondaryAxisLineColor = new CellColor(71, 82, 93),
            SecondaryAxisLineThickness = 2.75,
            SecondaryAxisLabelTextColor = new CellColor(44, 55, 66),
            SecondaryAxisLabelTextThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent4),
            SecondaryAxisMinimum = 2,
            SecondaryAxisMaximum = 200,
            SecondaryAxisMajorUnit = 20,
            SecondaryAxisMinorUnit = 5,
            SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.Number,
            SecondaryAxisNumberFormatCode = "0.00",
            SecondaryAxisNumberFormatSourceLinked = false,
            SecondaryAxisReverseOrder = true,
            SecondaryAxisLogScale = true,
            SecondaryAxisLogBase = 10,
            SecondaryAxisMajorTickStyle = ChartAxisTickStyle.Cross,
            SecondaryAxisMinorTickStyle = ChartAxisTickStyle.Inside,
            SecondaryAxisCrosses = ChartAxisCrosses.Custom,
            SecondaryAxisCrossesAt = 12,
            SecondaryAxisCrossBetween = ChartAxisCrossBetween.MidCategory,
            SecondaryAxisDisplayUnit = customUnit ? null : ChartAxisDisplayUnit.Millions,
            SecondaryAxisCustomDisplayUnit = customUnit ? 100 : null,
            ShowSecondaryAxisDisplayUnitLabel = true
        };
        sheet.Charts.Add(chart);
        using var stream = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Single();

        var properties = typeof(ChartModel).GetProperties().Where(property =>
            property.Name.StartsWith("SecondaryAxis", StringComparison.Ordinal) ||
            property.Name.StartsWith("XAxisTitle", StringComparison.Ordinal) ||
            property.Name.StartsWith("YAxisTitle", StringComparison.Ordinal) ||
            property.Name is "ShowXAxisDisplayUnitLabel" or "ShowYAxisDisplayUnitLabel" or "ShowSecondaryAxisDisplayUnitLabel");
        foreach (var property in properties)
            property.GetValue(loaded).Should().BeEquivalentTo(property.GetValue(chart), because: property.Name);
    }
}
