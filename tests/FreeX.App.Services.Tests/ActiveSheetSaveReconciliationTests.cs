using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ActiveSheetSaveReconciliationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReconcileViewStateForSave_ProjectsSavingWindowsActiveSheet(bool saveSibling)
    {
        var workbook = new Workbook("Book");
        var first = workbook.AddSheet("First");
        var second = workbook.AddSheet("Second");
        first.SetCell(new CellAddress(first.Id, 1, 1), new TextValue("first window"));
        second.SetCell(new CellAddress(second.Id, 1, 1), new TextValue("second window"));
        workbook.ActiveSheetIndex = 0;
        using var root = new WorkbookSessionFactory().Create(
            new StartupWorkbookLoadResult(workbook, "Book.fxl", "Opened .fxl.", IsFallback: false),
            viewportHeight: 240, viewportWidth: 320);
        using var sibling = root.CreateSiblingView(viewportHeight: 240, viewportWidth: 320);
        sibling.SelectSheet(second.Id);

        var savingView = saveSibling ? sibling : root;
        var otherView = saveSibling ? root : sibling;
        var expectedIndex = saveSibling ? 1 : 0;
        var otherIndex = saveSibling ? 0 : 1;

        // Selecting even the already active tab projects that window's sheet onto the shared workbook.
        otherView.SelectSheet(workbook.Sheets[otherIndex].Id);
        workbook.ActiveSheetIndex.Should().Be(otherIndex);
        savingView.ActiveSheet.Id.Should().Be(workbook.Sheets[expectedIndex].Id);

        savingView.ReconcileViewStateForSave();
        workbook.ActiveSheetIndex.Should().Be(expectedIndex);
        otherView.ActiveSheet.Id.Should().Be(workbook.Sheets[otherIndex].Id);

        using var csv = new MemoryStream();
        var csvAdapter = new CsvFileAdapter();
        csvAdapter.Save(workbook, csv);
        csv.Position = 0;
        csvAdapter.Load(csv).Sheets[0].GetCell(1, 1)!.Value.Should().Be(
            new TextValue(saveSibling ? "second window" : "first window"));

        using var xlsx = new MemoryStream();
        var xlsxAdapter = new XlsxFileAdapter();
        xlsxAdapter.Save(workbook, xlsx);
        xlsx.Position = 0;
        xlsxAdapter.Load(xlsx).ActiveSheetIndex.Should().Be(expectedIndex);
    }
}
