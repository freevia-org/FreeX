using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Passwords Excel sets on a sheet, a chart sheet or the workbook's structure are stored in an
/// .xlsb as a SHA-512 hash, in BrtSheetProtectionIso (0x02A6), BrtCsProtectionIso (0x02A7) and
/// BrtBookProtectionIso (0x02A5), just before the record with the old 16-bit password, which is 0.
/// FreeX skipped these records: the sheet or workbook was read as protected with no password, so
/// the next save let anyone unprotect it, and a hash read from an .xlsx was dropped with a warning
/// when saved as .xlsb. The payloads below are the ones Excel wrote for the passwords "pw" (sheet)
/// and "bk" (workbook).
/// </summary>
public sealed class XlsbProtectionHashTests
{
    private static readonly byte[] ExcelSheetProtectionIso = Convert.FromHexString(
        "A08601000100000000000000000000000100000000000000000000000000000000000000000000000000000000000000" +
        "010000000000000000000000000000000100000040000000515DD62F3A9AB68F659C32798C8BA01808FCDFD735DD36BC" +
        "8830F7A08CBE90CF922234225E3A28BE1C84A85C8A66A54C0441BD72F85138CB3CE146801852B113100000007B14337F" +
        "7C4DD8390BAFE64A7C7CE99A070000005300480041002D00350031003200");

    private static readonly byte[] ExcelBookProtectionIso = Convert.FromHexString(
        "A0860100000000000100400000000A545E075CF3C83DE6551EE104E70FBE97BD9D20FB01DCD8E692610DA4B33296E90E" +
        "F35EE6CB6B822628BE6EF6172013B7C033E63D64FE3047AAC2F93AADD92E10000000D3777089D2DAFCBCB5F60B5F8022" +
        "8159070000005300480041002D003500310032000000000000000000FFFFFFFF");

    [Fact]
    public void SheetPassword_WrittenByExcel_IsReadAndSavedAgain()
    {
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1").IsProtected = true;
        var file = WithRecord(Save(workbook), "xl/worksheets/sheet1.bin", 0x0217, (0x02A6, ExcelSheetProtectionIso));

        var loaded = Load(file);
        var sheet = loaded.Sheets[0];

        sheet.IsProtected.Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(sheet.ProtectionPassword, "pw").Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(sheet.ProtectionPassword, "nope").Should().BeFalse();

        // Saved again as Excel writes it: the hash before BrtSheetProtection, whose password is 0.
        var records = Records(Save(loaded), "xl/worksheets/sheet1.bin").Where(record => record.Type is 0x02A6 or 0x0217).ToList();
        records.Select(record => record.Type).Should().Equal(0x02A6, 0x0217);
        // The permissions are the file's own (those of BrtSheetProtection); the hash is Excel's.
        records[0].Payload[68..].Should().Equal(ExcelSheetProtectionIso[68..]);
        BitConverter.ToUInt32(records[0].Payload).Should().Be(100000);
        BitConverter.ToUInt16(records[1].Payload).Should().Be(0);
    }

