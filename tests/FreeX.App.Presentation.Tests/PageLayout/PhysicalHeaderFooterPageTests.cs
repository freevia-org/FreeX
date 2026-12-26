using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PhysicalHeaderFooterPageTests
{
    [Theory]
    [InlineData(2, 1, false, "Odd")]
    [InlineData(2, 2, false, "Even")]
    [InlineData(4, 1, true, "First")]
    [InlineData(4, 2, true, "Even")]
    [InlineData(4, 3, true, "Odd")]
    public void VariantUsesPhysicalSheetPageRatherThanDisplayedNumber(
        int firstNumber, int physicalPage, bool differentFirst, string expected)
    {
        var workbook = new Workbook("Print");
        var sheet = workbook.AddSheet("Sheet");
        sheet.FirstPageNumber = firstNumber;
        sheet.DifferentFirstPageHeaderFooter = differentFirst;
        sheet.DifferentOddEvenHeaderFooter = true;
        sheet.PageHeader = new WorksheetHeaderFooter("Odd", "", "");
        sheet.FirstPageHeader = new WorksheetHeaderFooter("First", "", "");
        sheet.EvenPageHeader = new WorksheetHeaderFooter("Even", "", "");

        WorksheetPrintPageContentPlanner.ResolveHeaderFooterVariant(sheet, physicalPage)
            .Header.Left.Should().Be(expected);
    }
}
