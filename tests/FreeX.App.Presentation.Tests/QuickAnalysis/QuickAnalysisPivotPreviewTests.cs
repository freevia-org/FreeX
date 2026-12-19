using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisPivotPreviewTests
{
    [Fact]
    public void PreviewAggregatesTheDefaultFieldsWithoutModifyingTheWorkbook()
    {
        var workbook = new Workbook("Preview");
        var sheet = workbook.AddSheet("Data");
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue("Product"));
        Set(1, 2, new TextValue("Sales"));
        Set(2, 1, new TextValue("A"));
        Set(2, 2, new NumberValue(10));
        Set(3, 1, new TextValue("B"));
        Set(3, 2, new NumberValue(20));
        Set(4, 1, new TextValue("A"));
        Set(4, 2, new NumberValue(5));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2));

        var preview = QuickAnalysisPivotPreview.Create(sheet, range)!;

        preview.SourceSampled.Should().BeFalse();
        preview.Rows.SelectMany(row => row).Should().Contain(["A", "B", "15", "20", "35"]);
        workbook.Sheets.Should().ContainSingle();
        sheet.PivotTables.Should().BeEmpty();
        sheet.GetValue(4, 2).Should().Be(new NumberValue(5));
    }

    [Fact]
    public void LargeSourcesAreExplicitlyMarkedAsSampled()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2001, 2));
        QuickAnalysisPivotPreview.Create(sheet, range)!.SourceSampled.Should().BeTrue();
    }

    [Fact]
    public void InvalidSourcesHaveNoPivotPreview()
    {
        var sheet = new Workbook("Preview").AddSheet("Data");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2));
        QuickAnalysisPivotPreview.Create(sheet, range).Should().BeNull();
    }
}
