using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using ModelCellStyle = FreeX.Core.Model.CellStyle;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Saving and opening Excel Binary Workbooks (.xlsb). The package must hold BIFF12 parts with the
/// content types Excel writes, and everything FreeX models must come back after save + open.
/// </summary>
public sealed class XlsbRoundTripTests
{
    [Fact]
    public void Formats_XlsbOpensAndSaves()
    {
        new XlsbFileAdapter().Formats.Should().ContainSingle(format =>
            format.Extension == ".xlsb" && format.CanOpen && format.CanSave && !format.OpensAsTemplate);
    }

    [Fact]
    public void Save_WritesBinaryWorkbookPackage()
    {
        var bytes = Save(BuildWorkbook(), out _);

        using var zip = new ZipArchive(new MemoryStream(bytes));
        var names = zip.Entries.Select(e => e.FullName).ToList();
        names.Should().Contain(["xl/workbook.bin", "xl/styles.bin", "xl/sharedStrings.bin", "xl/worksheets/sheet1.bin", "xl/worksheets/sheet2.bin"]);
        names.Should().NotContain(name => name.StartsWith("xl/worksheets/", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal));
        names.Should().NotContain(["xl/workbook.xml", "xl/styles.xml", "xl/sharedStrings.xml"]);

        var contentTypes = ReadEntry(zip, "[Content_Types].xml");
        contentTypes.Should().Contain("PartName=\"/xl/workbook.bin\" ContentType=\"application/vnd.ms-excel.sheet.binary.macroEnabled.main\"");
        contentTypes.Should().Contain("ContentType=\"application/vnd.ms-excel.worksheet\"");
        contentTypes.Should().Contain("ContentType=\"application/vnd.ms-excel.styles\"");
        contentTypes.Should().Contain("ContentType=\"application/vnd.ms-excel.sharedStrings\"");
        ReadEntry(zip, "_rels/.rels").Should().Contain("Target=\"xl/workbook.bin\"");
        ReadEntry(zip, "xl/_rels/workbook.bin.rels").Should().Contain("worksheets/sheet1.bin");

        // Every BIFF12 part starts with its begin record and parses as a record stream.
        var workbook = XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/workbook.bin")).ToList();
        workbook[0].Type.Should().Be(XlsbRecordType.BeginBook);
        workbook[^1].Type.Should().Be(XlsbRecordType.EndBook);
        XlsbRecordReader.ReadAll(ReadBytes(zip, "xl/worksheets/sheet1.bin")).First().Type.Should().Be(XlsbRecordType.BeginSheet);
    }

    [Fact]
    public void SaveThenOpen_KeepsValuesFormulasAndSheets()
    {
        var reloaded = RoundTrip(BuildWorkbook(), out var saveWarnings, out var loadWarnings);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        reloaded.Sheets.Select(s => s.Name).Should().Equal("Data", "Other Sheet");

        var data = reloaded.Sheets[0];
        data.GetValue(1, 1).Should().Be(new NumberValue(10));
        data.GetValue(2, 1).Should().Be(new NumberValue(2.5));
        data.GetValue(3, 1).Should().Be(new TextValue("hello"));
        data.GetValue(4, 1).Should().Be(new BoolValue(true));
        data.GetValue(5, 1).Should().Be(ErrorValue.DivByZero);
        data.GetValue(6, 1).Should().Be(new NumberValue(123456789.123));
        data.GetValue(7, 1).Should().Be(new NumberValue(-0.01));

        data.GetCell(1, 2)!.FormulaText.Should().Be("SUM(A1:A2)*2");
        data.GetValue(1, 2).Should().Be(new NumberValue(25));
        data.GetCell(2, 2)!.FormulaText.Should().Be("IF(A1>5,\"big\",\"small\")&'Other Sheet'!A1");
        data.GetValue(2, 2).Should().Be(new TextValue("bigx"));
        data.GetCell(3, 2)!.FormulaText.Should().Be("SUM($A$1:A2,Rate)");
        data.GetCell(4, 2)!.FormulaText.Should().Be("XLOOKUP(A1,A1:A3,A1:A3)");
        data.GetCell(5, 2)!.FormulaText.Should().Be("VLOOKUP(\"x\",'Other Sheet'!A:B,2,FALSE)");
        data.GetCell(6, 2)!.FormulaText.Should().Be("IFERROR(1/0,{1,2;3,4})");

        reloaded.Sheets[1].GetValue(1, 1).Should().Be(new TextValue("x"));
    }

