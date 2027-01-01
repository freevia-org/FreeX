using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.Util;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer does not write charts, controls, pivot tables or sparklines from the model, nor
/// a picture the format cannot hold (conditional formats and validations it does), and the reader does not show every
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
        sheet.Sparklines.Add(new SparklineModel());
        sheet.Pictures.Add(new PictureModel());

        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, new MemoryStream());

        result.Warnings.Should().HaveCount(2);
        result.Warnings.Should().ContainSingle(warning => warning.StartsWith(
                "[xls-save]: Saving to the Excel 97-2003 format does not write this workbook's 1 sparkline yet, so it was left out.", StringComparison.Ordinal))
            .Which.Should().Contain("The format has no sparklines.");
        result.Warnings.Should().ContainSingle(warning => warning.Contains("could not take: picture (a linked picture of cells)", StringComparison.Ordinal));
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
    public void ChangingAConditionalFormatFromTheXls_IsSaved_WithoutAWarning()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(XlsWithValidationAndRule()));
        workbook.Sheets[0].ConditionalFormats[0].Value1 = "20";

        using var saved = new MemoryStream();
        var result = adapter.SaveWithWarnings(workbook, saved);

        result.Warnings.Should().BeEmpty();
        adapter.Load(new MemoryStream(saved.ToArray())).Sheets[0].ConditionalFormats[0].Value1.Should().Be("20");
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
