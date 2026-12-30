using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// NPOI starts a new sheet set to fit on one page, 1 wide by 1 tall, with 0.75 and 1 inch margins,
/// so every new workbook or .xlsx saved as .xls printed shrunk onto one page. A sheet the save
/// creates now gets the model's scaling and margins, and a sheet from the file keeps its own.
/// </summary>
public sealed class XlsNewSheetPageSetupTests
{
    [Fact]
    public void NewSheet_PrintsAtFullSizeWithExcelsMargins()
    {
        var saved = Save(NewWorkbook(_ => { }));

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var target = hssf.GetSheetAt(0);
        target.FitToPage.Should().BeFalse();
        target.PrintSetup.Scale.Should().Be(100);
        var sheet = Load(saved).Sheets[0];
        sheet.FitToPage.Should().NotBe(true);
        sheet.ScaleToFit.Should().Be(new WorksheetScaleToFit(100, null, null));
        sheet.PageMargins.Should().Be(WorksheetPageMargins.Normal);
        (sheet.HeaderMargin, sheet.FooterMargin).Should().Be((0.3, 0.3));
    }

    [Fact]
    public void NewSheet_KeepsItsScaleFitAndMargins()
    {
        var scaled = Load(Save(NewWorkbook(sheet =>
        {
            sheet.ScaleToFit = new WorksheetScaleToFit(80, null, null);
            sheet.PageMargins = WorksheetPageMargins.Wide;
            sheet.HeaderMargin = 0.5;
        }))).Sheets[0];
        var fitted = Load(Save(NewWorkbook(sheet =>
        {
            sheet.FitToPage = true;
            sheet.ScaleToFit = new WorksheetScaleToFit(null, 2, null);
        }))).Sheets[0];

        scaled.ScaleToFit.Should().Be(new WorksheetScaleToFit(80, null, null));
        scaled.PageMargins.Should().Be(WorksheetPageMargins.Wide);
        scaled.HeaderMargin.Should().Be(0.5);
        fitted.FitToPage.Should().BeTrue();
        fitted.ScaleToFit.Should().Be(new WorksheetScaleToFit(null, 2, null));
    }

    [Fact]
    public void SheetFromTheFile_KeepsItsFitToPage()
    {
        // An .xls an older FreeX saved fitted to one page looks the same as one a user fitted.
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Fitted");
        source.CreateRow(0).CreateCell(0).SetCellValue(1);
        source.FitToPage = true;
        source.PrintSetup.FitWidth = 1;
        source.PrintSetup.FitHeight = 1;

        var sheet = Load(Save(Load(Write(hssf)))).Sheets[0];

        sheet.FitToPage.Should().BeTrue();
        sheet.ScaleToFit.Should().Be(new WorksheetScaleToFit(null, 1, 1));
    }

    [Fact]
    public void SheetNotSetToFit_IsReadAtItsScale()
    {
        // Excel keeps 1 by 1 in the setup of every sheet; it counts only when the sheet fits.
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Scaled");
        source.FitToPage = false;
        source.PrintSetup.FitWidth = 1;
        source.PrintSetup.FitHeight = 1;
        source.PrintSetup.Scale = 80;

        var sheet = Load(Write(hssf)).Sheets[0];

        sheet.ScaleToFit.Should().Be(new WorksheetScaleToFit(80, null, null));
    }

    private static Workbook NewWorkbook(Action<Sheet> setUp)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        setUp(sheet);
        return workbook;
    }

    private static byte[] Write(HSSFWorkbook hssf)
    {
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
