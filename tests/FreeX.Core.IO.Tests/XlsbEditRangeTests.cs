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

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static Workbook Load(byte[] bytes) => new XlsbFileAdapter().Load(new MemoryStream(bytes));
}
