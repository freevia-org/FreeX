using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// RECALCID holds the version of the calculation engine that last calculated an .xls; 0 asks for
/// a full calculation on open. NPOI reads it the other way round, so every .xls Excel saved loaded
/// as asking for one: FreeX recalculated it on open instead of showing the values Excel saved, and
/// an .xlsx save carried fullCalcOnLoad.
/// </summary>
public sealed class XlsRecalculationFlagTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void AnXlsExcelCalculated_DoesNotAskForAFullCalculation()
    {
        var loaded = Load(WithEngine(977461));

        loaded.FullCalculationOnLoad.Should().BeFalse();
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(loaded, stream);
        using var archive = new ZipArchive(new MemoryStream(stream.ToArray()));
        var calcPr = XDocument.Load(archive.GetEntry("xl/workbook.xml")!.Open()).Descendants(Main + "calcPr").SingleOrDefault();
        calcPr?.Attribute("fullCalcOnLoad")?.Value.Should().NotBe("1");
    }

    [Fact]
    public void AnXlsAskingForAFullCalculation_StillDoes()
    {
        Load(WithEngine(0)).FullCalculationOnLoad.Should().BeTrue();
    }

    private static byte[] WithEngine(int engine)
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { FormulaText = "1+1", Value = new NumberValue(2) });
        using var first = new MemoryStream();
        new LegacyXlsFileAdapter().Save(workbook, first);

        using var hssf = new HSSFWorkbook(new MemoryStream(first.ToArray()));
        hssf.Workbook.RecalcId.EngineId = engine;
        using var second = new MemoryStream();
        hssf.Write(second);
        return second.ToArray();
    }

    private static Workbook Load(byte[] file) => new LegacyXlsFileAdapter().Load(new MemoryStream(file));
}