    [Fact]
    public void SaveThenOpen_KeepsFormattingLayoutAndNames()
    {
        var reloaded = RoundTrip(BuildWorkbook(), out _, out _);
        var data = reloaded.Sheets[0];

        var style = reloaded.GetStyle(data.GetCell(2, 1)!.StyleId);
        style.Bold.Should().BeTrue();
        style.FontName.Should().Be("Arial");
        style.FontSize.Should().Be(14);
        style.FillColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
        style.NumberFormat.Should().Be("0.00%");

        data.MergedRegions.Should().ContainSingle().Which.ToString().Should().Contain("A8");
        data.ColumnWidths[4].Should().BeApproximately(20, 0.01);
        data.RowHeights[6].Should().BeApproximately(40, 0.01);
        data.HiddenRows.Should().Contain(9u);
        data.FrozenRows.Should().Be(1);
        data.FrozenCols.Should().Be(1);

        reloaded.NamedRanges.Should().ContainKey("Rate");
        data.Comments.Should().ContainKey(new ModelCellAddress(data.Id, 1, 3));
        data.Comments[new ModelCellAddress(data.Id, 1, 3)].Should().Contain("Check this");

        data.DataValidations.Should().ContainSingle();
        var validation = data.DataValidations[0];
        validation.Type.Should().Be(DvType.WholeNumber);
        validation.Operator.Should().Be(DvOperator.Between);
        validation.Formula1.Should().Be("1");
        validation.Formula2.Should().Be("10");
        validation.ErrorTitle.Should().Be("Out of range");
    }

    [Fact]
    public void SaveThenOpenThenSave_IsStable()
    {
        var first = Save(BuildWorkbook(), out _);
        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(first));
        var second = Save(reloaded, out var warnings);
        warnings.Should().BeEmpty();

