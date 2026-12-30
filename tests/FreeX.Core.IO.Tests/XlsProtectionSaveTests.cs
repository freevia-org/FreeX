using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Workbook and sheet protection set, changed or removed in FreeX reach the saved .xls. An opened
/// file used to keep its source protection records whatever FreeX's model said.
/// </summary>
public sealed class XlsProtectionSaveTests
{
    private static readonly string FirstHash = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("first");
    private static readonly string SecondHash = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("second");

    [Fact]
    public void UnprotectedWorkbookAndSheet_AreSavedUnprotected()
    {
        var workbook = Load(ProtectedFile());
        workbook.IsStructureProtected.Should().BeTrue();
        workbook.Sheets[0].IsProtected.Should().BeTrue();

        workbook.IsStructureProtected = false;
        workbook.StructureProtectionPassword = null;
        workbook.Sheets[0].IsProtected = false;
        workbook.Sheets[0].ProtectionPassword = null;
        var reloaded = Load(Save(workbook));

        reloaded.IsStructureProtected.Should().BeFalse();
        reloaded.StructureProtectionPassword.Should().BeNull();
        reloaded.Sheets[0].IsProtected.Should().BeFalse();
        reloaded.Sheets[0].ProtectionPassword.Should().BeNull();
    }

    [Fact]
    public void RemovingTheStructurePassword_SavesTheFileUnencrypted()
    {
        // Excel encrypts a file with a structure password, and FreeX writes it so (see
        // XlsProtectedStructureTests); without the password the file is plain again.
        var workbook = Load(ProtectedFile());
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new NumberValue(1));
        Encrypted(Save(workbook)).Should().BeTrue();

        workbook.IsStructureProtected = false;
        workbook.StructureProtectionPassword = null;
        var saved = Save(workbook);

        Encrypted(saved).Should().BeFalse();
        Load(saved).IsStructureProtected.Should().BeFalse();
    }

    [Fact]
    public void ChangedPasswords_AreSaved()
    {
        var workbook = Load(ProtectedFile());
        workbook.StructureProtectionPassword = SecondHash;
        workbook.Sheets[0].ProtectionPassword = SecondHash;
        var reloaded = Load(Save(workbook));

        reloaded.IsStructureProtected.Should().BeTrue();
        reloaded.StructureProtectionPassword.Should().Be(SecondHash);
        reloaded.Sheets[0].IsProtected.Should().BeTrue();
        reloaded.Sheets[0].ProtectionPassword.Should().Be(SecondHash);
    }

    [Fact]
    public void ProtectionAddedInFreeX_IsSaved()
    {
        var workbook = Load(PlainFile());
        workbook.IsStructureProtected = true;
        workbook.StructureProtectionPassword = FirstHash;
        var sheet = workbook.Sheets[0];
        sheet.IsProtected = true;
        sheet.ProtectionPassword = FirstHash;
        sheet.ProtectionPermissions.Clear();
        sheet.ProtectionPermissions.Add(SheetProtectionPermission.EditObjects);
        var reloaded = Load(Save(workbook));

        reloaded.IsStructureProtected.Should().BeTrue();
        reloaded.StructureProtectionPassword.Should().Be(FirstHash);
        reloaded.Sheets[0].IsProtected.Should().BeTrue();
        reloaded.Sheets[0].ProtectionPassword.Should().Be(FirstHash);
        reloaded.Sheets[0].ProtectionPermissions.Should().Contain(SheetProtectionPermission.EditObjects)
            .And.NotContain(SheetProtectionPermission.EditScenarios);
    }

    [Fact]
    public void UnchangedProtection_KeepsItsRecords()
    {
        var source = ProtectedFile();
        var workbook = Load(source);
        workbook.Sheets[0].SetCell(new CellAddress(workbook.Sheets[0].Id, 5, 1), new NumberValue(1));
        var reloaded = Load(Save(workbook));

        reloaded.IsStructureProtected.Should().BeTrue();
        reloaded.StructureProtectionPassword.Should().Be(FirstHash);
        reloaded.Sheets[0].IsProtected.Should().BeTrue();
        reloaded.Sheets[0].ProtectionPassword.Should().Be(FirstHash);
    }

    private static byte[] ProtectedFile()
    {
        var hssf = new HSSFWorkbook();
        var sheet = (HSSFSheet)hssf.CreateSheet("Sheet1");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        sheet.ProtectSheet("first");
        ((NPOI.HSSF.Record.ProtectRecord)hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.ProtectRecord.sid)).Protect = true;
        ((NPOI.HSSF.Record.PasswordRecord)hssf.Workbook.FindFirstRecordBySid(NPOI.HSSF.Record.PasswordRecord.sid)).Password =
            int.Parse(FirstHash, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return Write(hssf);
    }

    private static byte[] PlainFile()
    {
        var hssf = new HSSFWorkbook();
        hssf.CreateSheet("Sheet1").CreateRow(0).CreateCell(0).SetCellValue(1);
        return Write(hssf);
    }

    private static byte[] Write(HSSFWorkbook hssf)
    {
        using var stream = new MemoryStream();
        hssf.Write(stream);
        return stream.ToArray();
    }

    // FILEPASS (0x2F) follows BOF in an encrypted workbook stream.
    private static bool Encrypted(byte[] file)
    {
        using var stream = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(file)).CreateDocumentInputStream("Workbook");
        var header = new byte[4];
        stream.ReadExactly(header);
        stream.Skip(header[2] | header[3] << 8);
        stream.ReadExactly(header);
        return (header[0] | header[1] << 8) == 0x2F;
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }
}
