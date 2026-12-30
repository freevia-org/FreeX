using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel stopped asking to open a FreeX .xls read-only even when the file said it should: the
/// palette record NPOI adds was placed right after the workbook's BOF, ahead of FILESHARING.
/// The password to modify was never written either.
/// </summary>
public sealed class XlsFileSharingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyRecommended_IsSaved(bool readOnly)
    {
        var workbook = NewWorkbook();
        workbook.FileSharing = readOnly ? new WorkbookFileSharingModel { ReadOnlyRecommended = true } : null;

        var saved = Save(workbook);

        Load(saved).FileSharing?.ReadOnlyRecommended.Should().Be(readOnly ? true : null);
        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var records = hssf.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();
        var fileSharing = records.FindIndex(record => record is FileSharingRecord);
        if (readOnly)
            fileSharing.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ThePalette_ComesAfterTheStyles()
    {
        var workbook = NewWorkbook();
        workbook.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
        workbook.Sheets[0].TabColor = new CellColor(0x12, 0x34, 0x56);

        using var hssf = new HSSFWorkbook(new MemoryStream(Save(workbook)));
        var records = hssf.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();
        var palette = records.FindIndex(record => record is PaletteRecord);
        var codepage = records.FindIndex(record => record is CodepageRecord);
        var lastStyle = records.FindLastIndex(record => record is StyleRecord);

        palette.Should().BeGreaterThan(codepage);
        palette.Should().BeGreaterThan(lastStyle);
    }

    [Fact]
    public void ReadOnlyRecommended_ChangedOnAnXls_IsSaved()
    {
        var workbook = NewWorkbook();
        workbook.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
        var loaded = Load(Save(workbook));
        loaded.FileSharing = null;

        Load(Save(loaded)).FileSharing?.ReadOnlyRecommended.Should().NotBe(true);
    }

    [Fact]
    public void ThePasswordToModify_IsSavedAndCleared()
    {
        var workbook = NewWorkbook();
        workbook.FileSharing = new WorkbookFileSharingModel { ReservationPassword = "CF6F", UserName = "Tester" };

        var loaded = Load(Save(workbook));

        loaded.FileSharing!.ReservationPassword.Should().Be("CF6F");
        loaded.FileSharing.ReadOnlyRecommended.Should().BeFalse();
        loaded.FileSharing = null;
        Load(Save(loaded)).FileSharing?.ReservationPassword.Should().BeNull();
    }

    [Fact]
    public void APasswordToModifyTheXlsCannotHold_IsReported()
    {
        var workbook = NewWorkbook();
        workbook.FileSharing = new WorkbookFileSharingModel { ReservationPassword = "SHA-512:abc" };

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().Contain(warning => warning.Contains("password to modify", StringComparison.Ordinal));
    }

    private static Workbook NewWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("A");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        return workbook;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
