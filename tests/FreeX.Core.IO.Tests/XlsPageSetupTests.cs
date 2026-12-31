using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// The .xls writer never wrote page setup: margins, orientation, paper, scaling, page order,
/// centering, print options and headers and footers were lost on every save from a new workbook or
/// an .xlsx, and every change to them in an .xls was lost.
/// </summary>
public sealed class XlsPageSetupTests
{
    [Fact]
    public void NewWorkbook_KeepsItsPageSetup()
    {
        var sheet = Load(Save(NewWorkbook(SetEverything))).Sheets[0];

        ShouldHaveEverything(sheet);
    }

    [Fact]
    public void ChangesToAnXlsSheet_AreSaved()
    {
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Sheet1");
        source.CreateRow(0).CreateCell(0).SetCellValue(1);
        source.SetMargin(MarginType.LeftMargin, 0.9);
        source.PrintSetup.Landscape = false;
        source.PrintSetup.Scale = 90;
        source.Header.Center = "Old";
        var workbook = Load(Write(hssf));
        SetEverything(workbook.Sheets[0]);

        var sheet = Load(Save(workbook)).Sheets[0];

        ShouldHaveEverything(sheet);
    }

    [Fact]
    public void ClearedSettings_AreSaved()
    {
        var workbook = Load(Save(NewWorkbook(SetEverything)));
        var cleared = workbook.Sheets[0];
        cleared.FirstPageNumber = null;
        cleared.PrintComments = WorksheetPrintComments.None;
        cleared.PageHeader = new("", "", "");
        cleared.DifferentFirstPageHeaderFooter = false;
        cleared.DifferentOddEvenHeaderFooter = false;
        cleared.HeaderFooterAlignWithMargins = true;
        cleared.FirstPageHeader = new("", "", "");
        cleared.EvenPageFooter = new("", "", "");
        cleared.CenterHorizontallyOnPage = false;
        cleared.PrintGridlines = false;

        var sheet = Load(Save(workbook)).Sheets[0];

        sheet.FirstPageNumber.Should().BeNull();
        sheet.PrintComments.Should().Be(WorksheetPrintComments.None);
        sheet.PageHeader.Should().Be(new WorksheetHeaderFooter("", "", ""));
        sheet.DifferentFirstPageHeaderFooter.Should().BeFalse();
        sheet.DifferentOddEvenHeaderFooter.Should().BeFalse();
        sheet.HeaderFooterAlignWithMargins.Should().BeTrue();
        sheet.FirstPageHeader.Should().Be(new WorksheetHeaderFooter("", "", ""));
        sheet.CenterHorizontallyOnPage.Should().BeFalse();
        sheet.PrintGridlines.Should().BeFalse();
    }

    [Fact]
    public void HeaderCodes_AreWrittenAsExcelWritesThem()
    {
        var saved = Save(NewWorkbook(sheet => sheet.PageHeader = new("R&&D &[Date]", "Page &[Page] of &[Pages]", "&[File] &[Tab]")));

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        ((HSSFHeader)hssf.GetSheetAt(0).Header).RawText.Should().Be("&LR&&D &D&CPage &P of &N&R&F &A");
        Load(saved).Sheets[0].PageHeader.Should().Be(new WorksheetHeaderFooter("R&&D &[Date]", "Page &[Page] of &[Pages]", "&[File] &[Tab]"));
    }

    [Fact]
    public void HeaderLongerThanExcel97Allows_IsLeftOutWithAWarning()
    {
        var workbook = NewWorkbook(sheet =>
        {
            sheet.PageHeader = new("", new string('H', 300), "");
            sheet.PageFooter = new("", "Footer", "");
        });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        var sheet = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().Contain(warning => warning.Contains("header is longer than the 255 characters"));
        sheet.PageHeader.Should().Be(new WorksheetHeaderFooter("", "", ""));
        sheet.PageFooter.Center.Should().Be("Footer");
    }

    [Fact]
    public void PaperSizeFreeXDoesNotList_KeepsItsCode()
    {
        using var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Sheet1");
        source.PrintSetup.PaperSize = 119;
        source.PrintSetup.ValidSettings = false;
        var workbook = Load(Write(hssf));
        workbook.Sheets[0].PaperSizeCode.Should().Be(119);
        workbook.Sheets[0].PageMargins = WorksheetPageMargins.Wide;

        using var saved = new HSSFWorkbook(new MemoryStream(Save(workbook)));

        saved.GetSheetAt(0).PrintSetup.PaperSize.Should().Be(119);
    }