    [Fact]
    public void WorkbookPassword_WrittenByExcel_IsReadAndSavedAgain()
    {
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1");
        workbook.IsStructureProtected = true;
        var file = WithRecord(Save(workbook), "xl/workbook.bin", 0x0216, (0x02A5, ExcelBookProtectionIso));

        var loaded = Load(file);

        loaded.IsStructureProtected.Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.StructureProtectionPassword, "bk").Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.StructureProtectionPassword, "nope").Should().BeFalse();

        var records = Records(Save(loaded), "xl/workbook.bin").Where(record => record.Type is 0x02A5 or 0x0216).ToList();
        records.Select(record => record.Type).Should().Equal(0x02A5, 0x0216);
        records[0].Payload.Should().Equal(ExcelBookProtectionIso);
        BitConverter.ToUInt16(records[1].Payload).Should().Be(0);
    }

    [Fact]
    public void Passwords_FromAnXlsx_AreSavedToXlsbWithoutAWarning()
    {
        // The hashes Excel wrote in the .xlsx it saved with the same passwords.
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1").IsProtected = true;
        workbook.IsStructureProtected = true;
        var xlsx = WithAttributes(SaveXlsx(workbook),
            ("xl/worksheets/sheet1.xml", "sheetProtection", "",
                "exQzf3xN2DkLr+ZKfHzpmg==", "UV3WLzqato9lnDJ5jIugGAj839c13Ta8iDD3oIy+kM+SIjQiXjoovhyEqFyKZqVMBEG9cvhROMs84UaAGFKxEw=="),
            ("xl/workbook.xml", "workbookProtection", "workbook",
                "03dwidLa/Ly19gtfgCKBWQ==", "ClReB1zzyD3mVR7hBOcPvpe9nSD7AdzY5pJhDaSzMpbpDvNe5strgiYovm72FyATt8Az5j1k/jBHqsL5Oq3ZLg=="));
        var fromExcel = new XlsxFileAdapter().Load(new MemoryStream(xlsx));

        using var stream = new MemoryStream();
        var result = new XlsbFileAdapter().SaveWithWarnings(fromExcel, stream);
        var loaded = Load(stream.ToArray());

        result.Warnings.Should().BeEmpty();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.Sheets[0].ProtectionPassword, "pw").Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.Sheets[0].ProtectionPassword, "nope").Should().BeFalse();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.StructureProtectionPassword, "bk").Should().BeTrue();
        ProtectionPasswordHelper.VerifyStoredPassword(loaded.StructureProtectionPassword, "nope").Should().BeFalse();
    }

    [Fact]
    public void ChartSheetPassword_SurvivesWriteAndRead()
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var protection = new XElement(m + "sheetProtection",
            new XAttribute("algorithmName", "SHA-512"),
            new XAttribute("hashValue", "GpAMhE5Kmxe6AdXKRR/5itt2ynWxczLkfiw6c2tahNG/nydBf6F+Rz0LdXStzLvLcJz+Qcru3ixKPVLTb+UtPA=="),
            new XAttribute("saltValue", "XwnMP7UCWDcNb9V0Dan3kQ=="),
            new XAttribute("spinCount", "100000"),
            new XAttribute("content", "1"),
            new XAttribute("objects", "1"));
        var chartsheet = new XDocument(new XElement(m + "chartsheet", new XElement(m + "sheetPr"), protection));
        var warnings = new XlsbWarnings();

        var read = XlsbChartsheetPart.Read(XlsbChartsheetPart.Write(chartsheet, new HashSet<string>(), warnings));

        warnings.Items.Should().BeEmpty();
        var readBack = read.Root!.Element(m + "sheetProtection")!;
        readBack.Attributes().Select(attribute => (attribute.Name.LocalName, attribute.Value))
            .Should().BeEquivalentTo(protection.Attributes().Select(attribute => (attribute.Name.LocalName, attribute.Value)));
    }

    // A damaged hash record (shorter than its layout, or with a length out of range) is left out
    // with a warning: the record after it still protects the sheet or workbook, and the rest of the
    // file is read as usual rather than as values only.
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(70)]
    [InlineData(140)]
    public void SheetPassword_DamagedRecord_KeepsTheProtectionAndWarns(int length)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsProtected = true;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromFormula("1+1"));
        var file = WithRecord(Save(workbook), "xl/worksheets/sheet1.bin", 0x0217, (0x02A6, ExcelSheetProtectionIso[..length]));

        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(file));
        var loaded = result.Workbook.Sheets[0];

        loaded.IsProtected.Should().BeTrue();
        loaded.ProtectionPassword.Should().BeNullOrEmpty();
        loaded.GetCell(new CellAddress(loaded.Id, 1, 2))!.FormulaText.Should().Be("1+1");
        // A warning from the reader also keeps the workbook from being saved back to .xlsb, so it
        // isn't written there without its password.
        result.Warnings.Should().Contain(warning => warning.Contains("protection password of sheet \"Sheet1\" could not be read"));
        result.Warnings.Should().Contain(warning => warning.Contains("cannot be saved back to .xlsb"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(70)]
    [InlineData(100)]
    public void WorkbookPassword_DamagedRecord_KeepsTheProtectionAndWarns(int length)
    {
        var workbook = new Workbook("Book1");
        workbook.AddSheet("Sheet1");
        workbook.IsStructureProtected = true;
        var file = WithRecord(Save(workbook), "xl/workbook.bin", 0x0216, (0x02A5, ExcelBookProtectionIso[..length]));

        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(file));

        result.Workbook.IsStructureProtected.Should().BeTrue();
        result.Workbook.StructureProtectionPassword.Should().BeNullOrEmpty();
        // A warning from the reader also keeps the workbook from being saved back to .xlsb, so it
        // isn't written there without its password.
        result.Warnings.Should().Contain(warning => warning.Contains("workbook protection password could not be read"));
        result.Warnings.Should().Contain(warning => warning.Contains("cannot be saved back to .xlsb"));
    }

    [Fact]
    public void ChartSheetPassword_DamagedRecord_KeepsTheProtectionAndWarns()
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var chartsheet = new XDocument(new XElement(m + "chartsheet", new XElement(m + "sheetPr"),
            new XElement(m + "sheetProtection",
                new XAttribute("algorithmName", "SHA-512"),
                new XAttribute("hashValue", "GpAMhE5Kmxe6AdXKRR/5itt2ynWxczLkfiw6c2tahNG/nydBf6F+Rz0LdXStzLvLcJz+Qcru3ixKPVLTb+UtPA=="),
                new XAttribute("saltValue", "XwnMP7UCWDcNb9V0Dan3kQ=="),
                new XAttribute("spinCount", "100000"),
                new XAttribute("content", "1"))));
        var records = ParseRecords(XlsbChartsheetPart.Write(chartsheet, new HashSet<string>(), new XlsbWarnings()));
        var index = records.FindIndex(record => record.Type == 0x02A7);
        records[index] = (0x02A7, records[index].Payload[..20]);
        var warnings = new XlsbWarnings();

        var read = XlsbChartsheetPart.Read(WriteRecords(records), warnings, "Chart1");

        var protection = read.Root!.Element(m + "sheetProtection")!;
        protection.Attribute("content")!.Value.Should().Be("1");
        protection.Attribute("hashValue").Should().BeNull();
        warnings.Items.Should().ContainSingle().Which.Should().Contain("chart sheet \"Chart1\" could not be read");
    }

    // Adds records to a part, just before the first record of type `before`.
    private static byte[] WithRecord(byte[] file, string part, int before, params (int Type, byte[] Payload)[] added)
    {
        var records = Records(file, part);
        records.InsertRange(records.FindIndex(record => record.Type == before), added);
        return ReplaceEntry(file, part, WriteRecords(records));
    }

    private static byte[] WriteRecords(List<(int Type, byte[] Payload)> records)
    {
        using var content = new MemoryStream();
        foreach (var (type, payload) in records)
        {
            if (type >= 0x80)
            {
                content.WriteByte((byte)((type & 0x7F) | 0x80));
                content.WriteByte((byte)(type >> 7));
            }
            else
            {
                content.WriteByte((byte)type);
            }
            var size = payload.Length;
            do
            {
                var b = size & 0x7F;
                size >>= 7;
                content.WriteByte((byte)(size > 0 ? b | 0x80 : b));
            }
            while (size > 0);
            content.Write(payload);
        }
        return content.ToArray();
    }

    private static List<(int Type, byte[] Payload)> Records(byte[] file, string part)
    {
        using var archive = new ZipArchive(new MemoryStream(file));
        using var stream = new MemoryStream();
        archive.GetEntry(part)!.Open().CopyTo(stream);
        return ParseRecords(stream.ToArray());
    }

    private static List<(int Type, byte[] Payload)> ParseRecords(byte[] bytes)
    {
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

    // Sets a password hash (SHA-512, 100000 spins) on an element of an .xlsx part.
    private static byte[] WithAttributes(byte[] xlsx, params (string Part, string Element, string Prefix, string Salt, string Hash)[] hashes)
    {
        var file = xlsx;
        foreach (var (part, element, prefix, salt, hash) in hashes)
        {
            XDocument document;
            using (var input = new ZipArchive(new MemoryStream(file)))
                document = XDocument.Load(input.GetEntry(part)!.Open());
            var target = document.Root!.Element(document.Root.Name.Namespace + element)!;
            string Name(string suffix) => prefix.Length == 0 ? char.ToLowerInvariant(suffix[0]) + suffix[1..] : prefix + suffix;
            target.SetAttributeValue(Name("AlgorithmName"), "SHA-512");
            target.SetAttributeValue(Name("HashValue"), hash);
            target.SetAttributeValue(Name("SaltValue"), salt);
            target.SetAttributeValue(Name("SpinCount"), "100000");
            using var content = new MemoryStream();
            document.Save(content);
            file = ReplaceEntry(file, part, content.ToArray());
        }
        return file;
    }

    private static byte[] ReplaceEntry(byte[] file, string name, byte[] content)
    {
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(file)))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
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
