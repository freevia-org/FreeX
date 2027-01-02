using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

// Excel 365: an .xlsx whose name Delta was deleted keeps =Delta*2 (#NAME?) when saved as .xls,
// and so does a formula on a name that was never defined (=Nope+1). Excel writes an empty NAME
// record for each such name, which its Name Manager does not list. FreeX wrote the formula's
// value instead, with a warning.
public class XlsUndefinedNameFormulaTests
{
    [Fact]
    public void FormulasOnUndefinedNames_AreKept()
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromFormula("Delta*2"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromFormula("Nope+Delta"));
        workbook.NamedFormulas["Kept"] = "7";

        using var saved = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, saved);

        result.Warnings.Should().BeEmpty();
        using (var hssf = new HSSFWorkbook(new MemoryStream(saved.ToArray())))
        {
            var target = hssf.GetSheetAt(0);
            target.GetRow(0).GetCell(0).CellFormula.Should().Be("Delta*2");
            target.GetRow(1).GetCell(0).CellFormula.Should().Be("Nope+Delta");
            foreach (var name in new[] { "Delta", "Nope" })
            {
                var record = hssf.Workbook.GetNameRecord(hssf.GetNameIndex(name));
                record.NameDefinition.Should().BeEmpty();
                record.IsHiddenName.Should().BeFalse();
            }
        }

        var reloaded = new LegacyXlsFileAdapter().Load(new MemoryStream(saved.ToArray()));
        reloaded.NamedRanges.Keys.Concat(reloaded.NamedFormulas.Keys).Should().BeEquivalentTo(["Kept"]);
        var reloadedSheet = reloaded.Sheets[0];
        reloadedSheet.GetCell(new CellAddress(reloadedSheet.Id, 1, 1))!.FormulaText.Should().Be("Delta*2");
        reloadedSheet.GetCell(new CellAddress(reloadedSheet.Id, 2, 1))!.FormulaText.Should().Be("Nope+Delta");
    }
}
