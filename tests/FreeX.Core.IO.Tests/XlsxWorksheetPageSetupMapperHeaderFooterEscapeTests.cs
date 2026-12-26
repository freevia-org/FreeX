using FluentAssertions;
using Xunit;
using FreeX.Core.Model;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Verifies that <see cref="XlsxWorksheetPageSetupMapper.FromHeaderFooterText"/> and
/// <see cref="XlsxWorksheetPageSetupMapper.ToHeaderFooterText"/> respect Excel's "&amp;&amp;"
/// escape sequence for a literal ampersand in header/footer text, instead of blindly matching
/// field-code substrings (e.g. the "D" following an escaped "&amp;&amp;" must not be read as the
/// "&amp;D" Date code).
/// </summary>
public sealed class XlsxWorksheetPageSetupMapperHeaderFooterEscapeTests
{
    [Fact]
    public void FromHeaderFooterText_DoesNotMisreadCodeAfterEscapedAmpersand()
    {
        // "R&&D Report" is Excel's raw representation of the literal text "R&D Report".
        // A blind Replace("&D", "&[Date]") would corrupt it into "R&&[Date] Report".
        var result = XlsxWorksheetPageSetupMapper.FromHeaderFooterText("R&&D Report");

        result.Should().Be("R&&D Report");
    }

    [Fact]
    public void ToHeaderFooterText_DoesNotMisreadCodeAfterEscapedAmpersand()
    {
        var result = XlsxWorksheetPageSetupMapper.ToHeaderFooterText("R&&D Report");

        result.Should().Be("R&&D Report");
    }

    [Fact]
    public void HeaderFooterText_RoundTripsLiteralAmpersandThroughBothConversions()
    {
        const string literal = "R&&D Report";

        var toBracket = XlsxWorksheetPageSetupMapper.FromHeaderFooterText(literal);
        var backToRaw = XlsxWorksheetPageSetupMapper.ToHeaderFooterText(toBracket);

        backToRaw.Should().Be(literal);
    }

    [Fact]
    public void FromHeaderFooterText_StillTranslatesUnescapedCodes()
    {
        var result = XlsxWorksheetPageSetupMapper.FromHeaderFooterText("Page &P of &N");

        result.Should().Be("Page &[Page] of &[Pages]");
    }

    [Fact]
    public void ToHeaderFooterText_StillTranslatesBracketTokens()
    {
        var result = XlsxWorksheetPageSetupMapper.ToHeaderFooterText("Page &[Page] of &[Pages]");

        result.Should().Be("Page &P of &N");
    }

    [Fact]
    public void HeaderFooterText_PreservesQuotedFontNamesWhileTranslatingFields()
    {
        const string raw = "&\"AT&T,Regular\"Page &P";
        const string friendly = "&\"AT&T,Regular\"Page &[Page]";

        XlsxWorksheetPageSetupMapper.FromHeaderFooterText(raw).Should().Be(friendly);
        XlsxWorksheetPageSetupMapper.ToHeaderFooterText(friendly).Should().Be(raw);
    }

    [Fact]
    public void XlsxRoundTrip_PreservesQuotedFontNameAndPageField()
    {
        var workbook = new Workbook("Header");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("data"));
        const string header = "&\"AT&T,Regular\"Page &[Page]";
        sheet.PageHeader = new WorksheetHeaderFooter("", header, "");
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var xml = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XDocument.Load(xml).Descendants(ns + "oddHeader").Single().Value
                .Should().Contain("&\"AT&T,Regular\"Page &P");
        }
        stream.Position = 0;
        adapter.Load(stream).GetSheetAt(0).PageHeader.Center.Should().Be(header);
    }
}
