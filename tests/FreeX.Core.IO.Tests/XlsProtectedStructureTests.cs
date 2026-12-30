using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel encrypts an .xls whose workbook structure is protected with a password, using its default
/// password, and reads the notes of such a file written plain as garbled text. NPOI reads the
/// encryption but wrote the file plain, so every edited save garbled the workbook's notes in Excel.
/// </summary>
public sealed class XlsProtectedStructureTests
{
    private const int FilePassSid = 0x2F;

    [Fact]
    public void StructureProtectedWithAPassword_IsWrittenEncryptedAsExcelWritesIt()
    {
        var workbook = Load(File(password: "wpw"));
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new NumberValue(1));

        var saved = Save(workbook);

        FirstWorkbookRecords(saved).Should().Contain(FilePassSid);
        Title(saved).Should().Be("My title", "Excel reads the document properties only from their own streams");
        var reloaded = Load(saved);
        reloaded.IsStructureProtected.Should().BeTrue();
        reloaded.Sheets[0].Comments.Single().Value.Should().Be("A plain note");
        reloaded.Sheets[0].GetCell(new CellAddress(reloaded.Sheets[0].Id, 5, 1))!.Value.Should().Be(new NumberValue(1));

        // A file that is encrypted already is saved again the same way.
        reloaded.Sheets[0].SetCell(new CellAddress(reloaded.Sheets[0].Id, 6, 1), new NumberValue(2));
        var again = Save(reloaded);
        FirstWorkbookRecords(again).Should().Contain(FilePassSid);
        Title(again).Should().Be("My title");
        Load(again).Sheets[0].Comments.Single().Value.Should().Be("A plain note");
    }

    [Fact]
    public void StructureProtectedWithoutAPassword_IsWrittenPlain()
    {
        var workbook = Load(File(password: null));
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new NumberValue(1));

        FirstWorkbookRecords(Save(workbook)).Should().NotContain(FilePassSid);
    }

    private static byte[] File(string? password)
    {
        var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        var cell = sheet.CreateRow(0).CreateCell(0);
        cell.SetCellValue(1);
        var drawing = sheet.CreateDrawingPatriarch();
        var comment = drawing.CreateCellComment(new HSSFClientAnchor(0, 0, 0, 0, 1, 0, 3, 3));
        comment.String = new HSSFRichTextString("A plain note");
        cell.CellComment = comment;
        // The workbook structure protected, with the password's hash when there is one.
        ((NPOI.HSSF.Record.ProtectRecord)hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.ProtectRecord.sid)).Protect = true;
        ((NPOI.HSSF.Record.PasswordRecord)hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.PasswordRecord.sid)).Password =
            password is null ? 0 : NPOI.POIFS.Crypt.CryptoFunctions.CreateXorVerifier1(password);
        hssf.CreateInformationProperties();
        hssf.SummaryInformation.Title = "My title";
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    private static string? Title(byte[] file)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream(
            NPOI.HPSF.SummaryInformation.DEFAULT_STREAM_NAME);
        return new NPOI.HPSF.SummaryInformation(new NPOI.HPSF.PropertySet(stream)).Title;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    // The record ids of the workbook stream, up to the first sheet's: FILEPASS comes right after BOF.
    private static List<int> FirstWorkbookRecords(byte[] file)
    {
        using var stream = new POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        var header = new byte[4];
        var sids = new List<int>();
        for (var count = 0; count < 4 && stream.Read(header, 0, 4) == 4; count++)
        {
            sids.Add(header[0] | header[1] << 8);
            stream.Skip(header[2] | header[3] << 8);
        }

        return sids;
    }
}
