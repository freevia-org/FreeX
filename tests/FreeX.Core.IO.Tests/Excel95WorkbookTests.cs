using System.Text.Json.Nodes;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// An Excel 5.0/95 workbook (BIFF5) opens with its formulas, names, formatting, rich text, hidden
/// sheets and notes: FreeX rewrites its records in the Excel 97-2003 layout before reading them.
/// Before, it opened as values only. The fixtures were made in Excel: Excel95Workbook.xls saved as
/// "Microsoft Excel 5.0/95 Workbook", and Excel95Workbook_SavedAs97.xls, the same file opened and
/// saved as "Excel 97-2003 Workbook" by Excel.
/// </summary>
public sealed class Excel95WorkbookTests
{
    [Fact]
    public void AnExcel95Workbook_OpensToTheSameWorkbookAsExcelsOwn97Copy()
    {
        var excel95 = Load("Excel95Workbook.xls");
        var excel97 = Load("Excel95Workbook_SavedAs97.xls");

        excel95.Warnings.Should().ContainSingle().Which.Should().StartWith("[excel-95]:");
        Native(excel95.Workbook).Should().Be(Native(excel97.Workbook));
    }

    [Fact]
    public void AnExcel95Workbook_KeepsItsFormulasNamesAndFormatting()
    {
        var workbook = Load("Excel95Workbook.xls").Workbook;
        var data = workbook.GetSheet("Data")!;

        Formula(data, "E3").Should().Be("'Other Sheet'!A1*2");
        Formula(data, "E4").Should().Be("SUM('Other Sheet':Hidden!A1:B2)");
        Formula(data, "E5").Should().Be("CHOOSE(2,\"a\",\"bb\",\"ccc\")&\"!\"");
        Formula(data, "E6").Should().Be("SUM({1,2;3,4})+INDEX({\"x\",\"y\"},1,2)&\"z\"");
        Formula(data, "E9").Should().Be("Hidden!$B$2+$B$2+B$3+$B4");
        Formula(data, "E10").Should().Be("AVERAGE(Prices)*COUNT(B:B)");
        Formula(data, "D6").Should().Be("SUM(Prices)*Rate+OtherA1");
        workbook.NamedRanges.Keys.Should().Contain(["Prices", "OtherA1"]);
        workbook.GetSheet("Hidden")!.IsHidden.Should().BeTrue();
        data.Comments.Values.Should().ContainSingle().Which.Should().Contain("A note");

        var header = workbook.GetStyle(Cell(data, "A1").StyleId);
        (header.FontName, header.Bold).Should().Be(("Courier New", true));
        workbook.GetStyle(Cell(data, "C2").StyleId).NumberFormat.Should().Be("\"$\"#,##0.00");
        Cell(data, "A11").Value.Should().Be(new TextValue("Müller straße café"));
    }

    [Fact]
    public void WhatTheConversionCannotKeep_IsNamedWhenTheWorkbookOpensAndWhenItIsSaved()
    {
        var result = Load("Excel95Objects.xls");

        result.Warnings.Should().ContainSingle().Which.Should()
            .Contain("embedded charts").And.Contain("chart sheets").And.Contain("AutoFilter")
            .And.Contain("drawing objects, pictures and controls");
        var data = result.Workbook.GetSheet("Data")!;
        Formula(data, "C2").Should().Be("SUM(B2:B6)");

        using var unchanged = new MemoryStream();
        var copy = new LegacyXlsFileAdapter().SaveWithWarnings(result.Workbook, unchanged);
        data.SetCell(new CellAddress(data.Id, 20, 1), new NumberValue(1));
        using var edited = new MemoryStream();
        var written = new LegacyXlsFileAdapter().SaveWithWarnings(result.Workbook, edited);

        foreach (var warnings in new[] { copy.Warnings, written.Warnings })
        {
            warnings.Should().Contain(warning => warning.StartsWith("[excel-95]:", StringComparison.Ordinal) &&
                                                 warning.Contains("saved without: embedded charts", StringComparison.Ordinal));
        }
        Formula(new LegacyXlsFileAdapter().Load(new MemoryStream(edited.ToArray())).GetSheet("Data")!, "C2").Should().Be("SUM(B2:B6)");
    }

    [Fact]
    public void AnExcel95Original_IsNotSavedOver_AndWhatFreeXLeftOutIsNamed()
    {
        var folder = Directory.CreateTempSubdirectory("freex-excel95-");
        try
        {
            var original = Path.Combine(folder.FullName, "Objects.xls");
            File.Copy(Fixture("Excel95Objects.xls"), original);
            var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(File.ReadAllBytes(original)));

            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, original).Should()
                .Contain("\"Objects.xls\" is an Excel 5.0/95 workbook").And.Contain("without what it could not read: embedded charts")
                .And.Contain("chart sheets").And.Contain("Use Save As");

