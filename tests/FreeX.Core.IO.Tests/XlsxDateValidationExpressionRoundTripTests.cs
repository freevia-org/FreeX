using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxDateValidationExpressionRoundTripTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData(DvType.Date, "1/2")]
    [InlineData(DvType.Time, "1/2")]
    [InlineData(DvType.Date, "1/2/2024")]
    [InlineData(DvType.Time, "1/2/2024")]
    public void ImportedBoundExpressionIsNotReinterpretedAsDateOrTime(DvType type, string expression)
    {
        var sourceBook = new Workbook("Bounds");
        var sheet = sourceBook.AddSheet("Data");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = new GridRange(address, address), Type = type,
            Operator = DvOperator.GreaterThan, Formula1 = "1"
        });
        var adapter = new XlsxFileAdapter();
        using var source = new MemoryStream();
        adapter.Save(sourceBook, source);
        source.Position = 0;
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            xml.Descendants(Ns + "formula1").Single().Value = expression;
            entry.Delete();
            using var output = zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        var loadedSheet = loaded.GetSheetAt(0);
        var rule = loadedSheet.DataValidations.Should().ContainSingle().Subject;
        DataValidationService.Validate(rule, new NumberValue(0.75), loadedSheet,
            new CellAddress(loadedSheet.Id, 1, 1), loaded).Should().BeNull();
        DataValidationService.Validate(rule, new NumberValue(0.0001), loadedSheet,
            new CellAddress(loadedSheet.Id, 1, 1), loaded).Should().NotBeNull();
        loaded.AddSheet("Other");
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        using var result = new ZipArchive(saved, ZipArchiveMode.Read);
        using var sheetXml = result.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XDocument.Load(sheetXml).Descendants(Ns + "formula1").Single().Value.Should().Be(expression);
    }
}
