using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// What a protected sheet still allows (formatting, inserting, deleting, sorting, filtering,
/// pivot tables, selecting cells) was neither read from nor written to .xls; Excel keeps it in
/// the sheet's protection FEATHEADR. An .xlsx sheet protection without "objects" or "scenarios"
/// was also read as locking them, where Excel leaves them unlocked.
/// </summary>
public sealed class XlsProtectionOptionsTests
{
    private static readonly SheetProtectionPermission[] Allowed =
    [
        SheetProtectionPermission.SelectUnlockedCells,
        SheetProtectionPermission.FormatColumns,
        SheetProtectionPermission.InsertRows,
        SheetProtectionPermission.DeleteColumns,
        SheetProtectionPermission.Sort,
        SheetProtectionPermission.UseAutoFilter,
        SheetProtectionPermission.UsePivotTableReports,
    ];

    [Fact]
    public void ProtectionOptions_AreSaved()
    {
        var workbook = NewWorkbook(Allowed);

        var loaded = Load(Save(workbook));

        loaded.Sheets[0].IsProtected.Should().BeTrue();
        loaded.Sheets[0].ProtectionPermissions.Should().BeEquivalentTo(Allowed);
    }

    [Fact]
    public void ProtectionOptionsChangedOnAnXls_AreSaved()
    {
        var loaded = Load(Save(NewWorkbook(Allowed)));
        loaded.Sheets[0].ProtectionPermissions.Clear();
        loaded.Sheets[0].ProtectionPermissions.AddRange([SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.SelectUnlockedCells, SheetProtectionPermission.FormatCells]);

        var reloaded = Load(Save(loaded));

        reloaded.Sheets[0].ProtectionPermissions.Should().BeEquivalentTo(
            [SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.SelectUnlockedCells, SheetProtectionPermission.FormatCells]);
    }

    [Fact]
    public void AnXlsxSheetProtectionWithoutObjectsOrScenarios_LeavesThemUnlocked()
    {
        var protection = System.Xml.Linq.XElement.Parse("<sheetProtection sheet=\"1\" sort=\"0\"/>");

        var permissions = XlsxSheetProtectionPermissionMapper.Read(protection);

        permissions.Should().Contain([SheetProtectionPermission.EditObjects, SheetProtectionPermission.EditScenarios, SheetProtectionPermission.Sort]);
    }

    [Fact]
    public void AnUnprotectedXlsSheet_ProtectedInFreeX_LocksObjectsAndScenarios()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("A");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        var loaded = Load(Save(workbook));
        loaded.Sheets[0].IsProtected = true;

        var reloaded = Load(Save(loaded));

        reloaded.Sheets[0].ProtectionPermissions.Should().BeEquivalentTo(
            [SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.SelectUnlockedCells]);
    }

    [Fact]
    public void AnXlsxSheetProtectedWithTheDefaultOptions_KeepsScenariosLocked()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("A");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        sheet.IsProtected = true;

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        var reloaded = new XlsxFileAdapter().Load(new MemoryStream(stream.ToArray()));

        reloaded.Sheets[0].ProtectionPermissions.Should().BeEquivalentTo(
            [SheetProtectionPermission.SelectLockedCells, SheetProtectionPermission.SelectUnlockedCells]);
    }

    private static Workbook NewWorkbook(SheetProtectionPermission[] permissions)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("A");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Clear();
        sheet.ProtectionPermissions.AddRange(permissions);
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
