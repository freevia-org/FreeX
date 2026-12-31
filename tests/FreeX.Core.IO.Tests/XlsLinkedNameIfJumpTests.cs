using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// IF jumps over its true branch by its length in bytes. A formula using a name in a linked workbook
/// is written through a cell that stands in for the name, and that cell's token was 2 bytes shorter
/// than the name's, so the jump fell short: Excel showed #N/A for every such IF in the file, even
/// after an edit to another cell, since the save writes them all again.
/// </summary>
public sealed class XlsLinkedNameIfJumpTests
{
    [Theory]
    [InlineData("IF(SUM('[1]Totals'!Local)>1,SUM('[1]Totals'!Local),0)")]
    [InlineData("IF([1]!Total>1,[1]!Total,0)")]
    [InlineData("IF(SUM(B1:B3)>1,SUM(B1:B3),0)")]
    public void IfJumpsOverItsTrueBranch(string formula)
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), new Cell { FormulaText = formula, Value = new NumberValue(1) });
        var reopened = Load(Save(loaded));

        // Another cell is edited; the save writes the formula again.
        var edited = reopened.Sheets[0];
        edited.SetCell(new CellAddress(edited.Id, 10, 2), Cell.FromValue(new NumberValue(5)));
        using var hssf = new HSSFWorkbook(new MemoryStream(Save(reopened)));
        var tokens = ((FormulaRecordAggregate)((HSSFCell)hssf.GetSheetAt(0).GetRow(4).GetCell(3)).CellValueRecord).FormulaTokens;

        var ifIndex = Array.FindIndex(tokens, token => token is AttrPtg { IsOptimizedIf: true });
        var skipIndex = Array.FindIndex(tokens, ifIndex + 1, token => token is AttrPtg { IsSkip: true });
        ((AttrPtg)tokens[ifIndex]).Data.Should().Be((short)tokens[(ifIndex + 1)..(skipIndex + 1)].Sum(token => token.Size));
        Load(Save(reopened)).Sheets[0].GetCell(5, 4)!.FormulaText.Should().Be(formula);
    }

    // A linked name the parser reads as one end of a range cannot be put back; the formula keeps
    // its value, with a warning, instead of naming the cell that stood in for it.
    [Fact]
    public void ALinkedNameThatCannotBePutBack_KeepsItsValueWithAWarning()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), new Cell { FormulaText = "SUM([1]!Total:$B$2)", Value = new NumberValue(8) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var saved = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
        saved.GetCell(5, 4)!.HasFormula.Should().BeFalse();
        saved.GetValue(5, 4).Should().Be(new NumberValue(8));
    }

    // An array using a linked name cannot be written as an array here. As an ordinary formula Excel
    // would work it out for its own row only, so it keeps its value, with a warning.
    [Fact]
    public void AnArrayUsingALinkedName_KeepsItsValueWithAWarning()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        var anchor = Cell.FromFormula("=SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))");
        anchor.Value = new NumberValue(14);
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        anchor.LegacyArrayRows = 1;
        anchor.LegacyArrayCols = 1;
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), anchor);

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var saved = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
        saved.GetCell(5, 4)!.HasFormula.Should().BeFalse();
        saved.GetValue(5, 4).Should().Be(new NumberValue(14));
    }

    private static byte[] Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static byte[] WithLinkedNames()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var link = new ExternalLinkModel { TargetUri = @"C:\Data\Src.xlsx", TargetMode = "External" };
        link.SheetNames.Add("Sheet1");
        link.SheetNames.Add("Totals");
        workbook.ExternalLinks.Add(link);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(50) });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(5) });
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new Cell { FormulaText = "[1]Sheet1!$A$1", Value = new NumberValue(42) });
        using var first = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, first);

        using var hssf = new HSSFWorkbook(new MemoryStream(first.ToArray()));
        var records = hssf.Workbook.Records;
        var supBook = Enumerable.Range(0, records.Count).Single(index => records[index] is SupBookRecord { IsExternalReferences: true });
        records.Insert(supBook + 1, ExternalName("Total", 0, [0x1C, 0x17]));
        records.Insert(supBook + 2, ExternalName("Local", 2, [0x3A, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00]));

        var cells = hssf.GetSheetAt(0);
        var linked = ((FormulaRecordAggregate)((HSSFCell)cells.GetRow(2).GetCell(0)).CellValueRecord).FormulaTokens.OfType<Ref3DPtg>().Single().ExternSheetIndex;
        ((FormulaRecordAggregate)((HSSFCell)cells.GetRow(0).GetCell(0)).CellValueRecord).SetParsedExpression([new NameXPtg(linked, 0)]);
        ((FormulaRecordAggregate)((HSSFCell)cells.GetRow(1).GetCell(0)).CellValueRecord).SetParsedExpression([new NameXPtg(linked, 1)]);
        using var second = new MemoryStream();
        hssf.Write(second);
        return second.ToArray();
    }

    // EXTERNNAME: flags, the linked sheet it belongs to (1-based, 0 for the workbook), reserved,
    // the name, and its definition.
    private static ExternalNameRecord ExternalName(string name, ushort sheet, byte[] definition)
    {
        var data = new List<byte>();
        data.AddRange(BitConverter.GetBytes((ushort)0));
        data.AddRange(BitConverter.GetBytes(sheet));
        data.AddRange(BitConverter.GetBytes((ushort)0));
        data.Add((byte)name.Length);
        data.Add(0);
        data.AddRange(System.Text.Encoding.Latin1.GetBytes(name));
        data.AddRange(BitConverter.GetBytes((ushort)definition.Length));
        data.AddRange(definition);

        var record = new List<byte>();
        record.AddRange(BitConverter.GetBytes(ExternalNameRecord.sid));
        record.AddRange(BitConverter.GetBytes((ushort)data.Count));
        record.AddRange(data);
        var input = new RecordInputStream(new MemoryStream([.. record]));
        input.NextRecord();
        return new ExternalNameRecord(input);
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));
}