            // Another file, new or in the Excel 97-2003 format, may be written.
            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, Path.Combine(folder.FullName, "Copy.xls")).Should().BeNull();
            var excel97 = Path.Combine(folder.FullName, "Excel97.xls");
            File.Copy(Fixture("Excel95Workbook_SavedAs97.xls"), excel97);
            LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, excel97).Should().BeNull();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnExcel95Original_ThatFreeXReadWhole_IsNotSavedOverEither()
    {
        // Excel 5.0 and 95 cannot open what FreeX writes, and the original is the check on the
        // conversion: three of twelve real 95 files needed fixes FreeX could not have known of.
        var workbook = Load("Excel95Workbook.xls").Workbook;

        LegacyXlsFileAdapter.Excel95OverwriteRefusal(workbook, Fixture("Excel95Workbook.xls")).Should()
            .Contain("Excel 5.0 and 95 cannot open, so it does not save over the original").And.Contain("Use Save As");
    }

    // Three records real Excel 95 files hold and Excel 365 does not write, made here from the 95
    // fixture: rows whose format word holds leftover bytes, a shared formula with a nonzero
    // reserved byte, and STANDARDWIDTH after the cells. As converted, the first crashed Excel,
    // the second made it refuse the file, and the third reset every column to the standard width.
    [Fact]
    public void RecordsOnlyExcel95Writes_AreConvertedAsExcelReadsThem()
    {
        var original = File.ReadAllBytes(Fixture("Excel95Workbook.xls"));
        var patched = WithBookRecords(original, records =>
        {
            for (var i = 0; i < records.Count; i++)
            {
                var (sid, data) = records[i];
                if (sid == 0x0208 && (data[12] & 0x80) == 0)
                    records[i] = (sid, [.. data[..14], 0xE7, 0x43]);
                if (sid == 0x0006 && BitConverter.ToUInt16(data, 2) == 3 && BitConverter.ToUInt16(data, 0) is >= 1 and <= 3)
                {
                    // =B2*C2 down to =B4*C4 as one shared formula over D2:D4.
                    var grbit = (ushort)(BitConverter.ToUInt16(data, 14) | 0x0008);
                    records[i] = (sid, [.. data[..14], .. BitConverter.GetBytes(grbit), .. data[16..20], 5, 0, 0x01, 1, 0, 3, 0]);
                    if (BitConverter.ToUInt16(data, 0) == 1)
                        records.Insert(++i, (0x04BC, [1, 0, 3, 0, 3, 3, 3, 3, 9, 0, 0x4C, 0x00, 0xC0, 0xFE, 0x4C, 0x00, 0xC0, 0xFF, 0x05]));
                }
            }
            var firstSheetEof = records.FindIndex(records.FindIndex(record => record.Sid == 0x000A) + 1, record => record.Sid == 0x000A);
            records.Insert(firstSheetEof, (0x0099, [0x00, 0x08]));
        });

        var converted = BookRecords(Biff5WorkbookConverter.TryConvert(patched)!.File, "Workbook");
        converted.Where(record => record.Sid == 0x04BC).Should().ContainSingle().Which.Data[6].Should().Be(0);
        converted.Where(record => record.Sid == 0x0208 && (record.Data[12] & 0x80) == 0)
            .Should().OnlyContain(record => record.Data[14] == 0 && record.Data[15] == 0);
        var firstSheet = converted.FindIndex(record => record.Sid == 0x0809 && BitConverter.ToUInt16(record.Data, 2) == 0x0010);
        converted.FindIndex(firstSheet, record => record.Sid == 0x0099).Should()
            .BeLessThan(converted.FindIndex(firstSheet, record => record.Sid == 0x007D));

        var workbook = new LegacyXlsFileAdapter().Load(new MemoryStream(patched));
        var data = workbook.GetSheet("Data")!;
        new[] { "D2", "D3", "D4" }.Select(address => Formula(data, address)).Should().Equal("B2*C2", "B3*C3", "B4*C4");
        var before = Load("Excel95Workbook.xls").Workbook.GetSheet("Data")!;
        data.ColumnWidths.Should().Equal(before.ColumnWidths);
    }

    [Fact]
    public void ASharedFormulaTheConversionCannotRead_LeavesItsCellsWithTheirValues()
    {
        // A cell pointing at a shared formula that was left out makes Excel refuse the file.
        var patched = WithBookRecords(File.ReadAllBytes(Fixture("Excel95Workbook.xls")), records =>
        {
            for (var i = 0; i < records.Count; i++)
            {
                var (sid, data) = records[i];
                if (sid == 0x0006 && BitConverter.ToUInt16(data, 2) == 3 && BitConverter.ToUInt16(data, 0) is >= 1 and <= 3)
                {
                    records[i] = (sid, [.. data[..14], .. BitConverter.GetBytes((ushort)(BitConverter.ToUInt16(data, 14) | 0x0008)), .. data[16..20], 5, 0, 0x01, 1, 0, 3, 0]);
                    if (BitConverter.ToUInt16(data, 0) == 1)
                        records.Insert(++i, (0x04BC, [1, 0, 3, 0, 3, 3, 0, 3, 1, 0, 0xFF])); // a token it does not know
                }
            }
        });

        var result = Biff5WorkbookConverter.TryConvert(patched)!;
        result.FormulasAsValues.Should().Be(3);
        BookRecords(result.File, "Workbook").Should().NotContain(record => record.Sid == 0x0006 && BitConverter.ToUInt16(record.Data, 2) == 3 && record.Data[22] == 0x01);
        var data = new LegacyXlsFileAdapter().Load(new MemoryStream(patched)).GetSheet("Data")!;
        new[] { "D2", "D3", "D4" }.Select(address => Cell(data, address).Value)
            .Should().Equal(new NumberValue(3.75), new NumberValue(4), new NumberValue(17.5));
    }

    [Fact]
    public void AnExcel97Workbook_IsNotConverted()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Excel95Workbook_SavedAs97.xls"));

        Biff5WorkbookConverter.TryConvert(bytes).Should().BeNull();
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(4096)]
    [InlineData(9000)]
    public void ACutOffExcel95File_IsRefusedAsDamaged_AsBefore(int length)
    {
        // A cut-off file makes NPOI's container reader throw IndexOutOfRangeException ("Block not
        // found"); the converter must pass it on to the reader that refuses a damaged file.
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Excel95Workbook.xls"))[..length];

        Biff5WorkbookConverter.TryConvert(bytes).Should().BeNull();
        var load = () => new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
        load.Should().Throw<InvalidDataException>();
    }

    private static List<(int Sid, byte[] Data)> BookRecords(byte[] file, string stream)
    {
        var fs = new NPOI.POIFS.FileSystem.POIFSFileSystem(new MemoryStream(file));
        using var input = fs.CreateDocumentInputStream(stream);
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var records = new List<(int Sid, byte[] Data)>();
        for (var at = 0; at + 4 <= bytes.Length;)
        {
            var length = BitConverter.ToUInt16(bytes, at + 2);
            records.Add((BitConverter.ToUInt16(bytes, at), bytes[(at + 4)..(at + 4 + length)]));
            at += 4 + length;
        }
        return records;
    }

    // The 95 file with its records changed, and the sheets' offsets in BOUNDSHEET moved to match.
    private static byte[] WithBookRecords(byte[] file, Action<List<(int Sid, byte[] Data)>> change)
    {
        var records = BookRecords(file, "Book");
        change(records);
        var sheetStarts = new List<int>();
        var offset = 0;
        foreach (var (sid, data) in records)
        {
            if (sid == 0x0809 && offset > 0)
                sheetStarts.Add(offset);
            offset += 4 + data.Length;
        }
        using var stream = new MemoryStream();
        var sheet = 0;
        foreach (var (sid, data) in records)
        {
            var bytes = sid == 0x0085 ? [.. BitConverter.GetBytes(sheetStarts[sheet++]), .. data[4..]] : data;
            stream.Write(BitConverter.GetBytes((ushort)sid));
            stream.Write(BitConverter.GetBytes((ushort)bytes.Length));
            stream.Write(bytes);
        }
        var fs = new NPOI.POIFS.FileSystem.POIFSFileSystem();
        fs.CreateDocument(new MemoryStream(stream.ToArray()), "Book");
        using var output = new MemoryStream();
        fs.WriteFileSystem(output);
        return output.ToArray();
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static XlsxLoadResult Load(string name) =>
        new LegacyXlsFileAdapter().LoadWithWarnings(
            new MemoryStream(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))));

    // The workbook as FreeX's own format has it, less what Excel adds on a save (who last saved it).
    private static string Native(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, stream);
        var json = JsonNode.Parse(stream.ToArray())!.AsObject();
        json.Remove("FileSharing");
        return json.ToJsonString();
    }

    private static Cell Cell(Sheet sheet, string address)
    {
        var at = CellAddress.Parse(address, sheet.Id);
        return sheet.GetCell(at) ?? throw new InvalidOperationException($"No cell at {address}.");
    }

    private static string? Formula(Sheet sheet, string address) => Cell(sheet, address).FormulaText;
}
