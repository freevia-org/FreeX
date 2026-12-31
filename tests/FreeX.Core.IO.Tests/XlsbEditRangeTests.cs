using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Allow Users to Edit Ranges in an .xlsb: a BrtRangeProtection record for each range, after a
/// BrtRangeProtectionIso with the password's hash when it has a modern one. The reader skipped
/// both, so every .xlsb save dropped all of a sheet's editable ranges, even with no edit, and the
/// people meant to edit those cells were locked out.
/// </summary>
public sealed class XlsbEditRangeTests
{
    [Fact]
    public void EditRanges_AreSavedAndRead_WithTheirPasswords()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new NumberValue(1) });
        var legacy = Range(sheet, 2, 2, 4, 3);
        var modern = Range(sheet, 2, 5, 3, 5);
        var open = Range(sheet, 10, 2, 10, 2);
        sheet.AllowEditRanges.AddRange([legacy, modern, open]);
        sheet.AllowEditRangePasswords[legacy] = ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("pw");
        var hash = ProtectionPasswordHelper.EncodeIso29500Hash("SHA-512", "100000", "c2FsdA==", "aGFzaA==");
        sheet.AllowEditRangePasswords[modern] = hash;
        sheet.IsProtected = true;

        var bytes = Save(workbook);

        // As Excel writes them: the modern hash in BrtRangeProtectionIso (0x02A8), then the range
        // again in BrtRangeProtection (0x0218) with no 16-bit verifier.
        var records = Records(bytes).Where(record => record.Type is 0x0218 or 0x02A8).ToList();
        records.Select(record => record.Type).Should().Equal(0x0218, 0x02A8, 0x0218, 0x0218);
        BitConverter.ToUInt16(records[0].Payload).Should().NotBe(0);
        BitConverter.ToUInt16(records[2].Payload).Should().Be(0);
        BitConverter.ToUInt32(records[1].Payload).Should().Be(100000);

        var loaded = Load(bytes).Sheets[0];
        loaded.AllowEditRanges.Should().Equal(Range(loaded, 2, 2, 4, 3), Range(loaded, 2, 5, 3, 5), Range(loaded, 10, 2, 10, 2));
        loaded.AllowEditRangePasswords[Range(loaded, 2, 2, 4, 3)].Should().Be(ProtectionPasswordHelper.ToVerifiedLegacyPasswordHash("pw"));
        loaded.AllowEditRangePasswords[Range(loaded, 2, 5, 3, 5)].Should().Be(hash);
        loaded.AllowEditRangePasswords.Should().NotContainKey(Range(loaded, 10, 2, 10, 2));
        loaded.IsProtected.Should().BeTrue();
    }

    [Fact]
    public void EditRanges_SurviveASecondSave()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.AllowEditRanges.Add(Range(sheet, 2, 2, 4, 3));
        sheet.IsProtected = true;

        var twice = Load(Save(Load(Save(workbook)))).Sheets[0];

        twice.AllowEditRanges.Should().Equal(Range(twice, 2, 2, 4, 3));
    }

    [Fact]
    public void ListedUsers_AreWrittenToTheXlsb_AsExcelWritesThem()
    {
        if (!OperatingSystem.IsWindows())
            return; // users are converted between SDDL and binary with Windows' own conversion
        // An .xlsx from Excel: B2:C3 only listed users may edit, E2 has a password and listed
        // users, G2 has a password hash that is not base64 and is left out.
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.AllowEditRanges.AddRange([Range(sheet, 2, 2, 3, 3), Range(sheet, 2, 5, 2, 5), Range(sheet, 2, 7, 2, 7)]);
        sheet.IsProtected = true;
        var xlsx = WithProtectedRanges(SaveXlsx(workbook),
            $"""<protectedRange sqref="B2:C3" name="Users only" securityDescriptor="{Everyone}"/>""" +
            """<protectedRange sqref="E2" name="Users and pw" password="83AF" securityDescriptor="O:WDG:WDD:(A;;CC;;;BA)"/>""" +
            """<protectedRange sqref="G2" name="Bad hash" algorithmName="SHA-512" hashValue="not base64!" saltValue="" spinCount="100000"/>""");
        var fromExcel = new XlsxFileAdapter().Load(new MemoryStream(xlsx));

        using var stream = new MemoryStream();
        var warnings = new XlsbFileAdapter().SaveWithWarnings(fromExcel, stream).Warnings;

        var loaded = Load(stream.ToArray()).Sheets[0];
        loaded.AllowEditRanges.Should().Equal(Range(loaded, 2, 2, 3, 3), Range(loaded, 2, 5, 2, 5));
        loaded.AllowEditRangeInfo[Range(loaded, 2, 2, 3, 3)].UsersSddl.Should().Be(Everyone);
        loaded.AllowEditRangeInfo[Range(loaded, 2, 5, 2, 5)].UsersSddl.Should().Be("O:WDG:WDD:(A;;CC;;;BA)");
        loaded.AllowEditRangePasswords[Range(loaded, 2, 5, 2, 5)].Should().Be("83AF");
        warnings.Should().ContainSingle().Which.Should().Contain("\"Bad hash\"").And.Contain("left out");

    }

    [Fact]
    public void ListedUsersInAnXlsb_AreKept_AfterARowInsert()
    {
        if (!OperatingSystem.IsWindows())
            return; // users are converted between SDDL and binary with Windows' own conversion
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsProtected = true;
        // Excel's record for B2:C3 that only Everyone may edit.
        var bytes = WithSheetRecords(Save(workbook), 0x0217,
            (0x0218, RangeRecord(0, 1, 2, 1, 2, "Users only", EveryoneBinary)));
        var opened = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
        var openedSheet = opened.Workbook.Sheets[0];
        opened.Warnings.Should().BeEmpty();
        openedSheet.AllowEditRangeInfo[Range(openedSheet, 2, 2, 3, 3)].UsersSddl.Should().Be(Everyone);
        openedSheet.IsProtected = false;
        new FreeX.Core.Commands.InsertRowsCommand(openedSheet.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(opened.Workbook)).Success.Should().BeTrue();
        openedSheet.IsProtected = true;

        var saved = Save(opened.Workbook);

        var loaded = Load(saved).Sheets[0];
        loaded.AllowEditRanges.Should().Equal(Range(loaded, 3, 2, 4, 3));
        loaded.AllowEditRangeInfo[Range(loaded, 3, 2, 4, 3)].Should().Be(new AllowEditRangeInfo("Users only", Everyone));
        // Windows writes the descriptor's parts in another order than Excel does; it reads the same.
        var written = Records(saved).Single(record => record.Type == 0x0218).Payload;
        var expected = RangeRecord(0, 2, 3, 1, 2, "Users only", EveryoneBinary);
        written[..(expected.Length - EveryoneBinary.Length)].Should().Equal(expected[..(expected.Length - EveryoneBinary.Length)]);
        AllowEditRangeGroups.SddlFromBinary(written[(expected.Length - EveryoneBinary.Length)..]).Should().Be(Everyone);
    }

    private const string Everyone = "O:WDG:WDD:(A;;CC;;;WD)";

    // The security descriptor Excel writes for Everyone.
    private static readonly byte[] EveryoneBinary = Convert.FromHexString(
        "01000480300000003C000000000000001400000002001C00010000000000140001000000010100000000000100000000010100000000000100000000010100000000000100000000");

    [Fact]
    public void ARangeWithListedUsersThatCannotBeRead_IsReadWithoutThem_AndOnlyWithItsPassword()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsProtected = true;
        // Excel's records for B2:C3 that only listed users may edit, and E2 with a password and
        // listed users, each with a security descriptor that is not valid.
        var bytes = WithSheetRecords(Save(workbook), 0x0217,
            (0x0218, RangeRecord(0, 1, 2, 1, 2, "Users only", [1, 0, 4, 0x80])),
            (0x0218, RangeRecord(0x83AF, 1, 1, 4, 4, "Users and pw", [1, 0, 4, 0x80])));

        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(bytes));

        var loaded = result.Workbook.Sheets[0];
        loaded.AllowEditRanges.Should().Equal(Range(loaded, 2, 5, 2, 5));
        loaded.AllowEditRangePasswords.Should().ContainKey(Range(loaded, 2, 5, 2, 5));
        result.Warnings.Should().Contain(warning => warning.Contains("\"Users only\"") && warning.Contains("left out"));
        result.Warnings.Should().Contain(warning => warning.Contains("\"Users and pw\"") && warning.Contains("could not be read; everyone now needs the range's password"));
    }

    private static GridRange Range(Sheet sheet, uint firstRow, uint firstColumn, uint lastRow, uint lastColumn) =>
        new(new CellAddress(sheet.Id, firstRow, firstColumn), new CellAddress(sheet.Id, lastRow, lastColumn));

    // The records of the first sheet's part, in file order.
    private static List<(int Type, byte[] Payload)> Records(byte[] file)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(file));
        using var stream = new MemoryStream();
        archive.GetEntry("xl/worksheets/sheet1.bin")!.Open().CopyTo(stream);
        var bytes = stream.ToArray();
        var records = new List<(int, byte[])>();
        var position = 0;
        int Read(int most)
        {
            int value = 0, shift = 0;
            for (var index = 0; index < most; index++)
            {
                var b = bytes[position++];
                value |= (b & 0x7F) << shift;
                shift += 7;
                if (b < 0x80)
                    break;
            }
            return value;
        }

        while (position < bytes.Length)
        {
            var type = Read(2);
            var size = Read(4);
            records.Add((type, bytes[position..(position + size)]));
            position += size;
        }
        return records;
    }

    private static byte[] RangeRecord(int password, int firstRow, int lastRow, int firstColumn, int lastColumn, string title, byte[] securityDescriptor)
    {
        var data = new List<byte>();
        data.AddRange(BitConverter.GetBytes((ushort)password));
        data.AddRange(BitConverter.GetBytes(1));
        foreach (var value in new[] { firstRow, lastRow, firstColumn, lastColumn })
            data.AddRange(BitConverter.GetBytes(value));
        data.AddRange(BitConverter.GetBytes(title.Length));
        data.AddRange(System.Text.Encoding.Unicode.GetBytes(title));
        data.AddRange(BitConverter.GetBytes(securityDescriptor.Length));
        data.AddRange(securityDescriptor);
        return data.ToArray();
    }

    // The file with the records added to the first sheet's part right after the first record of
    // type after.
    private static byte[] WithSheetRecords(byte[] file, int after, params (int Type, byte[] Payload)[] added)
    {
        var records = Records(file);
        var at = records.FindIndex(record => record.Type == after) + 1;
        records.InsertRange(at, added);
        using var part = new MemoryStream();
        foreach (var (type, payload) in records)
        {
            if (type >= 0x80)
            {
                part.WriteByte((byte)((type & 0x7F) | 0x80));
                part.WriteByte((byte)(type >> 7));
            }
            else
            {
                part.WriteByte((byte)type);
            }
            var size = payload.Length;
            do
            {
                var b = size & 0x7F;
                size >>= 7;
                part.WriteByte((byte)(size > 0 ? b | 0x80 : b));
            }
            while (size > 0);
            part.Write(payload);
        }
        return ReplaceEntry(file, "xl/worksheets/sheet1.bin", part.ToArray());
    }

    private static byte[] WithProtectedRanges(byte[] xlsx, string protectedRanges)
    {
        using var input = new System.IO.Compression.ZipArchive(new MemoryStream(xlsx));
        var document = System.Xml.Linq.XDocument.Load(input.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var ns = document.Root!.Name.Namespace;
        var element = document.Root.Element(ns + "protectedRanges")!;
        element.ReplaceNodes(System.Xml.Linq.XElement.Parse($"<x xmlns=\"{ns.NamespaceName}\">{protectedRanges}</x>").Elements());
        using var output = new MemoryStream();
        document.Save(output);
        return ReplaceEntry(xlsx, "xl/worksheets/sheet1.xml", output.ToArray());
    }

    private static byte[] ReplaceEntry(byte[] file, string name, byte[] content)
    {
        using var output = new MemoryStream();
        using (var source = new System.IO.Compression.ZipArchive(new MemoryStream(file)))
        using (var target = new System.IO.Compression.ZipArchive(output, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var to = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName == name)
                    to.Write(content);
                else
                    entry.Open().CopyTo(to);
            }
        }
        return output.ToArray();
    }

    private static byte[] SaveXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new XlsbFileAdapter().Load(new MemoryStream(bytes));
}
