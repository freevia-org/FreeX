using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Tables saved to .xlsb (BIFF12 table parts) and the formulas that refer to them (PtgList tokens)
/// must come back exactly as the same workbook does through .xlsx.
/// </summary>
public sealed class XlsbTableRoundTripTests
{
    [Fact]
    public void SaveThenOpen_KeepsTableLikeXlsx()
    {
        var viaXlsx = RoundTripXlsx(BuildWorkbook());
        var viaXlsb = RoundTripXlsb(BuildWorkbook(), out var saveWarnings, out var loadWarnings);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        var table = viaXlsb.Sheets[0].StructuredTables.Should().ContainSingle().Subject;
        table.DisplayName.Should().Be("Sales");
        table.Columns.Select(c => c.Name).Should().Equal("Item", "Price", "Qty", "Total");
        table.Columns[3].CalculatedColumnFormula.Should().Be("Sales[[#This Row],[Price]]*Sales[[#This Row],[Qty]]");
        table.Columns[3].TotalsRowFunction.Should().Be("sum");
        table.StyleName.Should().Be("TableStyleMedium2");
        CanonicalTableXml(viaXlsb).Should().Be(CanonicalTableXml(viaXlsx));
    }

    [Fact]
    public void SaveThenOpen_KeepsStructuredReferencesInFormulas()
    {
        var reloaded = RoundTripXlsb(BuildWorkbook(), out _, out _);
        var sheet = reloaded.Sheets[0];
        var summary = reloaded.Sheets[1];

        sheet.GetCell(3, 4)!.FormulaText.Should().Be("Sales[[#This Row],[Price]]*Sales[[#This Row],[Qty]]");
        summary.GetCell(1, 1)!.FormulaText.Should().Be("SUM(Sales[Total])");
        summary.GetCell(2, 1)!.FormulaText.Should().Be("ROWS(Sales[#All])");
        summary.GetCell(3, 1)!.FormulaText.Should().Be("Sales[[#Headers],[Price]]");
        summary.GetCell(4, 1)!.FormulaText.Should().Be("SUM(Sales[[Price]:[Qty]])");
        summary.GetCell(5, 1)!.FormulaText.Should().Be("Sales[[#Totals],[Total]]");
        summary.GetCell(6, 1)!.FormulaText.Should().Be("COUNTA(Sales[[#Headers],[#Data],[Item]])");
    }

