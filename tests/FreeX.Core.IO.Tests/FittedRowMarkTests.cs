using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A row fitted to its content (Sheet.AutoFitRowHeights) keeps that mark through FreeX's own
/// format, .xls, and an .xlsx or .xlsb written from either, so it keeps growing and shrinking with
/// its content. It was lost in FreeX's own format, .xls read every row as set by hand, and .xlsx
/// wrote a fitted row from any source but a loaded .xlsx with customHeight. Checked in Excel: a
/// fitted row saved by FreeX to .xls, .xlsx and .xlsb shrinks back when given short text, and a
/// row set by hand does not.
/// </summary>
public sealed class FittedRowMarkTests
{
    private static Workbook Build()
    {
        var workbook = new Workbook("Fit");
        var sheet = workbook.AddSheet("Sheet1");
        foreach (var row in new uint[] { 2, 3 })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("text"));
            sheet.RowHeights[row] = 97;
        }
        sheet.AutoFitRowHeights.Add(2);
        return workbook;
    }

    private static byte[] Save(IFileAdapter adapter, Workbook workbook)
    {
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        return stream.ToArray();
    }

    [Fact]
    public void FreeXsOwnFormat_KeepsTheMark()
    {
        var sheet = new NativeJsonAdapter().Load(new MemoryStream(Save(new NativeJsonAdapter(), Build()))).Sheets[0];

        (sheet.RowHeights[2], sheet.RowHeights[3]).Should().Be((97, 97));
        sheet.AutoFitRowHeights.Should().Equal(2u);
    }

    [Fact]
    public void AWorkbookWithNoFittedRows_StillWritesTheList()
    {
        var workbook = new Workbook("Plain");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[2] = 40;

        var json = Encoding.UTF8.GetString(Save(new NativeJsonAdapter(), workbook));

        json.Should().Contain("\"FittedRows\":[]");
        new NativeJsonAdapter().Load(new MemoryStream(Encoding.UTF8.GetBytes(json))).Sheets[0].RowFitUnknown.Should().BeFalse();
    }

    [Fact]
    public void AFileWithoutTheMark_LeavesItsRowsForTheAppToDecide()
    {
        // Files from 0.9 and earlier have no list: the app decides which rows are fitted when it
        // opens the sheet (RowFitRuleTests); until then no row is marked.
        var json = Encoding.UTF8.GetString(Save(new NativeJsonAdapter(), Build()));
        json.Should().Contain("\"FittedRows\"");
        var old = System.Text.RegularExpressions.Regex.Replace(json, "\"FittedRows\"\\s*:\\s*\\[[^\\]]*\\]\\s*,?", "");

        var sheet = new NativeJsonAdapter().Load(new MemoryStream(Encoding.UTF8.GetBytes(old))).Sheets[0];

        sheet.RowHeights.Should().ContainKeys(2u, 3u);
        sheet.AutoFitRowHeights.Should().BeEmpty();
        sheet.RowFitUnknown.Should().BeTrue();
    }

    [Fact]
    public void Xls_WritesAFittedRowWithoutFUnsynced_AndReadsItBack()
    {
        var xls = Save(new LegacyXlsFileAdapter(), Build());

        using (var book = new HSSFWorkbook(new MemoryStream(xls)))
        {
            var sheet = book.GetSheetAt(0);
            ((HSSFRow)sheet.GetRow(1)).RowRecord.BadFontHeight.Should().BeFalse();
            ((HSSFRow)sheet.GetRow(2)).RowRecord.BadFontHeight.Should().BeTrue();
        }
        new LegacyXlsFileAdapter().Load(new MemoryStream(xls)).Sheets[0].AutoFitRowHeights.Should().Equal(2u);
    }

    [Fact]
    public void Xlsx_FromAnotherSource_WritesAFittedRowWithoutCustomHeight()
    {
        var xlsx = Save(new XlsxFileAdapter(), Build());

        using var archive = new ZipArchive(new MemoryStream(xlsx));
        using var entry = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var rows = XDocument.Load(entry).Descendants().Where(e => e.Name.LocalName == "row")
            .ToDictionary(row => (string)row.Attribute("r")!);
        rows["2"].Attribute("customHeight").Should().BeNull();
        rows["2"].Attribute("ht").Should().NotBeNull();
        ((string?)rows["3"].Attribute("customHeight")).Should().Be("1");
    }
}
