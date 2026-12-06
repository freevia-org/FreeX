using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.IO.Xlsb;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests.Xlsb;

/// <summary>
/// Chart sheets saved to .xlsb (BIFF12 chartsheet parts) must come back in their tab position with
/// their chart, and the binary part must carry the records Excel writes for a chart sheet.
/// </summary>
public sealed class XlsbChartsheetRoundTripTests
{
    private static Workbook LoadCorpus()
    {
        var bytes = TestWorkspaceFiles.ReadWorkspaceBytes("test-corpus", "public", "tealeg-xlsx", "testchartsheet.xlsx");
        return new XlsxFileAdapter().Load(new MemoryStream(bytes, writable: false));
    }

    [Fact]
    public void SaveThenOpen_KeepsChartsheetLikeXlsx()
    {
        var source = LoadCorpus();
        source.Sheets.Should().Contain(s => s.IsChartsheet);

        using var xlsx = new MemoryStream();
        new XlsxFileAdapter().Save(LoadCorpus(), xlsx);
        xlsx.Position = 0;
        var viaXlsx = new XlsxFileAdapter().Load(xlsx);

        using var xlsb = new MemoryStream();
        var saveWarnings = new XlsbFileAdapter().SaveWithWarnings(LoadCorpus(), xlsb).Warnings;
        xlsb.Position = 0;
        var loaded = new XlsbFileAdapter().LoadWithWarnings(xlsb);
        var viaXlsb = loaded.Workbook;

        saveWarnings.Should().NotContain(w => w.Contains("chart sheet", StringComparison.OrdinalIgnoreCase));
        loaded.Warnings.Should().NotContain(w => w.Contains("chart sheet", StringComparison.OrdinalIgnoreCase));
        viaXlsb.Sheets.Select(s => (s.Name, s.IsChartsheet)).Should().Equal(viaXlsx.Sheets.Select(s => (s.Name, s.IsChartsheet)));
        var expected = viaXlsx.Sheets.Single(s => s.IsChartsheet);
        var actual = viaXlsb.Sheets.Single(s => s.IsChartsheet);
        actual.Charts.Should().HaveCount(expected.Charts.Count).And.NotBeEmpty();
        actual.Charts[0].Type.Should().Be(expected.Charts[0].Type);
        actual.Charts[0].DataRange.ToString().Should().Be(expected.Charts[0].DataRange.ToString());
    }

    [Fact]
    public void Save_WritesBinaryChartsheetPart()
    {
        using var stream = new MemoryStream();
        new XlsbFileAdapter().Save(LoadCorpus(), stream);
        using var zip = new ZipArchive(new MemoryStream(stream.ToArray()));

        var part = zip.Entries.Single(e => e.FullName.StartsWith("xl/chartsheets/", StringComparison.Ordinal) && !e.FullName.Contains("_rels", StringComparison.Ordinal));
        part.FullName.Should().EndWith(".bin");
        ReadText(zip, "[Content_Types].xml").Should().Contain($"PartName=\"/{part.FullName}\" ContentType=\"application/vnd.ms-excel.chartsheet\"");
        zip.GetEntry(part.FullName.Replace("chartsheets/", "chartsheets/_rels/", StringComparison.Ordinal) + ".rels").Should().NotBeNull();

        var records = XlsbRecordReader.ReadAll(ReadBytes(zip, part.FullName)).Select(r => r.Type).ToList();
        records.First().Should().Be(XlsbRecordType.BeginSheet);
        records.Last().Should().Be(XlsbRecordType.EndSheet);
        records.Should().ContainInOrder(
            XlsbRecordType.CsProp, XlsbRecordType.BeginCsViews, XlsbRecordType.BeginCsView, XlsbRecordType.EndCsView,
            XlsbRecordType.EndCsViews, XlsbRecordType.Drawing);
    }

    [Fact]
    public void Part_RoundTripsChartsheetSettings()
    {
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var source = new XDocument(new XElement(m + "chartsheet",
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            new XElement(m + "sheetPr", new XAttribute("codeName", "Chart1"),
                new XElement(m + "tabColor", new XAttribute("rgb", "FF00B050"))),
            new XElement(m + "sheetViews", new XElement(m + "sheetView",
                new XAttribute("tabSelected", "1"), new XAttribute("zoomScale", "85"),
                new XAttribute("workbookViewId", "0"), new XAttribute("zoomToFit", "1"))),
            new XElement(m + "sheetProtection", new XAttribute("password", "CC3D"), new XAttribute("content", "1"), new XAttribute("objects", "1")),
            new XElement(m + "pageMargins", new XAttribute("left", "0.5"), new XAttribute("right", "0.5"),
                new XAttribute("top", "1"), new XAttribute("bottom", "1"), new XAttribute("header", "0.25"), new XAttribute("footer", "0.25")),
            new XElement(m + "pageSetup", new XAttribute("paperSize", "9"), new XAttribute("firstPageNumber", "3"),
                new XAttribute("orientation", "landscape"), new XAttribute("blackAndWhite", "1"), new XAttribute("draft", "1"),
                new XAttribute("useFirstPageNumber", "1"), new XAttribute("copies", "2")),
            new XElement(m + "headerFooter", new XElement(m + "oddHeader", "&CQuarterly")),
            new XElement(m + "drawing", new XAttribute(r + "id", "rId1"))));

        var warnings = new XlsbWarnings();
        var bytes = XlsbChartsheetPart.Write(source, new HashSet<string>(), warnings);
        var result = XlsbChartsheetPart.Read(bytes);

        warnings.Items.Should().BeEmpty();
        Canonical(result.Root!).Should().Be(Canonical(source.Root!));
    }

    private static string Canonical(XElement element) =>
        element.Name.LocalName
        + "[" + string.Join(",", element.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).Select(a => $"{a.Name.LocalName}={a.Value}")) + "]"
        + (element.HasElements ? "{" + string.Join(";", element.Elements().Select(Canonical)) + "}" : element.Value);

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
