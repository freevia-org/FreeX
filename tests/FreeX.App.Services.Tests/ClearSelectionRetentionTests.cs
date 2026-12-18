using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ClearSelectionRetentionTests
{
    [Theory]
    [InlineData("contents", false)]
    [InlineData("contents", true)]
    [InlineData("all", false)]
    [InlineData("all", true)]
    [InlineData("formats", false)]
    [InlineData("formats", true)]
    [InlineData("comments", false)]
    [InlineData("comments", true)]
    [InlineData("hyperlinks", false)]
    [InlineData("hyperlinks", true)]
    [InlineData("remove hyperlinks", false)]
    [InlineData("remove hyperlinks", true)]
    public void ClearKeepsTheActiveCellAndSelection(string operation, bool disjoint)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var first = GridRange.Parse("A1:C3", sheet.Id);
        var second = GridRange.Parse("F5:H7", sheet.Id);
        var active = new CellAddress(sheet.Id, 6, 7);
        var outside = new CellAddress(sheet.Id, 4, 4);
        var ranges = disjoint ? new[] { first, second } : new[] { second };
        foreach (var address in ranges.SelectMany(range => range.AllCells()).Append(outside))
        {
            sheet.SetCell(address, new NumberValue(42));
            sheet.Comments[address] = "Note";
            sheet.Hyperlinks[address] = "https://example.test";
        }

        session.SelectRanges(second, ranges, active);
        session.SetSelectedRangeFontSize(18).Success.Should().BeTrue();
        session.SelectRanges(second, ranges, active);
        var result = operation switch
        {
            "contents" => session.ClearSelectedRangeContents(),
            "all" => session.ClearSelectedRangeAll(),
            "formats" => session.ClearSelectedRangeFormats(),
            "comments" => session.ClearSelectedRangeComments(),
            "hyperlinks" => session.ClearSelectedRangeHyperlinks(),
            _ => session.RemoveSelectedRangeHyperlinks()
        };

        result.Success.Should().BeTrue(result.ErrorMessage);
        session.SelectedRange.Should().Be(second);
        session.SelectedRanges.Should().Equal(ranges);
        session.ActiveCell.Should().Be(active);
        foreach (var address in ranges.SelectMany(range => range.AllCells()))
        {
            if (operation is "contents" or "all")
                sheet.GetValue(address).Should().NotBe(new NumberValue(42));
            if (operation is "comments" or "all")
                sheet.Comments.Should().NotContainKey(address);
            if (operation is "hyperlinks" or "remove hyperlinks" or "all")
                sheet.Hyperlinks.Should().NotContainKey(address);
            if (operation is "formats" or "all")
                workbook.GetStyle(sheet.GetCell(address)?.StyleId ?? StyleId.Default).FontSize.Should().Be(11);
        }

        sheet.GetValue(outside).Should().Be(new NumberValue(42));
        sheet.Comments.Should().ContainKey(outside);
        sheet.Hyperlinks.Should().ContainKey(outside);
        session.UndoLastEdit().Success.Should().BeTrue();
        sheet.GetValue(active).Should().Be(new NumberValue(42));
        sheet.Comments.Should().ContainKey(active);
        sheet.Hyperlinks.Should().ContainKey(active);
        session.RedoLastEdit().Success.Should().BeTrue();
    }
}
