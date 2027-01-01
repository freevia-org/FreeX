using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// One record or cell NPOI cannot read used to make a whole .xls open as values only. Excel opens
/// such files with every formula, so FreeX does too: a chart record NPOI cannot read is kept as
/// raw bytes, and a formula naming a defined name the file does not have shows #REF! there.
/// </summary>
public sealed class LegacyXlsUnreadableRecordTests
{
    private const string ValuesOnlyWarning = "[legacy-binary-fallback]";

    // SHTPROPS two bytes long (NPOI reads three) and CHARTFRTINFO four bytes longer than NPOI
    // reads: the shapes fcffst.xls and fcfest.xls have.
    private static readonly byte[] ShortShtProps = [0x0A, 0x00];
    private static readonly byte[] LongChartFrtInfo = [0x50, 0x08, 0x00, 0x00, 0x0C, 0x0C, 0x00, 0x00, 0xDE, 0xAD, 0xBE, 0xEF];

    [Fact]
    public void Load_ChartRecordsNpoiCannotRead_KeepsTheFormulas()
    {
        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(BuildWithUnreadableChartRecords()));

        result.Warnings.Should().NotContain(warning => warning.StartsWith(ValuesOnlyWarning, StringComparison.Ordinal));
        var sheet = result.Workbook.Sheets[0];
        sheet.GetCell(new ModelCellAddress(sheet.Id, 3, 1))!.FormulaText.Should().Be("SUM(A1:A2)");
    }

    [Fact]
    public void Save_ChartRecordsNpoiCannotRead_AreWrittenAsTheFileHadThem()
    {
        var adapter = new LegacyXlsFileAdapter();
        var workbook = adapter.Load(new MemoryStream(BuildWithUnreadableChartRecords()));
        var sheet = workbook.Sheets[0];
        sheet.SetCell(new ModelCellAddress(sheet.Id, 5, 1), new NumberValue(7));

        using var output = new MemoryStream();
        adapter.SaveWithWarnings(workbook, output);

        var records = ReadRecords(output.ToArray());
        records.Should().Contain(record => record.Sid == 0x1044 && record.Data.SequenceEqual(ShortShtProps));
        records.Should().Contain(record => record.Sid == 0x0850 && record.Data.SequenceEqual(LongChartFrtInfo));
        records.Should().NotContain(record => record.Sid >= 0x7F00 && record.Sid < 0x8000,
            "the record numbers used while NPOI reads the file are never written");

        var reloaded = adapter.Load(new MemoryStream(output.ToArray()));
        reloaded.Sheets[0].GetCell(new ModelCellAddress(reloaded.Sheets[0].Id, 3, 1))!.FormulaText.Should().Be("SUM(A1:A2)");
        reloaded.Sheets[0].GetValue(5, 1).Should().Be(new NumberValue(7));
    }

    [Fact]
    public void Load_FormulaNamingAMissingName_ShowsRefErrorAndKeepsTheOtherFormulas()
    {
        var hssf = new HSSFWorkbook();
        var source = hssf.CreateSheet("Data");
        source.CreateRow(0).CreateCell(0).SetCellValue(4);
        var name = hssf.CreateName();
        name.NameName = "Rate";
        name.RefersToFormula = "Data!$A$1";
        source.CreateRow(1).CreateCell(0).SetCellFormula("Rate*2");
        source.CreateRow(2).CreateCell(0).SetCellFormula("A1+1");
        hssf.RemoveName(0);
        using var buffer = new MemoryStream();
        hssf.Write(buffer);

        var result = new LegacyXlsFileAdapter().LoadWithWarnings(new MemoryStream(buffer.ToArray()));

        result.Warnings.Should().NotContain(warning => warning.StartsWith(ValuesOnlyWarning, StringComparison.Ordinal));
        var sheet = result.Workbook.Sheets[0];
        sheet.GetCell(new ModelCellAddress(sheet.Id, 2, 1))!.FormulaText.Should().Be("#REF!*2");
        sheet.GetCell(new ModelCellAddress(sheet.Id, 3, 1))!.FormulaText.Should().Be("A1+1");
    }

    private static byte[] BuildWithUnreadableChartRecords()
    {
        var hssf = new HSSFWorkbook();
        var sheet = hssf.CreateSheet("Data");
        sheet.CreateRow(0).CreateCell(0).SetCellValue(1);
        sheet.CreateRow(1).CreateCell(0).SetCellValue(2);
        sheet.CreateRow(2).CreateCell(0).SetCellFormula("SUM(A1:A2)");
        using var buffer = new MemoryStream();
        hssf.Write(buffer);

        var fileSystem = new POIFSFileSystem(new MemoryStream(buffer.ToArray()));
        var stream = ReadWorkbookStream(fileSystem);

        // A chart substream at the end of the worksheet's, as an embedded chart's follows its OBJ.
        var positions = RecordPositions(stream);
        var sheetEof = positions.Where(position => BitConverter.ToUInt16(stream, position) == 0x000A).ElementAt(1);
        var chart = new List<byte>();
        AddRecord(chart, 0x0809, [0x00, 0x06, 0x20, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00]);
        AddRecord(chart, 0x0850, LongChartFrtInfo);
        AddRecord(chart, 0x1044, ShortShtProps);
        AddRecord(chart, 0x000A, []);
        var patched = stream.Take(sheetEof).Concat(chart).Concat(stream.Skip(sheetEof)).ToArray();

        fileSystem.Root.CreateOrUpdateDocument("Workbook", new MemoryStream(patched));
        using var output = new MemoryStream();
        fileSystem.WriteFileSystem(output);
        return output.ToArray();
    }

    private static void AddRecord(List<byte> records, ushort sid, byte[] data)
    {
        records.AddRange(BitConverter.GetBytes(sid));
        records.AddRange(BitConverter.GetBytes((ushort)data.Length));
        records.AddRange(data);
    }

    private static List<int> RecordPositions(byte[] stream)
    {
        var positions = new List<int>();
        for (var position = 0; position + 4 <= stream.Length; position += 4 + BitConverter.ToUInt16(stream, position + 2))
            positions.Add(position);
        return positions;
    }

    private static List<(int Sid, byte[] Data)> ReadRecords(byte[] file)
    {
        var stream = ReadWorkbookStream(new POIFSFileSystem(new MemoryStream(file)));
        return RecordPositions(stream)
            .Select(position => ((int)BitConverter.ToUInt16(stream, position),
                stream.AsSpan(position + 4, BitConverter.ToUInt16(stream, position + 2)).ToArray()))
            .ToList();
    }

    private static byte[] ReadWorkbookStream(POIFSFileSystem fileSystem)
    {
        using var input = fileSystem.CreateDocumentInputStream("Workbook");
        using var copy = new MemoryStream();
        input.CopyTo(copy);
        return copy.ToArray();
    }
}
