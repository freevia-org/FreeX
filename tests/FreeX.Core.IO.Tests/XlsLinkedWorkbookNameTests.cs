using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A formula using a name in a linked workbook (Excel shows ='C:\Data\[Src.xlsx]Data'!Total) read
/// from an .xls showed as the bare name, Total, as if the name were this workbook's own: a
/// recalculation gave #NAME?, and a save turned it into a formula naming nothing. It now shows as
/// .xlsx keeps it, [1]!Total, with the linked workbook's names read from the file, and an .xls
/// saved as .xlsx keeps them so Excel opens it with the values.
/// </summary>
public sealed class XlsLinkedWorkbookNameTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void ANameInALinkedWorkbook_KeepsItsWorkbook()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];

        sheet.GetCell(new CellAddress(sheet.Id, 1, 1))!.FormulaText.Should().Be("[1]!Total");
        sheet.GetCell(new CellAddress(sheet.Id, 2, 1))!.FormulaText.Should().Be("'[1]Totals'!Local");
        sheet.GetValue(1, 1).Should().Be(new NumberValue(50));
        var names = loaded.ExternalLinks.Should().ContainSingle().Subject.DefinedNames;
        names.Select(name => (name.Name, name.SheetId, name.RefersTo)).Should().Equal(
            ("Total", (int?)null, "#REF!"),
            ("Local", 1, "'Totals'!$A$1"));
    }

    [Fact]
    public void AnXlsWithLinkedNames_SavedAsXlsx_KeepsTheNamesAndTheirNumbers()
    {
        var loaded = Load(WithLinkedNames());

        using var stream = new MemoryStream();
        var result = new XlsxFileAdapter().SaveWithWarnings(loaded, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        var externalLink = XDocument.Load(archive.GetEntry("xl/externalLinks/externalLink1.xml")!.Open());
        var worksheet = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());

        result.Warnings.Should().BeEmpty();
        externalLink.Descendants(Main + "definedName")
            .Select(name => (name.Attribute("name")!.Value, name.Attribute("refersTo")?.Value, name.Attribute("sheetId")?.Value))
            .Should().Equal(("Total", "#REF!", null), ("Local", "='Totals'!$A$1", "1"));
        worksheet.Descendants(Main + "f").Select(formula => formula.Value)
            .Should().Equal("[1]!Total", "'[1]Totals'!Local", "'[1]Sheet1'!$A$1");
    }

    [Fact]
    public void AnEditedXls_KeepsTheFormulasUsingLinkedNames()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new Cell { FormulaText = "[1]!Total*2", Value = new NumberValue(100) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var reloaded = Load(stream.ToArray()).Sheets[0];

        result.Warnings.Should().BeEmpty();
        reloaded.GetCell(new CellAddress(reloaded.Id, 1, 1))!.FormulaText.Should().Be("[1]!Total");
        reloaded.GetCell(new CellAddress(reloaded.Id, 2, 1))!.FormulaText.Should().Be("'[1]Totals'!Local");
        reloaded.GetCell(new CellAddress(reloaded.Id, 5, 1))!.FormulaText.Should().Be("[1]!Total*2");
        reloaded.GetValue(5, 1).Should().Be(new NumberValue(100));
    }

    // A workbook name using a linked workbook's name can't be written by NPOI's parser. The name is
    // left out with a warning instead of failing the whole save, and formulas using it keep their values.
    [Fact]
    public void AWorkbookNameUsingALinkedName_IsLeftOutWithAWarning()
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        loaded.NamedFormulas["Total"] = "Data!$A$3*10";
        loaded.NamedFormulas["UsesLinked"] = "[1]!Total";
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new Cell { FormulaText = "UsesLinked+Total", Value = new NumberValue(470) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        var reloaded = Load(stream.ToArray());

        result.Warnings.Should().Contain(warning => warning.Contains("\"UsesLinked\"", StringComparison.Ordinal));
        reloaded.NamedFormulas.Should().Contain("Total", "Data!$A$3*10").And.NotContainKey("UsesLinked");
        reloaded.Sheets[0].GetCell(new CellAddress(reloaded.Sheets[0].Id, 1, 1))!.FormulaText.Should().Be("[1]!Total");
        reloaded.Sheets[0].GetValue(5, 1).Should().Be(new NumberValue(470));
    }

    // Excel reads a name standing alone as a value (0x59) and one a function takes as a range,
    // SUM's or VLOOKUP's, as a reference (0x39); a value there would be cut to one cell.
    [Theory]
    [InlineData("[1]!Total*2", Ptg.CLASS_VALUE)]
    [InlineData("SUM('[1]Totals'!Local)", Ptg.CLASS_REF)]
    [InlineData("VLOOKUP(1,'[1]Totals'!Local,1,FALSE)", Ptg.CLASS_REF)]
    [InlineData("INDEX([1]!Total,1)+'[1]Totals'!Local", Ptg.CLASS_REF)]
    public void ALinkedNameIsWrittenWithTheClassItsPlaceCallsFor(string formula, byte expected)
    {
        var loaded = Load(WithLinkedNames());
        var sheet = loaded.Sheets[0];
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new Cell { FormulaText = formula, Value = new NumberValue(1) });

        using var stream = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(loaded, stream);
        using var saved = new HSSFWorkbook(new MemoryStream(stream.ToArray()));
        var tokens = ((FormulaRecordAggregate)((HSSFCell)saved.GetSheetAt(0).GetRow(4).GetCell(0)).CellValueRecord).FormulaTokens;

        result.Warnings.Should().BeEmpty();
        tokens.OfType<NameXPtg>().First().PtgClass.Should().Be(expected);
        var reloaded = Load(stream.ToArray()).Sheets[0];
        reloaded.GetCell(new CellAddress(reloaded.Id, 5, 1))!.FormulaText.Should().Be(formula);
    }

    // NPOI shows a span of a linked workbook's sheets with the last sheet outside the quotes.
    [Theory]
    [InlineData(@"SUM('[C:\Data\Src.xlsx]Jan':Mar!$A$1)", @"SUM('[C:\Data\Src.xlsx]Jan:Mar'!$A$1)")]
    [InlineData(@"SUM('[C:\Data\Src.xlsx]Jan':'Mar 2'!$A$1:$B$2)", @"SUM('[C:\Data\Src.xlsx]Jan:Mar 2'!$A$1:$B$2)")]
    [InlineData(@"SUM('[O''Brien.xlsx]Jan':Mar!A1)+'[O''Brien.xlsx]Jan'!A1", @"SUM('[O''Brien.xlsx]Jan:Mar'!A1)+'[O''Brien.xlsx]Jan'!A1")]
    [InlineData("SUM(Jan:Mar!A1)", "SUM(Jan:Mar!A1)")]
    public void ASpanOfLinkedSheets_ReadsAsOneReference(string npoi, string expected) =>
        LegacyXlsFileAdapter.WithLinkedSheetSpans(npoi).Should().Be(expected);

    // An .xls FreeX saved with one link, given two EXTERNNAMEs as Excel writes them (Total, which
    // Excel could not cache, and Local, belonging to the linked sheet Totals), and formulas using them.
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
