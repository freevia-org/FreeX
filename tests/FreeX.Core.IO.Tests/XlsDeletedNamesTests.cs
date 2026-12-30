using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A name deleted in FreeX stayed in an opened .xls, so it came back in Excel and FreeX. Its NAME
/// record cannot be removed, since the formulas kept from the file refer to names by index, so it
/// is hidden and pointed at #NAME?. Checked in Excel over COM on an Excel-made .xls with Alpha
/// (=Sheet1!$A$1), Beta (=Sheet1!$A$2) and Gamma (=10), B1 =Alpha*2 and B2 =Beta+Gamma: after
/// deleting Alpha and Gamma in FreeX, Name Manager lists only Beta, and B1 and B2 show #NAME? with
/// their formulas, as after deleting the names in Excel.
/// </summary>
public sealed class XlsDeletedNamesTests
{
    [Fact]
    public void ANameDeletedInFreeX_IsGoneFromTheSavedXls()
    {
        var workbook = Load(ExcelLikeXls());
        workbook.RemoveNamedRange("Alpha").Should().BeTrue();
        workbook.RemoveNamedFormula("Gamma").Should().BeTrue();

        var saved = Save(workbook);

        var hssf = new HSSFWorkbook(new MemoryStream(saved));
        for (var index = 0; index < hssf.NumberOfNames; index++)
        {
            var name = hssf.GetNameAt(index);
            var hidden = hssf.Workbook.GetNameRecord(index).IsHiddenName;
            if (name.NameName == "Beta")
            {
                hidden.Should().BeFalse();
                name.RefersToFormula.Should().Be("Sheet1!$A$2");
            }
            else
            {
                hidden.Should().BeTrue(name.NameName);
                name.RefersToFormula.Should().Be("#NAME?");
            }
        }

        var reloaded = Load(saved);
        reloaded.NamedRanges.Keys.Should().Equal("Beta");
        reloaded.NamedFormulas.Should().BeEmpty();
        reloaded.Sheets[0].GetCell(1, 2)!.FormulaText.Should().Be("Alpha*2");
        reloaded.Sheets[0].GetCell(2, 2)!.FormulaText.Should().Be("Beta+Gamma");
    }

    [Fact]
    public void ANameDefinedAgain_IsShownAgain()
    {
        var workbook = Load(ExcelLikeXls());
        workbook.RemoveNamedFormula("Gamma");
        var reopened = Load(Save(workbook));
        reopened.NamedFormulas["Gamma"] = "20";

        var hssf = new HSSFWorkbook(new MemoryStream(Save(reopened)));

        var index = Enumerable.Range(0, hssf.NumberOfNames).Single(i => hssf.GetNameAt(i).NameName == "Gamma");
        hssf.Workbook.GetNameRecord(index).IsHiddenName.Should().BeFalse();
        hssf.GetNameAt(index).RefersToFormula.Should().Be("20");
    }

    [Fact]
    public void AHiddenNameFromTheFile_IsKept()
    {
        var source = ExcelLikeXls();
        var hssf = new HSSFWorkbook(new MemoryStream(source));
        var hiddenIndex = Enumerable.Range(0, hssf.NumberOfNames).Single(i => hssf.GetNameAt(i).NameName == "Beta");
        hssf.Workbook.GetNameRecord(hiddenIndex).IsHiddenName = true;
        var stream = new MemoryStream();
        hssf.Write(stream);

        var workbook = Load(stream.ToArray());
        workbook.NamedRanges.Should().ContainKey("Beta");
        Load(Save(workbook)).NamedRanges.Should().ContainKey("Beta");
    }

    private static byte[] ExcelLikeXls()
    {
        var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(5);
        sheet.CreateRow(1).CreateCell(0).SetCellValue(7);
        foreach (var (name, refersTo) in new[] { ("Alpha", "Sheet1!$A$1"), ("Beta", "Sheet1!$A$2"), ("Gamma", "10") })
        {
            var definedName = hssf.CreateName();
            definedName.NameName = name;
            definedName.RefersToFormula = refersTo;
        }

        sheet.GetRow(0).CreateCell(1).CellFormula = "Alpha*2";
        sheet.GetRow(1).CreateCell(1).CellFormula = "Beta+Gamma";
        var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new LegacyXlsFileAdapter().Load(new MemoryStream(bytes));

    private static byte[] Save(Workbook workbook)
    {
        var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
