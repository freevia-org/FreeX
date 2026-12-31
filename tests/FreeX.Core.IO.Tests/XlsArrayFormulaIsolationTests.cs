using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// NPOI gives every sheet it reads without an array, shared formula or data table one static record
/// list. An array formula saved to such a sheet of an opened .xls stayed in that list, so the next
/// array formula saved at the same cell, on another sheet or in a later save of any workbook, was
/// written with the first one's formula.
/// </summary>
public sealed class XlsArrayFormulaIsolationTests
{
    [Fact]
    public void ArrayFormulasOnTwoSheets_AtTheSameCell_KeepTheirOwnFormulas()
    {
        var workbook = Load(Seed(2));
        SetArray(workbook.Sheets[0], "SUM(B1:B3*2)", 1);
        SetArray(workbook.Sheets[1], "SUM(B1:B3*7)", 1);

        var saved = Save(workbook);

        Formula(saved, 0).Should().Be("SUM(B1:B3*2)");
        Formula(saved, 1).Should().Be("SUM(B1:B3*7)");
    }

    [Fact]
    public void AnArrayFormulaSavedEarlier_DoesNotReplaceOneInALaterSave()
    {
        var first = Load(Seed(1));
        SetArray(first.Sheets[0], "SUM(B1:B3*2)", 1);
        Save(first);

        var second = Load(Seed(1));
        SetArray(second.Sheets[0], "B1:B3*3", 3);
        var saved = Save(second);

        Formula(saved, 0).Should().Be("B1:B3*3");
        var reloaded = Load(saved).Sheets[0].GetCell(5, 4)!;
        reloaded.FormulaText.Should().Be("B1:B3*3");
        reloaded.LegacyArrayRows.Should().Be(3u);
    }

    // Two saves at once (a background save and one by the user) each keep their own formulas.
    [Fact]
    public void TwoSavesAtTheSameTime_KeepTheirOwnFormulas()
    {
        var seed = Seed(1);
        Parallel.For(0, 40, index =>
        {
            var workbook = Load(seed);
            var formula = $"SUM(B1:B3*{index + 2})";
            SetArray(workbook.Sheets[0], formula, 1);
            Formula(Save(workbook), 0).Should().Be(formula);
        });
    }

    // Nothing a save or a load does is left in NPOI's static list, so a file opened afterwards (an
    // array, a shared formula or a data table looked up by its cell) finds only its own records.
    [Fact]
    public void NothingIsLeftInTheSharedList()
    {
        var workbook = Load(Seed(2));
        SetArray(workbook.Sheets[0], "SUM(B1:B3*2)", 1);
        SetArray(workbook.Sheets[1], "B1:B3*3", 3);
        var added = workbook.AddSheet("Added");
        SetArray(added, "B1:B3*4", 2);
        Load(Save(workbook));

        var empty = (SharedValueManager)typeof(SharedValueManager)
            .GetField("EMPTY", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        foreach (var field in new[] { "_arrayRecords", "_tableRecords", "_groupsBySharedFormulaRecord" })
            ((System.Collections.ICollection)typeof(SharedValueManager).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(empty)!)
                .Count.Should().Be(0, field);
    }

    // A newer NPOI that renames the fields this is done through must fail here, not let a save
    // write another array's formula.
    [Fact]
    public void TheSheetsOfAnOpenedFile_CanBeIsolated()
    {
        using var opened = new HSSFWorkbook(new MemoryStream(Seed(2)));
        NpoiSharedValues.TryIsolate(opened).Should().BeTrue();
    }

    private static byte[] Seed(int sheets)
    {
        var workbook = new Workbook("Book1");
        for (var index = 1; index <= sheets; index++)
        {
            var sheet = workbook.AddSheet("Sheet" + index);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(index)));
        }

        return Save(workbook);
    }

    private static void SetArray(Sheet sheet, string formula, uint rows)
    {
        var anchor = Cell.FromFormula("=" + formula);
        anchor.Value = new NumberValue(1);
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        anchor.LegacyArrayRows = rows;
        anchor.LegacyArrayCols = 1;
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), anchor);
    }

    private static string Formula(byte[] xls, int sheet)
    {
        using var saved = new HSSFWorkbook(new MemoryStream(xls));
        var cell = saved.GetSheetAt(sheet).GetRow(4).GetCell(3);
        cell.IsPartOfArrayFormulaGroup.Should().BeTrue();
        return cell.CellFormula;
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] xls) => new LegacyXlsFileAdapter().Load(new MemoryStream(xls));
}
