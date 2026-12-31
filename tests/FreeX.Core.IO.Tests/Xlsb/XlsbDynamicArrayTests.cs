using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Dynamic-array formulas in .xlsb carry Excel's cell metadata (metadata.bin and a BrtCellMeta
/// before the cell), and calls that return a reference or an array keep that class where a
/// reference is taken, as Excel stores them.
/// </summary>
public sealed class XlsbDynamicArrayTests
{
    private const byte ClassRef = 0x20, ClassValue = 0x40, ClassArray = 0x60;

    // Value class would be read by Excel as SUM(@IFS(...)) or SUM(@SEQUENCE(3)), and as #NULL! in
    // a range built from XLOOKUP(...).
    [Theory]
    [InlineData("SUM(_xlfn.XLOOKUP(2,A1:A3,A1:A3):A3)", ClassRef)]
    [InlineData("SUM(_xlfn.IFS(A1>0,A1:A3,TRUE,0))", ClassRef)]
    [InlineData("SUM(_xlfn.SEQUENCE(3))", ClassArray)]
    [InlineData("SUM(_xlfn._xlws.FILTER(A1:A3,A1:A3>1))", ClassArray)]
    [InlineData("SUM(_xlfn.CONCAT(A1:A3))", ClassValue)]
    public void ACallByName_WhereAReferenceIsTaken_HasExcelsClass(string formula, byte expected)
    {
        var compiled = XlsbFormulaCompiler.Compile(formula, new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Cell, 0);

        var call = Enumerable.Range(0, compiled.Tokens.Length - 3)
            .Last(i => (compiled.Tokens[i] & 0x9F) == 0x02 && compiled.Tokens[i + 2] == 0xFF && compiled.Tokens[i + 3] == 0x00);
        (compiled.Tokens[call] & 0x60).Should().Be(expected);
    }

    [Fact]
    public void ABuiltInFunctionReturningAnArray_InsideSum_IsArrayClass()
    {
        var compiled = XlsbFormulaCompiler.Compile("SUM(TRANSPOSE(A1:A3))", new XlsbFormulaWorkbook(["Sheet1"]), XlsbFormulaKind.Cell, 0);

        var call = Enumerable.Range(0, compiled.Tokens.Length - 2)
            .Single(i => (compiled.Tokens[i] & 0x9F) == 0x01 && compiled.Tokens[i + 1] == 83 && compiled.Tokens[i + 2] == 0);
        (compiled.Tokens[call] & 0x60).Should().Be(ClassArray);
    }

    // A dynamic formula filling one cell was read back as a Ctrl+Shift+Enter array and written to
    // .xlsx without it, which Excel showed as =@LAMBDA(x,@x*2)(3).
    [Fact]
    public void ADynamicArrayFormula_KeepsItsCellMetadata_ThroughXlsb()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var cell = Cell.FromFormula("LAMBDA(x,x*2)(3)");
        cell.Value = new NumberValue(6);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 1), cell);

        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(workbook, stream);

        using (var zip = new ZipArchive(new MemoryStream(stream.ToArray())))
        {
            var metadata = Read(zip, "xl/metadata.bin");
            XlsbCellMetadata.DynamicArrayIndexes(metadata).Should().Equal(1);
            var records = XlsbRecordReader.ReadAll(Read(zip, "xl/worksheets/sheet1.bin")).ToList();
            var formula = records.FindIndex(r => r.Type is >= XlsbRecordType.FmlaString and <= XlsbRecordType.FmlaError);
            records[formula - 1].Type.Should().Be(XlsbRecordType.CellMeta);
        }

        stream.Position = 0;
        var reloaded = new XlsbFileAdapter().Load(stream).Sheets[0].GetCell(1, 1)!;
        reloaded.FormulaText.Should().Be("LAMBDA(x,x*2)(3)");
        reloaded.ArrayMode.Should().Be(FormulaArrayMode.Dynamic);
        reloaded.LegacyArrayRows.Should().Be(0u, "a dynamic formula is not a Ctrl+Shift+Enter array");

        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(new XlsbFileAdapter().Load(new MemoryStream(stream.ToArray())), xlsx);
        using var xlsxZip = new ZipArchive(new MemoryStream(xlsx.ToArray()));
        System.Text.Encoding.UTF8.GetString(Read(xlsxZip, "xl/worksheets/sheet1.xml")).Should().Contain("cm=\"1\"");
    }

    private static byte[] Read(ZipArchive zip, string path)
    {
        using var entry = zip.GetEntry(path)!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);
        return buffer.ToArray();
    }
}