        var again = new XlsbFileAdapter().Load(new MemoryStream(second));
        again.Sheets[0].GetCell(2, 2)!.FormulaText.Should().Be("IF(A1>5,\"big\",\"small\")&'Other Sheet'!A1");
        again.Sheets[0].GetValue(3, 1).Should().Be(new TextValue("hello"));
    }

    [Fact]
    public void Open_ExcelSavedFile_ReadsFormulasNotJustValues()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Simple.xlsb");
        var result = new XlsbFileAdapter().LoadWithWarnings(File.OpenRead(path));

        result.Warnings.Should().NotContain(w => w.Contains("legacy-binary-fallback", StringComparison.Ordinal));
        var sheet = result.Workbook.Sheets[0];
        result.Workbook.Sheets.Select(s => s.Name).Should().Equal("Sheet1", "Sheet2", "Sheet3");
        sheet.GetValue(1, 1).Should().Be(new NumberValue(1));
        sheet.GetValue(1, 2).Should().Be(new NumberValue(1.02));
        // Excel stores these as a shared formula anchored at A3/B3.
        sheet.GetCell(3, 1)!.FormulaText.Should().Be("A1+A2");
        sheet.GetCell(4, 1)!.FormulaText.Should().Be("A2+A3");
        sheet.GetCell(4, 2)!.FormulaText.Should().Be("B2*2+B3");
        sheet.GetValue(4, 2).Should().Be(new NumberValue(8.16));
        sheet.GetCell(2, 3)!.FormulaText.Should().Be("C1+7");
    }

    [Fact]
    public void Save_ExcelSavedFile_RoundTripsThroughFreeX()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Simple.xlsb");
        var workbook = new XlsbFileAdapter().Load(File.OpenRead(path));

        var bytes = Save(workbook, out _);
        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(bytes));

        reloaded.Sheets[0].GetCell(4, 2)!.FormulaText.Should().Be("B2*2+B3");
        reloaded.Sheets[0].GetValue(3, 3).Should().Be(workbook.Sheets[0].GetValue(3, 3));
    }

    [Fact]
    public void Save_KeepsVbaProjectPart()
    {
        using var xlsm = new MemoryStream();
        using (var archive = new ZipArchive(xlsm, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(archive, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="bin" ContentType="application/vnd.ms-office.vbaProject"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.ms-excel.sheet.macroEnabled.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""");
            Write(archive, "_rels/.rels", """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Write(archive, "xl/workbook.xml", """<?xml version="1.0" encoding="UTF-8"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><workbookPr codeName="ThisWorkbook"/><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Write(archive, "xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.microsoft.com/office/2006/relationships/vbaProject" Target="vbaProject.bin"/></Relationships>""");
            Write(archive, "xl/worksheets/sheet1.xml", """<?xml version="1.0" encoding="UTF-8"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1"><v>7</v></c></row></sheetData></worksheet>""");
            archive.CreateEntry("xl/vbaProject.bin").Open().Write([1, 2, 3, 4]);
        }

        xlsm.Position = 0;
        using var xlsb = new MemoryStream();
        XlsbPackageWriter.Convert(xlsm, xlsb).Should().BeEmpty();

        using var zip = new ZipArchive(new MemoryStream(xlsb.ToArray()));
        ReadBytes(zip, "xl/vbaProject.bin").Should().Equal(1, 2, 3, 4);
        ReadEntry(zip, "xl/_rels/workbook.bin.rels").Should().Contain("vbaProject.bin");
        ReadEntry(zip, "[Content_Types].xml").Should().Contain("Extension=\"bin\" ContentType=\"application/vnd.ms-office.vbaProject\"");
    }

    [Fact]
    public void Save_UnsupportedFormula_IsSavedAsValueWithWarning()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var cell = Cell.FromFormula("SUM(NoSuchTable[Amount])");
        cell.Value = new NumberValue(6);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), cell);

        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(Save(workbook, out var warnings)));

        warnings.Should().Contain(w => w.Contains("saved as their current values", StringComparison.Ordinal));
        reloaded.Sheets[0].GetValue(1, 1).Should().Be(new NumberValue(6));
    }

    [Fact]
    public void SaveThenOpen_TextWithControlCharacters_DoesNotBreakTheOpen()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), new TextValue("tab\there"));
        sheet.SetCell(new ModelCellAddress(sheet.Id, 2, 1), new TextValue("line\nbreak"));

        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(Save(workbook, out _)));

        reloaded.Sheets[0].GetValue(1, 1).Should().Be(new TextValue("tab\there"));
        reloaded.Sheets[0].GetValue(2, 1).Should().Be(new TextValue("line\nbreak"));
    }

    [Fact]
    public void Open_FileWithUnreadParts_WarnsAndRefusesToSaveBackOverIt()
    {
        var bytes = AddPart(Save(BuildWorkbook(), out _), "xl/pivotTables/pivotTable1.bin", "application/vnd.ms-excel.pivotTable");

        var adapter = new XlsbFileAdapter();
        var result = adapter.LoadWithWarnings(new MemoryStream(bytes));

        result.Warnings.Should().Contain(w => w.Contains("PivotTables", StringComparison.Ordinal));
        result.Warnings.Should().Contain(w => w.Contains("cannot be saved back to .xlsb", StringComparison.Ordinal));
        XlsbFileAdapter.HasUnreadSourceContent(result.Workbook).Should().BeTrue();
        result.Workbook.Sheets[0].GetCell(1, 2)!.FormulaText.Should().Be("SUM(A1:A2)*2", "the rest of the file still opens");

        var act = () => adapter.Save(result.Workbook, new MemoryStream());
        act.Should().Throw<NotSupportedException>().WithMessage("*PivotTables*Save As*");

        // A copy in another format is still allowed: the original file is not touched by it.
        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(result.Workbook, xlsx);
        xlsx.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Open_FullyReadFile_CanBeSavedBack()
    {
        var workbook = new XlsbFileAdapter().Load(new MemoryStream(Save(BuildWorkbook(), out _)));

        XlsbFileAdapter.HasUnreadSourceContent(workbook).Should().BeFalse();
        var act = () => new XlsbFileAdapter().Save(workbook, new MemoryStream());
        act.Should().NotThrow();
    }

    [Fact]
    public void Save_ValuesOnlyFallbackWorkbook_IsRefused()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Simple.xlsb");
        var valuesOnly = new LegacyXlsFileAdapter().Load(File.OpenRead(path));

        var act = () => new XlsbFileAdapter().Save(valuesOnly, new MemoryStream());

        act.Should().Throw<NotSupportedException>().WithMessage("*values only*");
    }

    [Fact]
    public void Open_NotAZipPackage_FallsBackToLegacyReader()
    {
        var act = () => new XlsbFileAdapter().Load(new MemoryStream([1, 2, 3, 4, 5, 6, 7, 8]));

        act.Should().Throw<Exception>("garbage is neither BIFF12 nor anything the legacy reader understands");
    }

    private static Workbook BuildWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        var other = workbook.AddSheet("Other Sheet");
        var id = sheet.Id;
        sheet.SetCell(new ModelCellAddress(id, 1, 1), new NumberValue(10));
        sheet.SetCell(new ModelCellAddress(id, 2, 1), new NumberValue(2.5));
        sheet.SetCell(new ModelCellAddress(id, 3, 1), new TextValue("hello"));
        sheet.SetCell(new ModelCellAddress(id, 4, 1), new BoolValue(true));
        sheet.SetCell(new ModelCellAddress(id, 5, 1), ErrorValue.DivByZero);
        sheet.SetCell(new ModelCellAddress(id, 6, 1), new NumberValue(123456789.123));
        sheet.SetCell(new ModelCellAddress(id, 7, 1), new NumberValue(-0.01));
        SetFormula(sheet, 1, 2, "SUM(A1:A2)*2", new NumberValue(25));
        SetFormula(sheet, 2, 2, "IF(A1>5,\"big\",\"small\")&'Other Sheet'!A1", new TextValue("bigx"));
        SetFormula(sheet, 3, 2, "SUM($A$1:A2,Rate)", new NumberValue(13.5));
        SetFormula(sheet, 4, 2, "XLOOKUP(A1,A1:A3,A1:A3)", new NumberValue(10));
        SetFormula(sheet, 5, 2, "VLOOKUP(\"x\",'Other Sheet'!A:B,2,FALSE)", ErrorValue.NA);
        SetFormula(sheet, 6, 2, "IFERROR(1/0,{1,2;3,4})", new NumberValue(1));
        other.SetCell(new ModelCellAddress(other.Id, 1, 1), new TextValue("x"));
        other.SetCell(new ModelCellAddress(other.Id, 1, 4), new NumberValue(1));

        var styleId = workbook.RegisterStyle(new ModelCellStyle
        {
            Bold = true,
            FontName = "Arial",
            FontSize = 14,
            FillPatternStyle = CellFillPatternStyle.Solid,
            FillColor = new CellColor(0x12, 0x34, 0x56),
            NumberFormat = "0.00%",
        });
        sheet.GetCell(2, 1)!.StyleId = styleId;
        sheet.AddMergedRegion(new GridRange(new ModelCellAddress(id, 8, 1), new ModelCellAddress(id, 8, 3)));
        sheet.ColumnWidths[4] = 20;
        sheet.RowHeights[6] = 40;
        sheet.HiddenRows.Add(9);
        sheet.FrozenRows = 1;
        sheet.FrozenCols = 1;
        sheet.Comments[new ModelCellAddress(id, 1, 3)] = "Check this value";
        workbook.DefineNamedRange("Rate", new GridRange(new ModelCellAddress(id, 2, 1), new ModelCellAddress(id, 2, 1)));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(new ModelCellAddress(id, 10, 1), new ModelCellAddress(id, 12, 2)),
            Type = DvType.WholeNumber,
            Operator = DvOperator.Between,
            Formula1 = "1",
            Formula2 = "10",
            ErrorTitle = "Out of range",
        });
        return workbook;
    }

    private static void SetFormula(Sheet sheet, uint row, uint column, string formula, ScalarValue value)
    {
        var cell = Cell.FromFormula(formula);
        cell.Value = value;
        sheet.SetCell(new ModelCellAddress(sheet.Id, row, column), cell);
    }

    private static byte[] Save(Workbook workbook, out IReadOnlyList<string> warnings)
    {
        using var stream = new MemoryStream();
        warnings = new XlsbFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        return stream.ToArray();
    }

    private static Workbook RoundTrip(Workbook workbook, out IReadOnlyList<string> saveWarnings, out IReadOnlyList<string> loadWarnings)
    {
        var bytes = Save(workbook, out saveWarnings);
        var result = new XlsbFileAdapter().LoadWithWarnings(new MemoryStream(bytes));
        loadWarnings = result.Warnings;
        return result.Workbook;
    }

    private static byte[] AddPart(byte[] package, string path, string contentType)
    {
        using var stream = new MemoryStream();
        stream.Write(package);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.CreateEntry(path).Open().Write([0x00]);
            var types = archive.GetEntry("[Content_Types].xml")!;
            string xml;
            using (var reader = new StreamReader(types.Open()))
                xml = reader.ReadToEnd();
            types.Delete();
            Write(archive, "[Content_Types].xml", xml.Replace("</Types>", $"<Override PartName=\"/{path}\" ContentType=\"{contentType}\"/></Types>", StringComparison.Ordinal));
        }
        return stream.ToArray();
    }

    private static void Write(ZipArchive archive, string path, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open());
        writer.Write(text);
    }

    private static string ReadEntry(ZipArchive zip, string path)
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