    [Fact]
    public void Save_WritesBinaryTablePartAndListTokens()
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(BuildWorkbook(), stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));

        var tablePart = zip.Entries.Single(e => e.FullName.StartsWith("xl/tables/", StringComparison.Ordinal) && !e.FullName.Contains("_rels", StringComparison.Ordinal));
        tablePart.FullName.Should().EndWith(".bin");
        ReadText(zip, "[Content_Types].xml").Should().Contain($"PartName=\"/{tablePart.FullName}\" ContentType=\"application/vnd.ms-excel.table\"");
        var records = XlsbRecordReader.ReadAll(ReadBytes(zip, tablePart.FullName)).Select(r => r.Type).ToList();
        records.First().Should().Be(XlsbRecordType.BeginList);
        records.Last().Should().Be(XlsbRecordType.EndList);
        records.Count(t => t == XlsbRecordType.BeginListCol).Should().Be(4);
        records.Should().Contain([XlsbRecordType.ListCCFmla, XlsbRecordType.TableStyleClient, XlsbRecordType.BeginAFilter]);

        var sheetRecords = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/worksheets/sheet1.bin")).Select(r => r.Type).ToList();
        sheetRecords.Should().Contain(XlsbRecordType.ListPart);
    }

    [Fact]
    public void Open_ExcelSavedTable_ReadsTheTable()
    {
        // position.xlsb from LibreOffice's test data: an Excel-saved table "SalesData" on A1:D13.
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "TableAndPivot.xlsb");
        var result = new XlsbFileAdapter().LoadWithWarnings(File.OpenRead(path));

        result.Warnings.Should().NotContain(w => w.StartsWith("[xlsb]: Tables", StringComparison.Ordinal));
        var table = result.Workbook.Sheets.SelectMany(s => s.StructuredTables).Should().ContainSingle().Subject;
        table.DisplayName.Should().Be("SalesData");
        table.Columns.Select(c => c.Name).Should().Equal("Region", "Product", "Sales", "Units");
        table.StyleName.Should().Be("TableStyleMedium9");
        table.ShowRowStripes.Should().BeTrue();
    }

    internal static Workbook BuildWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var summary = workbook.AddSheet("Summary");
        var id = sheet.Id;
        string[] headers = ["Item", "Price", "Qty", "Total"];
        for (uint c = 1; c <= 4; c++)
            sheet.SetCell(new ModelCellAddress(id, 1, c), new TextValue(headers[c - 1]));
        for (uint r = 2; r <= 5; r++)
        {
            sheet.SetCell(new ModelCellAddress(id, r, 1), new TextValue("Item " + r));
            sheet.SetCell(new ModelCellAddress(id, r, 2), new NumberValue(r * 1.5));
            sheet.SetCell(new ModelCellAddress(id, r, 3), new NumberValue(r));
            SetFormula(sheet, r, 4, "Sales[[#This Row],[Price]]*Sales[[#This Row],[Qty]]", new NumberValue(r * 1.5 * r));
        }
        sheet.SetCell(new ModelCellAddress(id, 6, 1), new TextValue("Total"));
        SetFormula(sheet, 6, 4, "SUBTOTAL(109,Sales[Total])", new NumberValue(81));

        var table = new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(new ModelCellAddress(id, 1, 1), new ModelCellAddress(id, 6, 4)),
            HasAutoFilter = true,
            TotalsRowCount = 1,
            TotalsRowShown = true,
            StyleName = "TableStyleMedium2",
            ShowRowStripes = true,
            ShowFirstColumn = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Item", TotalsRowLabel: "Total"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Price"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Qty"));
        table.Columns.Add(new StructuredTableColumnModel(4, "Total", TotalsRowFunction: "sum",
            CalculatedColumnFormula: "Sales[[#This Row],[Price]]*Sales[[#This Row],[Qty]]"));
        sheet.StructuredTables.Add(table);

        var sid = summary.Id;
        SetFormula(summary, 1, 1, "SUM(Sales[Total])", new NumberValue(81));
        SetFormula(summary, 2, 1, "ROWS(Sales[#All])", new NumberValue(6));
        SetFormula(summary, 3, 1, "Sales[[#Headers],[Price]]", new TextValue("Price"));
        SetFormula(summary, 4, 1, "SUM(Sales[[Price]:[Qty]])", new NumberValue(35))
            ;
        SetFormula(summary, 5, 1, "Sales[[#Totals],[Total]]", new NumberValue(81));
        SetFormula(summary, 6, 1, "COUNTA(Sales[[#Headers],[#Data],[Item]])", new NumberValue(5));
        _ = sid;
        return workbook;
    }

    private static void SetFormula(Sheet sheet, uint row, uint column, string formula, ScalarValue value)
    {
        var cell = Cell.FromFormula(formula);
        cell.Value = value;
        sheet.SetCell(new ModelCellAddress(sheet.Id, row, column), cell);
    }

    private static string CanonicalTableXml(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
        var part = zip.Entries.Single(e => e.FullName.StartsWith("xl/tables/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
        return Sorted(XDocument.Parse(ReadText(zip, part.FullName)).Root!);
    }

    private static string Sorted(XElement element) =>
        "<" + element.Name.LocalName + string.Concat(element.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.LocalName).Select(a => $" {a.Name.LocalName}=\"{a.Value}\"")) + ">"
        + (element.HasElements ? string.Concat(element.Elements().Select(Sorted)) : element.Value)
        + "</" + element.Name.LocalName + ">";

    private static Workbook RoundTripXlsx(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return new XlsxFileAdapter().Load(stream);
    }

    private static Workbook RoundTripXlsb(Workbook workbook, out IReadOnlyList<string> saveWarnings, out IReadOnlyList<string> loadWarnings)
    {
        using var stream = new MemoryStream();
        saveWarnings = new XlsbFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        stream.Position = 0;
        var result = new XlsbFileAdapter().LoadWithWarnings(stream);
        loadWarnings = result.Warnings;
        return result.Workbook;
    }

    private static string ReadText(ZipArchive zip, string path)
    {
        using var reader = new StreamReader(zip.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    private static byte[] ReadBytes(ZipArchive zip, string path)
    {
        using var stream = zip.GetEntry(path)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
