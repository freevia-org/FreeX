using System.IO.Compression;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;
using ModelCellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// LET and LAMBDA formulas saved to .xlsb: the functions go through hidden "_xlfn." names and every
/// parameter through a hidden "_xlpm." name, as Excel stores them, and come back unchanged.
/// </summary>
public sealed class XlsbLambdaRoundTripTests
{
    public static TheoryData<string> Formulas => new()
    {
        "LET(x,2,x*3)",
        "LET(a,A1,b,a*2,a+b)",
        "LET(total,SUM(A1:A3),IF(total>10,\"big\",total))",
        "MAP(A1:A3,LAMBDA(v,v*10))",
        "BYROW(A1:B3,LAMBDA(r,SUM(r)))",
        "REDUCE(0,A1:A3,LAMBDA(acc,v,acc+v))",
        "LET(f,LAMBDA(n,n+1),MAP(A1:A3,f))",
        "LET(x,1,y,LET(x,10,x+1),x+y)",
        "Double(A1)",
    };

    [Theory]
    [MemberData(nameof(Formulas))]
    public void SaveThenOpen_KeepsFormula(string formula)
    {
        var reloaded = RoundTrip(BuildWorkbook(formula), out var saveWarnings, out var loadWarnings);

        saveWarnings.Should().BeEmpty();
        loadWarnings.Should().BeEmpty();
        reloaded.Sheets[0].GetCell(1, 3)!.FormulaText.Should().Be(formula);
        reloaded.NamedRanges.Keys.Should().NotContain(k => k.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SaveThenOpen_KeepsLambdaInDefinedName()
    {
        var reloaded = RoundTrip(BuildWorkbook("Double(A1)"), out _, out _);

        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(BuildWorkbook("Double(A1)"), xlsx);
        xlsx.Position = 0;
        var viaXlsx = new XlsxFileAdapter().Load(xlsx);

        reloaded.NamedFormulas.Should().ContainKey("Double");
        reloaded.NamedFormulas["Double"].Should().Be(viaXlsx.NamedFormulas["Double"]);
    }

    [Fact]
    public void Save_StoresParametersAsHiddenXlpmNamesAndCallsThroughXlfn()
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(BuildWorkbook("LET(a,A1,b,a*2,a+b)"), stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));
        using var entry = zip.GetEntry("xl/workbook.bin")!.Open();
        using var buffer = new MemoryStream();
        entry.CopyTo(buffer);

        var names = XlsbRecordReader.ReadAll(buffer.ToArray())
            .Where(r => r.Type == XlsbRecordType.Name)
            .Select(r =>
            {
                var p = new XlsbPayloadReader(r.Data);
                var flags = p.U32();
                p.Skip(5);
                return (Name: p.WideString(), Hidden: (flags & 1) != 0, Function: (flags & 2) != 0);
            })
            .ToList();
        names.Should().Contain(("_xlpm.a", true, false));
        names.Should().Contain(("_xlpm.b", true, false));
        names.Should().Contain(n => n.Name == "_xlfn.LET" && n.Hidden && n.Function);
    }

    private static Workbook BuildWorkbook(string formula)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint r = 1; r <= 3; r++)
        {
            sheet.SetCell(new ModelCellAddress(sheet.Id, r, 1), new NumberValue(r));
            sheet.SetCell(new ModelCellAddress(sheet.Id, r, 2), new NumberValue(r * 2));
        }
        workbook.NamedFormulas["Double"] = "LAMBDA(x,x*2)";
        var cell = Cell.FromFormula(formula);
        cell.Value = new NumberValue(1);
        sheet.SetCell(new ModelCellAddress(sheet.Id, 1, 3), cell);
        return workbook;
    }

    private static Workbook RoundTrip(Workbook workbook, out IReadOnlyList<string> saveWarnings, out IReadOnlyList<string> loadWarnings)
    {
        using var stream = new MemoryStream();
        saveWarnings = new XlsbFileAdapter().SaveWithWarnings(workbook, stream).Warnings;
        stream.Position = 0;
        var result = new XlsbFileAdapter().LoadWithWarnings(stream);
        loadWarnings = result.Warnings;
        return result.Workbook;
    }
}
