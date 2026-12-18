using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class MultiAreaSelectionRetentionTests
{
    [Theory]
    [InlineData(FillCellsDirection.Down)]
    [InlineData(FillCellsDirection.Up)]
    [InlineData(FillCellsDirection.Right)]
    [InlineData(FillCellsDirection.Left)]
    public void FillRetainsAllAreasAndActiveCell(FillCellsDirection direction)
    {
        var (workbook, sheet, session) = CreateSession();
        using (session)
        {
            var first = GridRange.Parse("A1:C3", sheet.Id);
            var second = GridRange.Parse("F5:H7", sheet.Id);
            var active = new CellAddress(sheet.Id, 6, 7);
            foreach (var address in first.AllCells().Concat(second.AllCells()))
                sheet.SetCell(address, new NumberValue(address.Row * 10 + address.Col));
            session.SelectRanges(second, [first, second], active);

            var result = session.FillSelectedRange(direction);
            result.Success.Should().BeTrue(result.ErrorMessage);
            session.SelectedRanges.Should().Equal(first, second);
            session.SelectedRange.Should().Be(second);
            session.ActiveCell.Should().Be(active);
            session.UndoLastEdit().Success.Should().BeTrue();
            session.RedoLastEdit().Success.Should().BeTrue();
        }
    }

    [Fact]
    public void MergeAndUnmergeRetainDisjointSelection()
    {
        var (workbook, sheet, session) = CreateSession();
        using (session)
        {
            var first = GridRange.Parse("A1:B2", sheet.Id);
            var second = GridRange.Parse("E5:F6", sheet.Id);
            sheet.SetCell(first.Start, new TextValue("First"));
            sheet.SetCell(second.Start, new TextValue("Second"));
            session.SelectRanges(second, [first, second]);

            session.MergeAndCenterSelectedRange().Success.Should().BeTrue();
            sheet.MergedRegions.Should().Contain([first, second]);
            session.SelectedRanges.Should().Equal(first, second);
            session.UnmergeSelectedRange().Success.Should().BeTrue();
            sheet.MergedRegions.Should().BeEmpty();
            session.SelectedRanges.Should().Equal(first, second);
            session.SelectedRange.Should().Be(second);
        }
    }

    [Fact]
    public void BorderPresetAndFontSizeApplyToEveryAreaAndAreUndoable()
    {
        var (workbook, sheet, session) = CreateSession();
        using (session)
        {
            var first = GridRange.Parse("A1:B2", sheet.Id);
            var second = GridRange.Parse("E5:F6", sheet.Id);
            var outside = new CellAddress(sheet.Id, 3, 3);
            foreach (var address in first.AllCells().Concat(second.AllCells()).Append(outside))
                sheet.SetCell(address, new NumberValue(1));
            session.SelectRanges(second, [first, second]);

            session.SetSelectedRangeBorderPreset(CellBorderPreset.Outside).Success.Should().BeTrue();
            session.SelectedRanges.Should().Equal(first, second);
            foreach (var address in new[] { first.Start, second.Start })
                workbook.GetStyle(sheet.GetCell(address)!.StyleId).BorderTop.Style.Should().Be(BorderStyle.Thin);
            workbook.GetStyle(sheet.GetCell(outside)!.StyleId).BorderTop.Style.Should().Be(BorderStyle.None);

            session.SetSelectedRangeFontSize(18).Success.Should().BeTrue();
            session.SelectedRanges.Should().Equal(first, second);
            foreach (var address in first.AllCells().Concat(second.AllCells()))
                workbook.GetStyle(sheet.GetCell(address)!.StyleId).FontSize.Should().Be(18);
            workbook.GetStyle(sheet.GetCell(outside)!.StyleId).FontSize.Should().Be(11);

            session.UndoLastEdit().Success.Should().BeTrue();
            foreach (var address in first.AllCells().Concat(second.AllCells()))
                workbook.GetStyle(sheet.GetCell(address)!.StyleId).FontSize.Should().Be(11);
            session.UndoLastEdit().Success.Should().BeTrue();
            workbook.GetStyle(sheet.GetCell(second.Start)!.StyleId).BorderTop.Style.Should().Be(BorderStyle.None);
        }
    }

    [Fact]
    public void InsideBorderSkipsSingleCellAreaAndStillFormatsOtherAreas()
    {
        var (workbook, sheet, session) = CreateSession();
        using (session)
        {
            var first = GridRange.Parse("A1:B2", sheet.Id);
            var single = GridRange.ParseCellOrRange("E5", sheet.Id);
            session.SelectRanges(single, [first, single]);
            session.SetSelectedRangeBorderPreset(CellBorderPreset.Inside).Success.Should().BeTrue();
            var styleId = sheet.GetStyleOnly(first.Start.Row, first.Start.Col)!.Value;
            workbook.GetStyle(styleId).BorderRight.Style.Should().Be(BorderStyle.Thin);
            session.SelectedRanges.Should().Equal(first, single);
        }
    }

    [Fact]
    public void DrawAndEraseBordersUseEveryArea()
    {
        var (workbook, sheet, session) = CreateSession();
        using (session)
        {
            var first = GridRange.Parse("A1:B2", sheet.Id);
            var second = GridRange.Parse("E5:F6", sheet.Id);
            session.SelectRanges(second, [first, second]);
            session.SetSelectedRangeDrawBorder(BorderDrawMode.DrawGrid, BorderStyle.Double).Success.Should().BeTrue();
            session.SelectedRanges.Should().Equal(first, second);
            foreach (var address in new[] { first.Start, second.Start })
                workbook.GetStyle(sheet.GetStyleOnly(address.Row, address.Col)!.Value).BorderTop.Style.Should().Be(BorderStyle.Double);

            session.SetSelectedRangeDrawBorder(BorderDrawMode.Erase).Success.Should().BeTrue();
            session.SelectedRanges.Should().Equal(first, second);
            foreach (var address in new[] { first.Start, second.Start })
            {
                var styleId = sheet.GetStyleOnly(address.Row, address.Col) ?? sheet.GetCell(address)?.StyleId ?? StyleId.Default;
                workbook.GetStyle(styleId).BorderTop.Style.Should().Be(BorderStyle.None);
            }
            session.UndoLastEdit().Success.Should().BeTrue();
            foreach (var address in new[] { first.Start, second.Start })
                workbook.GetStyle(sheet.GetStyleOnly(address.Row, address.Col)!.Value).BorderTop.Style.Should().Be(BorderStyle.Double);
        }
    }

    private static (Workbook Workbook, Sheet Sheet, WorkbookSession Session) CreateSession()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        return (workbook, sheet, session);
    }
}
