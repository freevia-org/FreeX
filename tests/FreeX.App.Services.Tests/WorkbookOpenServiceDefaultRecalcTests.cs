using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// A formula typed into a CSV ("Total,=B2*C2+B3*C3") opened blank on macOS: the Avalonia host builds
/// <see cref="WorkbookOpenService"/> with no recalculation delegate, and the old default was a no-op,
/// so formats that carry no cached results never got calculated on open. Excel calculates them.
/// </summary>
public sealed class WorkbookOpenServiceDefaultRecalcTests
{
    [Fact]
    public async Task DefaultService_CalculatesCsvFormulasOnOpen()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "totals.csv");
        await File.WriteAllTextAsync(path, "Item,Price,Qty\nA,2.5,3\nB,4,2\nTotal,=B2*C2+B3*C3\n");
        var adapter = new CsvUtf8FileAdapter();

        var result = await new WorkbookOpenService().LoadAsync(path, adapter, ".csv", adapter.Formats[0]);

        var cell = result.Workbook.Sheets[0].GetCell(4, 2);
        cell!.FormulaText.Should().Be("B2*C2+B3*C3");
        cell.Value.Should().Be(new NumberValue(15.5));
    }

    [Fact]
    public async Task DefaultSessionOpen_ShowsCsvFormulaResult()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "totals.csv");
        await File.WriteAllTextAsync(path, "Item,Price,Qty\nA,2.5,3\nB,4,2\nTotal,=SUM(B2:B3)\n");
        var adapter = new CsvUtf8FileAdapter();
        var target = new WorkbookOpenTarget(path, adapter, ".csv", adapter.Formats[0]);

        var result = await new WorkbookOpenService().LoadAsync(path, adapter, ".csv", adapter.Formats[0]);
        var session = new WorkbookSessionFactory().CreateOpened(target, result, 500, 800);

        session.Workbook.Sheets[0].GetCell(4, 2)!.Value.Should().Be(new NumberValue(6.5));
    }
}
