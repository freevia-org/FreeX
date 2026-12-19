using FluentAssertions;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.App.Presentation.TableUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.QuickAnalysis;

public sealed class QuickAnalysisTablePreviewTests
{
    [Fact]
    public void PreviewUsesInsertionRangeAndThemeBandingWithoutChangingTheSheet()
    {
        var workbook = new Workbook("Table preview");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        var selection = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 2));
        var preview = QuickAnalysisTablePreview.Create(sheet, selection, workbook.Theme);
        var banding = TableStyleGalleryPlanner.GetDefaultOption(workbook.Theme).Banding;
        preview.Range.Should().Be(TableCreationPlanner.PlanSourceRange(sheet, selection));
        preview.Range.Start.Row.Should().Be(1);
        preview.Range.End.Row.Should().Be(3);
        preview.Fill(1).Should().Be(banding.HeaderFill);
        preview.Fill(2).Should().Be(banding.OddRowFill);
        preview.Fill(3).Should().Be(banding.EvenRowFill);
        sheet.StructuredTables.Should().BeEmpty();
        sheet.GetCell(1, 1)!.StyleId.Should().Be(StyleId.Default);
    }
}
