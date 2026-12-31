using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Common;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel's Allow Users to Edit Ranges keep their titles, their areas and the users listed for them
/// when FreeX rebuilds them, as it does after a row insert, and a range only those users may edit
/// stays locked in FreeX and in the file.
/// </summary>
public sealed class AllowEditRangeTitleAndUsersTests
{
    private const string Everyone = "O:WDG:WDD:(A;;CC;;;WD)";

    // Excel's binary security descriptor for "Everyone may edit", as it writes it in .xls and .xlsb.
    private static readonly byte[] EveryoneBinary = Convert.FromHexString(
        "01000480300000003C000000000000001400000002001C00010000000000140001000000010100000000000100000000010100000000000100000000010100000000000100000000");

    [Fact]
    public void AnXlsx_KeepsTitlesTwoAreaRangesAndUsers_AfterARowInsert()
    {
        var xlsx = WithProtectedRanges(SaveXlsx(ProtectedWorkbook()),
            """<protectedRange password="83AF" sqref="B2:C4" name="Budget"/>""" +
            """<protectedRange sqref="E2:E3 G5" name="Two areas"/>""" +
            $"""<protectedRange sqref="B10" name="Users only" securityDescriptor="{Everyone}"/>""");
        var workbook = new XlsxFileAdapter().Load(new MemoryStream(xlsx));

        InsertRow(workbook);
        var ranges = ProtectedRanges(SaveXlsx(workbook));

        ranges.Should().Equal(
            "Budget|B3:C5|83AF|",
            "Two areas|E3:E4 G6:G6||",
            $"Users only|B11:B11||{Everyone}");
    }

    [Fact]
    public void AnXls_KeepsTitlesTwoAreaRangesAndUsers_AfterARowInsert()
    {
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        Add(sheet, Range(sheet, 2, 2, 4, 3), "Budget", password: "83AF");
        Add(sheet, Range(sheet, 2, 5, 3, 5), "Two areas");
        Add(sheet, Range(sheet, 5, 7, 5, 7), "Two areas");
        Add(sheet, Range(sheet, 10, 2, 10, 2), "Users only", users: EveryoneBinary);
        var loaded = LoadXls(SaveXls(workbook));

        InsertRow(loaded);
        var saved = SaveXls(loaded);

        using var hssf = new HSSFWorkbook(new MemoryStream(saved));
        var ranges = ((HSSFSheet)hssf.GetSheetAt(0)).Sheet.Records.OfType<FeatRecord>()
            .Select(record => (Protection: (FeatProtection)record.SharedFeature, Cells: string.Join(" ", record.CellRefs.Select(cell => cell.FormatAsString()))))
            .Select(range => $"{range.Protection.GetTitle()}|{range.Cells}|{range.Protection.GetPasswordVerifier() & 0xFFFF:X4}|{range.Protection.GetFSD()}");
        ranges.Should().Equal("Budget|B3:C5|83AF|0", "Two areas|E3:E4 G6|0000|0", "Users only|B11|0000|1");
        var users = LoadXls(saved).Sheets[0];
        users.AllowEditRangeInfo[Range(users, 11, 2, 11, 2)].UsersBinary.Should().Equal(EveryoneBinary);
    }

    [Fact]
    public void ARangeOnlyListedUsersMayEdit_IsLockedInFreeX()
    {
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        Add(sheet, Range(sheet, 1, 1, 1, 1), "Anyone");
        Add(sheet, Range(sheet, 2, 1, 2, 1), "Users only", users: EveryoneBinary);
        Add(sheet, Range(sheet, 3, 1, 3, 1), "Users and password", password: ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("pw"), users: EveryoneBinary);

        CommandGuards.CanEditCell(workbook, sheet, CellAddress.Parse("A1", sheet.Id)).Should().BeTrue();
        CommandGuards.CanEditCell(workbook, sheet, CellAddress.Parse("A2", sheet.Id)).Should().BeFalse();
        CommandGuards.CanEditCell(workbook, sheet, CellAddress.Parse("A3", sheet.Id)).Should().BeFalse();
        CommandGuards.TryUnlockAllowEditRange(sheet, Range(sheet, 3, 1, 3, 1), "pw").Should().BeTrue();
        CommandGuards.CanEditCell(workbook, sheet, CellAddress.Parse("A3", sheet.Id)).Should().BeTrue();
    }

    [Fact]
    public void UsersThatCannotBeWritten_LeaveARangeWithoutAPasswordOut_WithAWarning()
    {
        // Users in a form that cannot be turned into SDDL text: written without them, the range
        // would open to everyone, so it is left out and its cells stay locked.
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        Add(sheet, Range(sheet, 1, 1, 1, 1), "Kept");
        Add(sheet, Range(sheet, 2, 1, 2, 1), "Users only", users: [1, 2, 3]);

        using var stream = new MemoryStream();
        var warnings = new XlsxFileAdapter().SaveWithWarnings(workbook, stream).Warnings;

        ProtectedRanges(stream.ToArray()).Should().Equal("Kept|A1:A1||");
        warnings.Should().Contain(warning => warning.Contains("\"Users only\"") && warning.Contains("left out"));
    }

