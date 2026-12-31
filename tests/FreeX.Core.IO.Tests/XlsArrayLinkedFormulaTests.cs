using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Array formulas (Ctrl+Shift+Enter) saved to .xls that use a linked workbook. One using a name in
/// it ({=SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))}) was written as an ordinary formula, which
/// Excel works out for its own row only, with no warning. A range in it ({=SUM([1]Sheet1!$A$1:$A$3*2)})
/// was saved as its value, and so was an ordinary formula using one, when the link came from the
/// .xls itself. Each is now written as the array it is; one that still cannot be written keeps its
/// values, with a warning, and never becomes an ordinary formula.
/// </summary>
public sealed class XlsArrayLinkedFormulaTests
{
    [Theory]
    [InlineData("SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))", 1u)]
    [InlineData("1+SUM([1]!Total*2)", 1u)]
    [InlineData("'[1]Totals'!Local*2", 3u)]
    [InlineData("SUM('[C:\\Data\\Src.xlsx]Sheet1'!$A$1:$A$3*2)", 1u)]
    [InlineData("'[C:\\Data\\Src.xlsx]Sheet1'!$A$1:$A$3*2", 3u)]
    [InlineData("SUM(FOOBAR(B1:B3))", 1u)]
    [InlineData("FOOBAR(B1:B3)", 3u)]
    public void AnArrayUsingALinkedWorkbook_StaysAnArray(string formula, uint rows)
    {
        var loaded = Load(WithLinkedNames());
        SetArray(loaded.Sheets[0], formula, rows);

        var (saved, warnings) = Save(loaded);
        var cell = saved.Sheets[0].GetCell(5, 4)!;

        warnings.Should().BeEmpty();
        cell.FormulaText.Should().Be(formula);
        cell.LegacyArrayRows.Should().Be(rows);
        cell.LegacyArrayCols.Should().Be(1u);
    }

    // The same arrays in a workbook opened from .xlsx, whose links the .xls save adds. A range in
    // the linked workbook is written; a name in it is not yet (the save adds no EXTERNNAME for an
    // .xlsx link), so that array keeps its value with a warning, as an ordinary formula does.
    [Theory]
    [InlineData("SUM([1]Sheet1!$A$1:$A$3*2)", 1u, true)]
    [InlineData("[1]Sheet1!$A$1:$A$3*2", 3u, true)]
    [InlineData("SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))", 1u, false)]
    [InlineData("1+SUM([1]!Total*2)", 1u, false)]
    public void AnArrayUsingALinkedWorkbook_FromAnXlsx(string formula, uint rows, bool written)
    {
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(Load(WithLinkedNames()), xlsx);
        var loaded = new XlsxFileAdapter().Load(new MemoryStream(xlsx.ToArray()));
        var sheet = loaded.Sheets[0];
        for (uint row = 1; row <= 3; row++)
            sheet.ClearCell(row, 1);
        SetArray(sheet, formula, rows);

        var (saved, warnings) = Save(loaded);
        var cell = saved.Sheets[0].GetCell(5, 4)!;

        if (written)
        {
            warnings.Should().BeEmpty();
            cell.LegacyArrayRows.Should().Be(rows);
        }
        else
        {
            warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
            cell.HasFormula.Should().BeFalse();
            saved.Sheets[0].GetValue(5, 4).Should().Be(new NumberValue(7));
        }
    }

