using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxListValidationWhitespaceTests
{
    [Theory]
    [InlineData("  Alpha, Beta  ")]
    [InlineData(" Single choice ")]
    [InlineData("  A \"quoted\", B  ")]
    public void InlineListWhitespaceSurvivesSaveLoadSave(string literal)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        sheet.DataValidations.Add(new DataValidation
        {
            AppliesTo = GridRange.Parse("B1:B3", sheet.Id),
            Type = DvType.List,
            Formula1 = literal
        });

        using var first = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, first);
        first.Position = 0;
        var loaded = adapter.Load(first);
        loaded.Sheets[0].DataValidations.Single().Formula1.Should().Be(literal);

        using var second = new MemoryStream();
        adapter.Save(loaded, second);
        second.Position = 0;
        using var archive = new ZipArchive(second, ZipArchiveMode.Read, leaveOpen: true);
        using var worksheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = XDocument.Load(worksheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        xml.Descendants(ns + "formula1").Single().Value.Should().Be(
            "\"" + literal.Replace("\"", "\"\"") + "\"");
    }
}
