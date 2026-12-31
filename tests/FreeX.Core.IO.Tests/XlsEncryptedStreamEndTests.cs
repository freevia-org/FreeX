using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// NPOI reads an encrypted .xls Workbook stream past its end, taking four bytes left over from
/// the previous 1,024-byte block as the next record header. When they read as a BOF, about one
/// encrypted file in 65,536, the file opened as values only and could not be saved back to .xls.
/// </summary>
public sealed class XlsEncryptedStreamEndTests
{
    private static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "EncryptedStaleBofAfterEof.xls");

    [Fact]
    public void AnEncryptedFileWhoseLeftoverBytesLookLikeABof_OpensFully()
    {
        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(File.ReadAllBytes(FixturePath)));

        result.Warnings.Should().BeEmpty();
        result.Workbook.IsStructureProtected.Should().BeTrue();
        result.Workbook.Sheets[0].GetValue(1, 1).Should().Be(new NumberValue(1));
        result.Workbook.Sheets[0].GetValue(5, 1).Should().Be(new NumberValue(43889));
    }

    [Fact]
    public void AnEncryptedFileWhoseLeftoverBytesLookLikeABof_IsSavedAfterAnEdit()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(File.ReadAllBytes(FixturePath)));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(7));

        using var saved = new MemoryStream();
        var save = adapter.SaveWithWarnings(workbook, saved);
        var reloaded = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(saved.ToArray()));

        save.Warnings.Should().BeEmpty();
        reloaded.Warnings.Should().BeEmpty();
        reloaded.Workbook.IsStructureProtected.Should().BeTrue();
        reloaded.Workbook.Sheets[0].GetValue(2, 1).Should().Be(new NumberValue(7));
        reloaded.Workbook.Sheets[0].GetValue(5, 1).Should().Be(new NumberValue(43889));
    }

    [Fact]
    public void AnUnencryptedFile_IsReadAsItIs()
    {
        var hssf = new NPOI.HSSF.UserModel.HSSFWorkbook();
        hssf.CreateSheet("Sheet1").CreateRow(0).CreateCell(0).SetCellValue(1);
        using var stream = new MemoryStream();
        hssf.Write(stream);
        var bytes = stream.ToArray();

        var fileSystem = LegacyXlsFileAdapter.OpenHssfFileSystem(bytes);
        var original = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(bytes));

        ((NPOI.POIFS.FileSystem.DocumentNode)fileSystem.Root.GetEntry("Workbook")).Size
            .Should().Be(((NPOI.POIFS.FileSystem.DocumentNode)original.Root.GetEntry("Workbook")).Size);
    }
}
