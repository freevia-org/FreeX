using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer does not write conditional formats, validations, charts, pictures, shapes,
/// controls, pivot tables or sparklines from the model, and the reader does not show every
/// drawing object an .xls holds. Each case is named to the user instead of being lost silently.
/// </summary>
public sealed class LegacyXlsObjectWarningTests
{
    [Fact]
    public void SavingAWorkbookFromAnotherFormat_NamesEachKindOfObjectLeftOut()
    {
        var workbook = new Workbook("Objects");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        sheet.DataValidations.Add(new DataValidation { Type = DvType.List, Formula1 = "a,b" });
        sheet.DataValidations.Add(new DataValidation { Type = DvType.WholeNumber, Formula1 = "1" });
        sheet.Sparklines.Add(new SparklineModel());

        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, new MemoryStream());

        result.Warnings.Should().ContainSingle().Which.Should()
            .StartWith("[xls-save]: Saving to the Excel 97-2003 format does not write this workbook's 2 data validation rules and 1 sparkline yet, so they were left out.")
            .And.Contain("The format has no sparklines.");
    }

    [Fact]
    public void SavingAWorkbookWithNoSuchObjects_DoesNotWarn()
    {
        var workbook = new Workbook("Plain");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });

        new LegacyXlsFileAdapter().SaveWithWarnings(workbook, new MemoryStream()).Warnings.Should().BeEmpty();
    }

    [Fact]
    public void ChangingAnObjectFromTheXls_NamesTheKindThatChanged()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithValidationAndRule()));
        workbook.Sheets[0].DataValidations[0].Formula1 = "Other,Closed";

        var result = adapter.SaveWithWarnings(workbook, new MemoryStream());

        result.Warnings.Should().ContainSingle().Which.Should()
            .StartWith("[xls-save]: The data validations were changed in FreeX.");
    }

    [Fact]
    public void AddingASparklineToAnXls_IsNamed()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithValidationAndRule()));
        workbook.Sheets[0].Sparklines.Add(new SparklineModel());

        adapter.SaveWithWarnings(workbook, new MemoryStream()).Warnings
            .Should().ContainSingle().Which.Should().StartWith("[xls-save]: The sparklines were changed in FreeX.");
    }

    // An .xls row is 14.5 pt; FreeX keeps it as 19 pixels, which is 14.25 pt. A save after an edit
    // wrote 14.25 back, so every row shrank and the drawings on the sheet moved up.
    [Fact]
    public void ASaveAfterAnEdit_KeepsTheFilesRowHeights()
    {
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Data");
        source.DefaultRowHeightInPoints = 14.5f;
        source.CreateRow(0).CreateCell(0).SetCellValue(1);
        var tall = source.CreateRow(2);
        tall.CreateCell(0).SetCellValue(2);
        tall.HeightInPoints = 20.5f;
        var bytes = Write(hssf);

        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(bytes));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new Cell { Value = new NumberValue(3) });
        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);

        var written = new HSSFWorkbook(new MemoryStream(saved.ToArray())).GetSheetAt(0);
        written.DefaultRowHeightInPoints.Should().Be(14.5f);
        written.GetRow(0).HeightInPoints.Should().Be(14.5f);
        written.GetRow(2).HeightInPoints.Should().Be(20.5f);
    }

    [Fact]
    public void ARowHeightChangedInFreeX_IsStillWritten()
    {
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Data");
        source.DefaultRowHeightInPoints = 14.5f;
        source.CreateRow(0).CreateCell(0).SetCellValue(1);
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(Write(hssf)));
        workbook.Sheets[0].RowHeights[1] = 40;

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);

        new HSSFWorkbook(new MemoryStream(saved.ToArray())).GetSheetAt(0).GetRow(0).HeightInPoints.Should().Be(30f);
    }

    private static byte[] XlsWithValidationAndRule()
    {
        using var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue("original");
        var helper = sheet.GetDataValidationHelper();
        sheet.AddValidationData(helper.CreateValidation(
            helper.CreateExplicitListConstraint(["Open", "Closed"]),
            new CellRangeAddressList(1, 2, 0, 0)));
        var formats = sheet.SheetConditionalFormatting;
        formats.AddConditionalFormatting(
            [new CellRangeAddress(1, 2, 1, 1)],
            formats.CreateConditionalFormattingRule(NPOI.SS.UserModel.ComparisonOperator.GreaterThan, "10"));
        return Write(hssf);
    }

    private static byte[] Write(HSSFWorkbook hssf)
    {
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }
}
