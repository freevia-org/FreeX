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

    [Fact]
    public void APaletteExcelPlaced_StaysWhereItIs()
    {
        // Excel writes PALETTE after the STYLE records and, in files from Excel 2007 and later,
        // writes the STYLEEXT records further on. Such a file keeps its palette in place.
        var workbook = NewWorkbook();
        workbook.Sheets[0].TabColor = new CellColor(0x12, 0x34, 0x56);
        var saved = Save(workbook);
        using (var hssf = new HSSFWorkbook(new MemoryStream(saved)))
        {
            var internalRecords = hssf.Workbook.Records;
            var tail = internalRecords.Cast<NPOI.HSSF.Record.Record>().ToList().FindLastIndex(record => record is not EOFRecord) + 1;
            for (var index = 0; index < 2; index++)
                internalRecords.Insert(tail, new UnknownRecord(0x0892, new byte[20]));
            hssf.SetSheetName(0, "A");
            using var output = new MemoryStream();
            hssf.Write(output);
            saved = output.ToArray();
        }

        var loaded = Load(saved);
        loaded.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
        using var reloaded = new HSSFWorkbook(new MemoryStream(Save(loaded)));
        var records = reloaded.Workbook.Records.Cast<NPOI.HSSF.Record.Record>().ToList();
        var placed = records.FindIndex(record => record is PaletteRecord);

        placed.Should().Be(records.FindLastIndex(record => record is StyleRecord) + 1);
        placed.Should().BeLessThan(records.FindIndex(record => record.Sid == 0x0892));
    }

    [Fact]
    public void AnXlsxPasswordToModifyKeptOnlyAsSha512_IsReported()
    {
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(NewWorkbook(), xlsx);
        var package = WithFileSharing(xlsx.ToArray(),
            "<fileSharing userName=\"u\" algorithmName=\"SHA-512\" hashValue=\"AAAA\" saltValue=\"BBBB\" spinCount=\"100000\"/>");
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(package));

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);

        result.Warnings.Should().Contain(warning => warning.Contains("password to modify", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("edited", true)]
    [InlineData("changed", false)]
    [InlineData("cleared", false)]
    public void AnXlsxPasswordToModifyHash_IsKeptOnlyWhileThePasswordIsUnchanged(string edit, bool kept)
    {
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(NewWorkbook(), xlsx);
        var package = WithFileSharing(xlsx.ToArray(),
            "<fileSharing userName=\"u\" algorithmName=\"SHA-512\" hashValue=\"AAAA\" saltValue=\"BBBB\" spinCount=\"100000\"/>");
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(package));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new Cell { Value = new NumberValue(2) });
        if (edit == "changed")
            workbook.FileSharing!.ReservationPassword = "CF6F";
        if (edit == "cleared")
            workbook.FileSharing!.NativeAttributes.Clear();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(saved.ToArray()));
        var root = System.Xml.Linq.XDocument.Load(archive.GetEntry("xl/workbook.xml")!.Open()).Root!;
        var fileSharing = root.Element(root.Name.Namespace + "fileSharing")!;

        (fileSharing.Attribute("hashValue")?.Value).Should().Be(kept ? "AAAA" : null);
        (fileSharing.Attribute("saltValue")?.Value).Should().Be(kept ? "BBBB" : null);
        fileSharing.Attributes().Select(attribute => attribute.Name).Should().OnlyHaveUniqueItems();
        if (edit == "changed")
            fileSharing.Attribute("reservationPassword")!.Value.Should().Be("CF6F");
    }

    private static byte[] WithFileSharing(byte[] xlsx, string fileSharing)
    {
        using var stream = new MemoryStream();
        stream.Write(xlsx);
        using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("xl/workbook.xml")!;
            string xml;
            using (var reader = new StreamReader(entry.Open()))
                xml = reader.ReadToEnd();
            // fileSharing comes before every other child of workbook except fileVersion.
            var document = System.Xml.Linq.XDocument.Parse(xml);
            var root = document.Root!;
            var element = System.Xml.Linq.XElement.Parse(fileSharing);
            element.Name = root.Name.Namespace + element.Name.LocalName;
            if (root.Element(root.Name.Namespace + "fileVersion") is { } version)
                version.AddAfterSelf(element);
            else
                root.AddFirst(element);
            xml = document.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
            entry.Delete();
            using var writer = new StreamWriter(archive.CreateEntry("xl/workbook.xml").Open());
            writer.Write(xml);
        }

        return stream.ToArray();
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
