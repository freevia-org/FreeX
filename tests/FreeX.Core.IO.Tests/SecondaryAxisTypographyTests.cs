using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class SecondaryAxisTypographyTests
{
    [Fact]
    public void SecondaryAxisWithoutSize_DoesNotSerializePrimaryOverride()
    {
        var workbook = new Workbook("Axis inheritance");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row));
        }
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true,
            ChartDefaultFontSize = 24,
            YAxisLabelFontSize = 17
        });

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = adapter.Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        chart.YAxisLabelFontSize.Should().Be(17);
        chart.SecondaryAxisLabelFontSize.Should().BeNull();
        chart.ChartDefaultFontSize.Should().Be(24);
    }

    [Fact]
    public void ComboChart_RoundTripsIndependentSecondaryTitleAndLabelFormatting()
    {
        var workbook = new Workbook("Axis typography");
        var sheet = workbook.AddSheet("Data");
        for (uint row = 1; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row / 10.0));
        }
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1],
            UseComboLineForSecondarySeries = true,
            YAxisTitle = "Sales",
            YAxisTitleFontSize = 14,
            YAxisTitleTextColor = new CellColor(255, 0, 0),
            YAxisLabelFontSize = 11,
            YAxisLabelTextColor = new CellColor(255, 0, 0),
            SecondaryAxisTitle = "Growth",
            SecondaryAxisTitleFontSize = 22,
            SecondaryAxisTitleTextColor = new CellColor(0, 0, 255),
            SecondaryAxisTitleRotation = 1800000,
            SecondaryAxisLabelFontSize = 16,
            SecondaryAxisLabelTextColor = new CellColor(0, 128, 0),
            SecondaryAxisLabelAngle = 30
        });

        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;

        loaded.YAxisTitleFontSize.Should().Be(14);
        loaded.YAxisTitleTextColor.Should().Be(new CellColor(255, 0, 0));
        loaded.SecondaryAxisTitle.Should().Be("Growth");
        loaded.SecondaryAxisTitleFontSize.Should().Be(22);
        loaded.SecondaryAxisTitleTextColor.Should().Be(new CellColor(0, 0, 255));
        loaded.SecondaryAxisTitleRotation.Should().Be(1800000);
        loaded.SecondaryAxisLabelFontSize.Should().Be(16);
        loaded.SecondaryAxisLabelTextColor.Should().Be(new CellColor(0, 128, 0));
        loaded.SecondaryAxisLabelAngle.Should().Be(30);
    }
}
