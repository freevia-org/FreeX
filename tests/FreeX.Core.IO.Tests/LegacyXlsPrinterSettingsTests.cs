using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A sheet never set up for a printer (fNoPls set in its page setup record) holds leftover paper,
/// orientation, scale, copies and resolution values that Excel ignores; FreeX ignores them too,
/// and keeps them in the file when the page setup is not changed.
/// </summary>
public sealed class LegacyXlsPrinterSettingsTests
{
    [Fact]
    public void LeftoverPrinterValues_AreIgnored_WhenTheSheetHasNoPrinterSettings()
    {
        var sheet = Load(validSettings: true).Sheets[0];
        sheet.FitToPage.Should().NotBe(true);

        sheet.PageOrientation.Should().Be(WorksheetPageOrientation.Portrait);
        sheet.PaperSizeCode.Should().Be(PaperSizeCodes.DefaultCode);
        sheet.ScaleToFit.ScalePercent.Should().Be(100);
        sheet.PrintCopies.Should().BeNull();
        sheet.PrintQualityDpi.Should().BeNull();
    }

    [Fact]
    public void PrinterValues_AreRead_WhenTheSheetHasPrinterSettings()
    {
        var sheet = Load(validSettings: false).Sheets[0];

        sheet.PageOrientation.Should().Be(WorksheetPageOrientation.Landscape);
        sheet.PaperSizeCode.Should().Be(8);
        sheet.ScaleToFit.ScalePercent.Should().Be(290);
        sheet.PrintCopies.Should().Be(3);
        sheet.PrintQualityDpi.Should().Be(600);
    }

    [Fact]
    public void LeftoverPrinterValues_StayInTheFile_OnSave()
    {
        var workbook = Load(validSettings: true);
        using var saved = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, saved);

        var setup = new HSSFWorkbook(new MemoryStream(saved.ToArray())).GetSheetAt(0).PrintSetup;
        setup.ValidSettings.Should().BeTrue();
        setup.Landscape.Should().BeTrue();
        setup.PaperSize.Should().Be(8);
        setup.Scale.Should().Be(290);
    }

    private static Workbook Load(bool validSettings)
    {
        using var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        sheet.FitToPage = false;
        var setup = sheet.PrintSetup;
        setup.Landscape = true;
        setup.PaperSize = 8; // A3
        setup.Scale = 290;
        setup.Copies = 3;
        setup.HResolution = 600;
        setup.VResolution = 600;
        setup.ValidSettings = validSettings; // NPOI's name for fNoPls: the values are not valid
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return new LegacyXlsFileAdapter().Load(new MemoryStream(stream.ToArray()));
    }
}