    [Fact]
    public void SheetWithoutHeaderFooterOptions_IsReadAsExcelReadsIt()
    {
        // Excel 97-2003 had no "align with page margins" option; Excel reads a sheet they saved,
        // or one NPOI made, as not aligned. A sheet FreeX writes says so explicitly.
        using var hssf = new HSSFWorkbook();
        hssf.CreateSheet("Sheet1");

        Load(Write(hssf)).Sheets[0].HeaderFooterAlignWithMargins.Should().BeFalse();
        Load(Save(NewWorkbook(_ => { }))).Sheets[0].HeaderFooterAlignWithMargins.Should().BeTrue();
    }

    private static void SetEverything(Sheet sheet)
    {
        sheet.PageMargins = new WorksheetPageMargins(1.1, 1.2, 1.3, 1.4);
        sheet.HeaderMargin = 0.5;
        sheet.FooterMargin = 0.6;
        sheet.PageOrientation = WorksheetPageOrientation.Landscape;
        sheet.PaperSize = WorksheetPaperSize.A3;
        sheet.PaperSizeCode = PaperSizeCodes.GetCode(WorksheetPaperSize.A3);
        sheet.FitToPage = true;
        sheet.ScaleToFit = new WorksheetScaleToFit(null, 2, null);
        sheet.PageOrder = WorksheetPageOrder.OverThenDown;
        sheet.CenterHorizontallyOnPage = true;
        sheet.CenterVerticallyOnPage = true;
        sheet.PrintGridlines = true;
        sheet.PrintHeadings = true;
        sheet.PrintBlackAndWhite = true;
        sheet.PrintDraftQuality = true;
        sheet.FirstPageNumber = 5;
        sheet.PrintQualityDpi = 300;
        sheet.PrintComments = WorksheetPrintComments.AsDisplayed;
        sheet.PageHeader = new("Left &[Date]", "Page &[Page]", "");
        sheet.PageFooter = new("", "Отчёт", "");
        sheet.DifferentFirstPageHeaderFooter = true;
        sheet.FirstPageHeader = new("", "First", "");
        sheet.DifferentOddEvenHeaderFooter = true;
        sheet.EvenPageFooter = new("", "", "Even");
        sheet.HeaderFooterAlignWithMargins = false;
    }

    private static void ShouldHaveEverything(Sheet sheet)
    {
        sheet.PageMargins.Should().Be(new WorksheetPageMargins(1.1, 1.2, 1.3, 1.4));
        (sheet.HeaderMargin, sheet.FooterMargin).Should().Be((0.5, 0.6));
        sheet.PageOrientation.Should().Be(WorksheetPageOrientation.Landscape);
        sheet.PaperSize.Should().Be(WorksheetPaperSize.A3);
        sheet.FitToPage.Should().BeTrue();
        sheet.ScaleToFit.Should().Be(new WorksheetScaleToFit(null, 2, null));
        sheet.PageOrder.Should().Be(WorksheetPageOrder.OverThenDown);
        (sheet.CenterHorizontallyOnPage, sheet.CenterVerticallyOnPage).Should().Be((true, true));
        (sheet.PrintGridlines, sheet.PrintHeadings).Should().Be((true, true));
        (sheet.PrintBlackAndWhite, sheet.PrintDraftQuality).Should().Be((true, true));
        sheet.FirstPageNumber.Should().Be(5);
        sheet.PrintQualityDpi.Should().Be(300);
        sheet.PrintComments.Should().Be(WorksheetPrintComments.AsDisplayed);
        sheet.PageHeader.Should().Be(new WorksheetHeaderFooter("Left &[Date]", "Page &[Page]", ""));
        sheet.PageFooter.Should().Be(new WorksheetHeaderFooter("", "Отчёт", ""));
        sheet.DifferentFirstPageHeaderFooter.Should().BeTrue();
        sheet.FirstPageHeader.Should().Be(new WorksheetHeaderFooter("", "First", ""));
        sheet.DifferentOddEvenHeaderFooter.Should().BeTrue();
        sheet.EvenPageFooter.Should().Be(new WorksheetHeaderFooter("", "", "Even"));
        sheet.HeaderFooterScaleWithDocument.Should().BeTrue();
        sheet.HeaderFooterAlignWithMargins.Should().BeFalse();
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
