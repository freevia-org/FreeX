using System.Reflection;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Manual page breaks as Excel writes and reads them, checked in Excel over COM:
/// <list type="bullet">
/// <item>A break set inside a print area (C3:H20) spans only its columns (C:H) or rows (3:20); an
/// edited .xls save rewrote it across the whole sheet. Its span is now kept as the break's min and
/// max, as .xlsx keeps it, and Excel shows the same extents after FreeX's save.</item>
/// <item>Breaks past row 65,536 or column IV were dropped from an .xls save without a warning.</item>
/// <item>Excel cannot open an .xlsx or .xlsb with 1,025 breaks one way, or an .xls with 1,027,
/// and stops adding them at 1,023. FreeX's files are capped to what Excel opens.</item>
/// </list>
/// </summary>
public sealed class PageBreakSpansAndLimitsTests
{
    [Fact]
    public void ABreakInsideAPrintArea_KeepsItsSpan_InAnEditedXls()
    {
        var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("S");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        sheet.Sheet.PageSettings.SetRowBreak(8, 2, 7);
        sheet.Sheet.PageSettings.SetRowBreak(23, 0, 255);
        sheet.Sheet.PageSettings.SetColumnBreak(4, 2, 19);
        var source = new MemoryStream();
        hssf.Write(source);

        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(source.ToArray()));
        workbook.Sheets[0].RowPageBreaksMetadata!.BreakNativeAttributes[10].Should().Contain("min", "2").And.Contain("max", "7");
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 1, 1), new NumberValue(42));

        var saved = OpenSaved(new LegacyXlsFileAdapter(), workbook);

        Spans(saved, "RowBreaksRecord").Should().Equal("8:2-7", "23:0-255");
        Spans(saved, "ColumnBreaksRecord").Should().Equal("4:2-19");
    }

    [Fact]
    public void AnXlsxBreakSpan_IsWrittenToXls()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.RowPageBreaks.Add(10);
        sheet.RowPageBreaks.Add(15);
        sheet.RowPageBreaksMetadata = new WorksheetPageBreaksMetadataModel();
        sheet.RowPageBreaksMetadata.BreakNativeAttributes[10] = new() { ["min"] = "2", ["max"] = "7", ["man"] = "1" };
        sheet.RowPageBreaksMetadata.BreakNativeAttributes[15] = new() { ["max"] = "16383", ["man"] = "1" };

        Spans(OpenSaved(new LegacyXlsFileAdapter(), workbook), "RowBreaksRecord").Should().Equal("8:2-7", "13:0-255");
    }

    [Fact]
    public void BreaksPastTheXlsGrid_AreReportedWithTheCells()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        sheet.RowPageBreaks.Add(70000);
        sheet.ColumnPageBreaks.Add(300);
        sheet.SetCell(new CellAddress(sheet.Id, 70001, 1), new NumberValue(1));

        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, new MemoryStream());

        result.Warnings.Should().ContainSingle(warning => warning.Contains("1 cell and 2 page breaks beyond row 65,536", StringComparison.Ordinal));
    }

    [Fact]
    public void BreaksPastExcelsLimit_AreCappedInEveryFormat()
    {
        var workbook = new Workbook("w");
        var sheet = workbook.AddSheet("S");
        for (var row = 2u; row < 1102; row++)
            sheet.RowPageBreaks.Add(row * 2);

        var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        stream.Position = 0;
        new HSSFWorkbook(stream).GetSheetAt(0).RowBreaks.Should().HaveCount(1026);
        result.Warnings.Should().ContainSingle(warning => warning.Contains("74 more were not saved", StringComparison.Ordinal));

        var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, xlsx);
        xlsx.Position = 0;
        new XlsxFileAdapter().Load(xlsx).Sheets[0].RowPageBreaks.Should().HaveCount(1024);
    }

    private static HSSFWorkbook OpenSaved(LegacyXlsFileAdapter adapter, Workbook workbook)
    {
        var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        return new HSSFWorkbook(stream);
    }

    private static List<string> Spans(HSSFWorkbook hssf, string record)
    {
        var pageSettings = ((HSSFSheet)hssf.GetSheetAt(0)).Sheet.PageSettings;
        var breaks = (PageBreakRecord)typeof(PageSettingsBlock)
            .GetProperty(record, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetValue(pageSettings)!;
        var spans = new List<string>();
        var enumerator = breaks.GetBreaksEnumerator();
        while (enumerator.MoveNext())
            spans.Add($"{enumerator.Current.main}:{enumerator.Current.subFrom}-{enumerator.Current.subTo}");
        return spans;
    }
}
