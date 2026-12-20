using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class LinkedPictureRecalculationTests
{
    [Theory]
    [InlineData("workbook")]
    [InlineData("except-tables")]
    [InlineData("dirty")]
    [InlineData("sheet")]
    public void ManualCalculation_RefreshesPicturesHostedOnAnotherSheet(string calculation)
    {
        var workbook = new Workbook("Book");
        var source = workbook.AddSheet("Source");
        var destination = workbook.AddSheet("Pictures");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var input = new CellAddress(source.Id, 1, 1);
        var formula = new CellAddress(source.Id, 1, 2);
        session.SelectCell(input);
        session.CommitCellText("2").Success.Should().BeTrue();
        session.SelectCell(formula);
        session.CommitCellText("=A1*2").Success.Should().BeTrue();
        var copied = session.CopySelectedRangeText();
        session.SelectSheet(destination.Id);
        session.SelectCell(new CellAddress(destination.Id, 5, 4));
        session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();
        var picture = destination.Pictures.Single();
        picture.Cells.Single().Text.Should().Be("4");

        workbook.CalculationMode = WorkbookCalculationMode.Manual;
        session.SelectSheet(source.Id);
        session.SelectCell(input);
        session.CommitCellText("3").Success.Should().BeTrue();
        picture.Cells.Single().Text.Should().Be("4");

        switch (calculation)
        {
            case "workbook": session.RecalculateWorkbook(); break;
            case "except-tables": session.RecalculateWorkbookExceptDataTables(); break;
            case "dirty": session.RecalculateDirtyCells(); break;
            case "sheet": session.RecalculateActiveSheet(); break;
            default: throw new ArgumentOutOfRangeException(nameof(calculation));
        }

        source.GetValue(formula).Should().Be(new NumberValue(6));
        picture.Cells.Single().Text.Should().Be("6");
    }

    [Fact]
    public void DirectChangeInManualMode_RefreshesLinkedPictureWithoutRecalculation()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Source");
        using var session = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        var input = new CellAddress(sheet.Id, 1, 1);
        session.SelectCell(input);
        session.CommitCellText("2").Success.Should().BeTrue();
        var copied = session.CopySelectedRangeText();
        session.SelectCell(new CellAddress(sheet.Id, 5, 4));
        session.PastePictureFromClipboardAtActiveCell(copied, linkedPicture: true).Success.Should().BeTrue();
        workbook.CalculationMode = WorkbookCalculationMode.Manual;

        sheet.SetCell(input, new NumberValue(7));
        session.RecalculateChangedCells([input]).Should().BeNull();
        sheet.Pictures.Single().Cells.Single().Text.Should().Be("7");
    }
}
