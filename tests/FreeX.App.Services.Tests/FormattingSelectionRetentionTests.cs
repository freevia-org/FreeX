using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class FormattingSelectionRetentionTests
{
    [Theory]
    [InlineData("bold", false)]
    [InlineData("bold", true)]
    [InlineData("wrap", false)]
    [InlineData("wrap", true)]
    [InlineData("rotation", false)]
    [InlineData("rotation", true)]
    [InlineData("format cells", false)]
    [InlineData("format cells", true)]
    [InlineData("number format", false)]
    [InlineData("number format", true)]
    public void FormattingRetainsActiveCellAndAreas(string operation, bool disjoint)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var first = GridRange.Parse("A1:B2", sheet.Id);
        var primary = GridRange.Parse("E5:G7", sheet.Id);
        var active = new CellAddress(sheet.Id, 6, 6);
        var areas = disjoint ? new[] { first, primary } : new[] { primary };
        foreach (var address in areas.SelectMany(area => area.AllCells()))
            sheet.SetCell(address, new TextValue("A long cell value"));
        session.SelectRanges(primary, areas, active);

        var result = operation switch
        {
            "bold" => session.SetSelectedRangeBold(true),
            "wrap" => session.SetSelectedRangeWrapText(true),
            "rotation" => session.SetSelectedRangeTextRotation(45),
            "format cells" => session.ApplySelectedRangeCompactFormat(new StyleDiff(Bold: true), null),
            _ => session.SetSelectedRangeNumberFormat("0.00")
        };

        result.Success.Should().BeTrue(result.ErrorMessage);
        session.SelectedRange.Should().Be(primary);
        session.SelectedRanges.Should().Equal(areas);
        session.ActiveCell.Should().Be(active);
        foreach (var address in areas.SelectMany(area => area.AllCells()))
        {
            var style = workbook.GetStyle(sheet.GetCell(address)!.StyleId);
            switch (operation)
            {
                case "bold":
                case "format cells":
                    style.Bold.Should().BeTrue();
                    break;
                case "wrap":
                    style.WrapText.Should().BeTrue();
                    break;
                case "rotation":
                    style.TextRotation.Should().Be(45);
                    break;
                default:
                    style.NumberFormat.Should().Be("0.00");
                    break;
            }
        }
        session.UndoLastEdit().Success.Should().BeTrue();
        session.RedoLastEdit().Success.Should().BeTrue();
    }
}