    // [1]Sheet1 in a formula entered since the .xls was opened names the link read from it.
    [Fact]
    public void AnOrdinaryFormulaUsingALinkReadFromTheXls_IsKept()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), new Cell { FormulaText = "SUM([1]Sheet1!$A$1:$A$3)", Value = new NumberValue(9) });

        var (saved, warnings) = Save(loaded);

        warnings.Should().BeEmpty();
        saved.Sheets[0].GetCell(5, 4)!.FormulaText.Should().Be("SUM('[C:\\Data\\Src.xlsx]Sheet1'!$A$1:$A$3)");
    }

    // The linked names take the classes a range in their place takes in an array, as Excel writes
    // {=SUM(IF(B1:B3>1,B1:B3))}: an array in IF's test, a reference as the value IF returns.
    [Fact]
    public void ALinkedNameInAnArray_HasTheClassOfAnArray()
    {
        var loaded = Load(WithLinkedNames());
        SetArray(loaded.Sheets[0], "SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))", 1);

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(loaded, stream);
        using var hssf = new HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var tokens = ArrayTokens((HSSFCell)hssf.GetSheetAt(0).GetRow(4).GetCell(3));

        tokens.OfType<NameXPtg>().Select(token => token.PtgClass).Should().Equal(Ptg.CLASS_ARRAY, Ptg.CLASS_REF);
        tokens.OfType<Ref3DPtg>().Should().BeEmpty();
    }

    // IF jumps over its true branch by its length in bytes. The cell that stood in for a linked name
    // was 2 bytes shorter than the name, so the jump fell short and Excel showed #N/A (or refused an
    // array). The jump must cover the branch as written, as it does for a formula without one.
    [Theory]
    [InlineData("IF(SUM('[1]Totals'!Local)>1,SUM('[1]Totals'!Local),0)", false)]
    [InlineData("SUM(IF('[1]Totals'!Local>1,'[1]Totals'!Local))", true)]
    [InlineData("IF(SUM(B1:B3)>1,SUM(B1:B3),0)", false)]
    public void IfJumpsOverALinkedName(string formula, bool array)
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        if (array)
            SetArray(sheet, formula, 1);
        else
            sheet.SetCell(new CellAddress(sheet.Id, 5, 4), new Cell { FormulaText = formula, Value = new NumberValue(1) });

        using var stream = new MemoryStream();
        new LegacyXlsFileAdapter().Save(loaded, stream);
        using var hssf = new HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var cell = (HSSFCell)hssf.GetSheetAt(0).GetRow(4).GetCell(3);
        var tokens = array ? ArrayTokens(cell) : ((FormulaRecordAggregate)cell.CellValueRecord).FormulaTokens;

        var ifIndex = Array.FindIndex(tokens, token => token is AttrPtg { IsOptimizedIf: true });
        var skipIndex = Array.FindIndex(tokens, ifIndex + 1, token => token is AttrPtg { IsSkip: true });
        var branch = tokens[(ifIndex + 1)..(skipIndex + 1)].Sum(token => token.Size);
        ((AttrPtg)tokens[ifIndex]).Data.Should().Be((short)branch);
    }

    // A linked name the parser reads as one end of a range cannot be put back; the formula keeps
    // its value, with a warning, instead of naming the cell that stood in for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkedNameThatCannotBePutBack_KeepsItsValueWithAWarning(bool array)
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        if (array)
            SetArray(sheet, "SUM([1]!Total:$B$2)", 1);
        else
            sheet.SetCell(new CellAddress(sheet.Id, 5, 4), new Cell { FormulaText = "SUM([1]!Total:$B$2)", Value = new NumberValue(7) });

        var (saved, warnings) = Save(loaded);

        warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
        saved.Sheets[0].GetCell(5, 4)!.HasFormula.Should().BeFalse();
        saved.Sheets[0].GetValue(5, 4).Should().Be(new NumberValue(7));
    }

    // An array that cannot be written keeps the values it shows, with a warning: as an ordinary
    // formula Excel would work it out for its own row only.
    [Fact]
    public void AnArrayThatCannotBeWritten_KeepsItsValuesWithAWarning()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        SetArray(sheet, "SUM(B1:B3*2)", 1);
        sheet.GetCell(5, 4)!.FormulaText = "SUM(B1#*2)";
        var anchor = sheet.GetCell(5, 4)!;
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        anchor.LegacyArrayRows = 1;
        anchor.LegacyArrayCols = 1;
        anchor.Value = new NumberValue(12);

        var (saved, warnings) = Save(workbook);

        warnings.Should().ContainSingle(warning => warning.StartsWith("[formulas]", StringComparison.Ordinal));
        saved.Sheets[0].GetCell(5, 4)!.HasFormula.Should().BeFalse();
        saved.Sheets[0].GetValue(5, 4).Should().Be(new NumberValue(12));
    }

    private static void SetArray(Sheet sheet, string formula, uint rows)
    {
        var anchor = Cell.FromFormula("=" + formula);
        anchor.Value = new NumberValue(7);
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        anchor.LegacyArrayRows = rows;
        anchor.LegacyArrayCols = 1;
        sheet.SetCell(new CellAddress(sheet.Id, 5, 4), anchor);
    }

    private static Ptg[] ArrayTokens(HSSFCell cell)
    {
        var formula = (FormulaRecordAggregate)cell.CellValueRecord;
        var shared = typeof(FormulaRecordAggregate).GetField("_sharedValueManager", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(formula)!;
        var array = (ArrayRecord)shared.GetType().GetMethod("GetArrayRecord")!.Invoke(shared, [formula.FormulaRecord.Row, formula.FormulaRecord.Column])!;
        return array.FormulaTokens;
    }

    private static (Workbook Saved, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, stream);
        return (Load(stream.ToArray()), result.Warnings);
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
