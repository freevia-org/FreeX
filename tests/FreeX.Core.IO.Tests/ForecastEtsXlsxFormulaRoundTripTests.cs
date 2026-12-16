using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class ForecastEtsXlsxFormulaRoundTripTests
{
    private static readonly XNamespace SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void ForecastEtsFunctions_SaveWithExcelFutureFunctionPrefixes_AndReloadWithoutThem()
    {
        var workbook = new Workbook("ForecastEts");
        var sheet = workbook.AddSheet("Forecast");
        var formulas = new Dictionary<string, string>
        {
            ["A1"] = "FORECAST.ETS(4,B1:B3,C1:C3)",
            ["A2"] = "FORECAST.ETS.CONFINT(4,B1:B3,C1:C3)",
            ["A3"] = "FORECAST.ETS.SEASONALITY(B1:B3,C1:C3)",
            ["A4"] = "FORECAST.ETS.STAT(B1:B3,C1:C3,1)"
        };

        foreach (var (address, formula) in formulas)
        {
            var parsed = CellAddress.Parse(address, sheet.Id);
            sheet.SetFormula(parsed, formula);
        }

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;

        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            var worksheet = archive.GetEntry("xl/worksheets/sheet1.xml");
            worksheet.Should().NotBeNull();
            using var xmlStream = worksheet!.Open();
            var document = XDocument.Load(xmlStream);
            var serialized = document.Root!
                .Element(SpreadsheetNs + "sheetData")!
                .Elements(SpreadsheetNs + "row")
                .SelectMany(row => row.Elements(SpreadsheetNs + "c"))
                .ToDictionary(
                    cell => cell.Attribute("r")!.Value,
                    cell => cell.Element(SpreadsheetNs + "f")!.Value);

            serialized.Should().ContainKeys(formulas.Keys);
            foreach (var (address, formula) in formulas)
                serialized[address].Should().Be("_xlfn." + formula);
        }

        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream);
        var loadedSheet = loaded.Sheets.Single();
        foreach (var (address, formula) in formulas)
            loadedSheet.GetCell(CellAddress.Parse(address, loadedSheet.Id))!.FormulaText.Should().Be(formula);
    }
}
