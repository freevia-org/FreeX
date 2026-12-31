using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Formulas of .xlsb files Excel makes that FreeX could not open, read as something else, or wrote
/// in a form Excel refuses or stops responding on.
/// </summary>
public sealed class XlsbFormulasExcelOpensTests
{
    // A call to a function the workbook does not define (a user-defined or add-in function) is
    // stored with a name that has no formula; the converted workbook carried it as an empty
    // definedName, which the .xlsx reader cannot read, so the file did not open.
    [Fact]
    public void AnUndefinedFunction_OpensWithItsFormulaAndValue()
    {
        var workbook = new Workbook("Udf");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "MyUdf(1)", Value = new ErrorValue("#NAME?") });
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new Cell { FormulaText = "IFERROR(MyUdf(2),4)", Value = new NumberValue(4) });

        using var saved = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, saved);

        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(WithExcelsUndefinedName(saved.ToArray(), "MyUdf"))).Sheets[0];

        reloaded.GetCell(1, 1)!.FormulaText.Should().Be("MyUdf(1)");
        reloaded.GetValue(1, 1).Should().Be(new ErrorValue("#NAME?"));
        reloaded.GetCell(2, 1)!.FormulaText.Should().Be("IFERROR(MyUdf(2),4)");
        reloaded.GetValue(2, 1).Should().Be(new NumberValue(4));
    }

    // =SomeAddin.xlam!Func(1) names the add-in's own name list; its index was read against this
    // workbook's names, so the formula came back as another function (IFERROR(1)).
    [Fact]
    public void ANameInAnAddin_IsNotReadAsOneOfThisWorkbooks()
    {
        var formulas = new XlsbFormulaWorkbook(["Main"]);
        formulas.AddName(new XlsbDefinedName { Name = "_xlfn.IFERROR", Formula = "#NAME?" });
        formulas.AddOtherWorkbookSheet();
        byte[] tokens = [0x39, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00];

        var read = () => XlsbFormulaDecompiler.Decompile(tokens, [], formulas, XlsbFormulaKind.Cell);

        read.Should().Throw<XlsbFormulaException>();
    }

    // A LET parameter is a hidden "_xlpm." name. Written bare into the converted workbook, an
    // unedited save as .xlsx gave _xlfn.LET(x,2,x*3), which Excel refuses to open.
    [Fact]
    public void ALetParameter_KeepsItsPrefixInTheWorkbookAnXlsxSaveWrites()
    {
        var workbook = new Workbook("Let");
        var sheet = workbook.AddSheet("Main");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "LET(x,2,x*3)", Value = new NumberValue(6) });
        using var xlsb = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, xlsb);

        using var converted = new MemoryStream();
        XlsbPackageReader.Convert(new MemoryStream(xlsb.ToArray()), converted);

        using var archive = new ZipArchive(new MemoryStream(converted.ToArray()));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        reader.ReadToEnd().Should().Contain("_xlfn.LET(_xlpm.x,2,_xlpm.x*3)");
        RoundTrip(workbook).Sheets[0].GetCell(1, 1)!.FormulaText.Should().Be("LET(x,2,x*3)");
    }

    // An array formula's range is written cell by cell; the cells after its first were plain
    // values, and Excel stopped responding when it opened the file.
    [Fact]
    public void ASpilledFormula_WritesEveryCellOfItsRangeAsPartOfTheArray()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("Main");
        var anchor = Cell.FromFormula("SEQUENCE(3)");
        anchor.ArrayMode = FormulaArrayMode.Dynamic;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), anchor);
        new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()).RecalculateAllFormulas(workbook);
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);

        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        using var part = new MemoryStream();
        archive.GetEntry("xl/worksheets/sheet1.bin")!.Open().CopyTo(part);
        var cells = XlsbRecordReader.ReadAll(part.ToArray())
            .Where(record => record.Type is XlsbRecordType.CellRk or XlsbRecordType.CellReal or XlsbRecordType.FmlaNum)
            .Select(record => record.Type)
            .ToList();
        cells.Should().Equal(XlsbRecordType.FmlaNum, XlsbRecordType.FmlaNum, XlsbRecordType.FmlaNum);

        var reloaded = new XlsbFileAdapter().Load(new MemoryStream(stream.ToArray())).Sheets[0];
        reloaded.GetValue(1, 2).Should().Be(new NumberValue(1));
        reloaded.GetValue(2, 2).Should().Be(new NumberValue(2));
        reloaded.GetValue(3, 2).Should().Be(new NumberValue(3));
    }

    // The name record as Excel writes it for a function the workbook does not define: no flags,
    // workbook scope, the name, and a formula of no tokens.
    private static byte[] WithExcelsUndefinedName(byte[] xlsb, string name)
    {
        const int NameRecord = 0x27;
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(xlsb)))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var content = new MemoryStream();
                entry.Open().CopyTo(content);
                var bytes = content.ToArray();
                if (entry.FullName == "xl/workbook.bin")
                {
                    var rewritten = new MemoryStream();
                    foreach (var record in XlsbRecordReader.ReadAll(bytes))
                    {
                        var data = record.Data.ToArray();
                        if (record.Type == NameRecord && data.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(name)) >= 0)
                        {
                            var excel = new MemoryStream();
                            excel.Write([0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF]);
                            excel.Write(BitConverter.GetBytes(name.Length));
                            excel.Write(System.Text.Encoding.Unicode.GetBytes(name));
                            excel.Write([0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF]);
                            data = excel.ToArray();
                        }

                        WriteRecord(rewritten, record.Type, data);
                    }

                    bytes = rewritten.ToArray();
                }

                using var stream = target.CreateEntry(entry.FullName).Open();
                stream.Write(bytes);
            }
        }

        return output.ToArray();
    }

    private static void WriteRecord(Stream stream, int type, byte[] data)
    {
        stream.WriteByte((byte)(type & 0x7F | (type > 0x7F ? 0x80 : 0)));
        if (type > 0x7F)
            stream.WriteByte((byte)(type >> 7));
        var size = data.Length;
        do
        {
            var part = (byte)(size & 0x7F);
            size >>= 7;
            stream.WriteByte(size > 0 ? (byte)(part | 0x80) : part);
        }
        while (size > 0);
        stream.Write(data);
    }

    private static Workbook RoundTrip(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);
        return new XlsbFileAdapter().Load(new MemoryStream(stream.ToArray()));
    }
}