    [Fact]
    public void UsersThatCannotBeWritten_OnARangeWithAPassword_AreNamedInAWarning()
    {
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        Add(sheet, Range(sheet, 1, 1, 1, 1), "Users and password", password: "83AF", users: [1, 2, 3]);

        using var stream = new MemoryStream();
        var warnings = new XlsxFileAdapter().SaveWithWarnings(workbook, stream).Warnings;

        ProtectedRanges(stream.ToArray()).Should().Equal("Users and password|A1:A1|83AF|");
        warnings.Should().Contain(warning => warning.Contains("\"Users and password\"") && warning.Contains("everyone will need the range's password"));
    }

    [Fact]
    public void ARemovedOrClearedRange_LeavesNoTitleOrUsersForCellsAddedAgain()
    {
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        var cell = Range(sheet, 2, 1, 2, 1);
        Add(sheet, cell, "Users only", users: EveryoneBinary);
        var context = new TestCommandContext(workbook);

        var remove = new RemoveAllowEditRangeCommand(sheet.Id, cell);
        remove.Apply(context).Success.Should().BeTrue();
        sheet.AllowEditRangeInfo.Should().BeEmpty();
        remove.Revert(context);
        sheet.AllowEditRangeInfo[cell].HasUsers.Should().BeTrue();

        var clear = new ClearAllowEditRangesCommand(sheet.Id);
        clear.Apply(context).Success.Should().BeTrue();
        sheet.AllowEditRangeInfo.Should().BeEmpty();
        clear.Revert(context);
        sheet.AllowEditRangeInfo[cell].HasUsers.Should().BeTrue();

        sheet.AllowEditRanges.Remove(cell);
        new AllowEditRangeCommand(sheet.Id, cell).Apply(context).Success.Should().BeTrue();
        sheet.AllowEditRangeInfo.Should().BeEmpty();
        CommandGuards.CanEditCell(workbook, sheet, CellAddress.Parse("A2", sheet.Id)).Should().BeTrue();
    }

    [Fact]
    public void TitlesAndUsers_SurviveTheNativeFormat()
    {
        var workbook = ProtectedWorkbook();
        var sheet = workbook.Sheets[0];
        Add(sheet, Range(sheet, 1, 1, 1, 1), "Sddl", sddl: Everyone);
        Add(sheet, Range(sheet, 2, 1, 2, 1), "Binary", users: EveryoneBinary);
        using var stream = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, stream);

        var loaded = new NativeJsonAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0];

        loaded.AllowEditRangeInfo[Range(loaded, 1, 1, 1, 1)].Should().Match<AllowEditRangeInfo>(info => info.Title == "Sddl" && info.UsersSddl == Everyone);
        loaded.AllowEditRangeInfo[Range(loaded, 2, 1, 2, 1)].UsersBinary.Should().Equal(EveryoneBinary);
    }

    private static Workbook ProtectedWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.IsProtected = true;
        return workbook;
    }

    private static void Add(Sheet sheet, GridRange range, string title, string? password = null, byte[]? users = null, string? sddl = null)
    {
        sheet.AllowEditRanges.Add(range);
        sheet.AllowEditRangeInfo[range] = new AllowEditRangeInfo(title, sddl, users);
        if (password is not null)
            sheet.AllowEditRangePasswords[range] = password;
    }

    private static void InsertRow(Workbook workbook)
    {
        var sheet = workbook.Sheets[0];
        sheet.IsProtected = false;
        new InsertRowsCommand(sheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        sheet.IsProtected = true;
    }

    private static GridRange Range(Sheet sheet, uint firstRow, uint firstColumn, uint lastRow, uint lastColumn) =>
        new(new CellAddress(sheet.Id, firstRow, firstColumn), new CellAddress(sheet.Id, lastRow, lastColumn));

    private static byte[] SaveXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] SaveXls(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook LoadXls(byte[] bytes) => new LegacyXlsFileAdapter().Load(new MemoryStream(bytes));

    // Each range as title|areas|legacy password|users.
    private static List<string> ProtectedRanges(byte[] xlsx)
    {
        using var archive = new ZipArchive(new MemoryStream(xlsx));
        var document = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        return document.Descendants(document.Root!.Name.Namespace + "protectedRange")
            .Select(range => string.Join("|",
                (string?)range.Attribute("name"),
                (string?)range.Attribute("sqref"),
                (string?)range.Attribute("password"),
                (string?)range.Attribute("securityDescriptor")))
            .ToList();
    }

    private static byte[] WithProtectedRanges(byte[] xlsx, string protectedRanges)
    {
        XDocument document;
        using (var input = new ZipArchive(new MemoryStream(xlsx)))
            document = XDocument.Load(input.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var ns = document.Root!.Name.Namespace;
        var ranges = XElement.Parse($"<x xmlns=\"{ns.NamespaceName}\">{protectedRanges}</x>").Elements();
        var element = document.Root.Element(ns + "protectedRanges");
        if (element is null)
        {
            element = new XElement(ns + "protectedRanges");
            document.Root.Element(ns + "sheetProtection")!.AddAfterSelf(element);
        }
        element.ReplaceNodes(ranges);

        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(xlsx)))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var to = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName == "xl/worksheets/sheet1.xml")
                    document.Save(to);
                else
                    entry.Open().CopyTo(to);
            }
        }
        return output.ToArray();
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
