using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A defined name holding a LAMBDA or a newer function is saved as Excel writes it (with the _xlfn.
/// and _xlpm. prefixes, without which Excel cannot read it) and reloads with the same text.
/// </summary>
public sealed class LambdaDefinedNameSaveTests
{
    [Theory]
    [InlineData("LAMBDA(x,x*2)", "_xlfn.LAMBDA(_xlpm.x,_xlpm.x*2)")]
    [InlineData("XLOOKUP(1,Sheet1!$A$1:$A$3,Sheet1!$B$1:$B$3)", "_xlfn.XLOOKUP(1,Sheet1!$A$1:$A$3,Sheet1!$B$1:$B$3)")]
    [InlineData("Sheet1!$A$1:$B$3", "Sheet1!$A$1:$B$3")]
    public void NamedFormula_SavesWithExcelPrefixes_AndReloads(string refersTo, string expectedXml)
    {
        var workbook = new Workbook("Names");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
        workbook.NamedFormulas["MyName"] = refersTo;

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);

        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var reader = archive.GetEntry("xl/workbook.xml")!.Open())
        {
            var ns = XNamespace.Get("http://schemas.openxmlformats.org/spreadsheetml/2006/main");
            XDocument.Load(reader).Descendants(ns + "definedName")
                .Single(name => (string?)name.Attribute("name") == "MyName").Value
                .Should().Be(expectedXml);
        }

        stream.Position = 0;
        var loaded = new XlsxFileAdapter().Load(stream);
        var reloaded = loaded.NamedFormulas.TryGetValue("MyName", out var text) ? text
            : loaded.NamedRanges.TryGetValue("MyName", out var range) ? range.ToString() : null;
        if (refersTo.Contains('('))
            reloaded.Should().Be(refersTo);
    }
}
