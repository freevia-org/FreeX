using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A native <c>a:fmtScheme</c> with fewer than three entries in a style list is schema-invalid
/// (<c>minOccurs="3"</c>) and Excel rejects the workbook. The writer keeps a native scheme, but pads a short
/// list by repeating its own last entry (the shared <c>DrawingMlThemeXml</c> logic FreeP also uses).
/// </summary>
public sealed class XlsxWorkbookThemeWriterShortFormatSchemeTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private const string ShortFormatScheme = """
        <a:fmtScheme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Short">
          <a:fillStyleLst>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
          </a:fillStyleLst>
          <a:lnStyleLst>
            <a:ln w="6350"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln>
            <a:ln w="19050"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln>
          </a:lnStyleLst>
          <a:effectStyleLst>
            <a:effectStyle><a:effectLst><a:outerShdw blurRad="40000" dist="23000" dir="5400000" rotWithShape="0"><a:srgbClr val="000000"><a:alpha val="35000"/></a:srgbClr></a:outerShdw></a:effectLst></a:effectStyle>
          </a:effectStyleLst>
          <a:bgFillStyleLst>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"><a:tint val="95000"/></a:schemeClr></a:solidFill>
          </a:bgFillStyleLst>
        </a:fmtScheme>
        """;

    private const string FourFillFormatScheme = """
        <a:fmtScheme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Long">
          <a:fillStyleLst>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
          </a:fillStyleLst>
          <a:lnStyleLst>
            <a:ln w="6350"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln>
            <a:ln w="12700"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln>
            <a:ln w="19050"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln>
          </a:lnStyleLst>
          <a:effectStyleLst>
            <a:effectStyle><a:effectLst/></a:effectStyle>
            <a:effectStyle><a:effectLst/></a:effectStyle>
            <a:effectStyle><a:effectLst/></a:effectStyle>
          </a:effectStyleLst>
          <a:bgFillStyleLst>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
            <a:solidFill><a:schemeClr val="phClr"/></a:solidFill>
          </a:bgFillStyleLst>
        </a:fmtScheme>
        """;

    [Fact]
    public void ShortNativeFormatScheme_IsPaddedToThreeEntriesPerListAndKeepsItsOwnEntries()
    {
        var saved = SaveTheme(WorkbookTheme.Office.WithNativeFormatSchemeXml(ShortFormatScheme));

        var scheme = FormatScheme(saved);
        scheme.Attribute("name")!.Value.Should().Be("Short");
        foreach (var listName in new[] { "fillStyleLst", "lnStyleLst", "effectStyleLst", "bgFillStyleLst" })
            scheme.Element(A + listName)!.Elements().Should().HaveCount(3, listName);

        // Entries 1..N keep their positions; padding repeats the list's own last entry.
        var lines = scheme.Element(A + "lnStyleLst")!.Elements().Select(e => (string)e.Attribute("w")!).ToArray();
        lines.Should().Equal("6350", "19050", "19050");

        var effects = scheme.Element(A + "effectStyleLst")!.Elements().ToArray();
        effects.Should().OnlyContain(e => e.Descendants(A + "outerShdw").Count() == 1);

        var background = scheme.Element(A + "bgFillStyleLst")!.Elements().ToArray();
        background[2].Descendants(A + "tint").Should().ContainSingle();

        ValidateThemePart(saved).Should().BeEmpty();
    }

    [Fact]
    public void NativeFormatSchemeWithEnoughEntries_IsKeptVerbatim()
    {
        var saved = SaveTheme(WorkbookTheme.Office.WithNativeFormatSchemeXml(FourFillFormatScheme));

        var scheme = FormatScheme(saved);
        scheme.Attribute("name")!.Value.Should().Be("Long");
        scheme.Element(A + "fillStyleLst")!.Elements().Should().HaveCount(4);
        scheme.Element(A + "lnStyleLst")!.Elements().Should().HaveCount(3);

        ValidateThemePart(saved).Should().BeEmpty();
    }

    [Fact]
    public void NativeFormatSchemeWithAnEmptyList_FallsBackToTheGeneratedValidScheme()
    {
        const string emptyScheme =
            "<a:fmtScheme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Empty\"/>";

        var saved = SaveTheme(WorkbookTheme.Office.WithNativeFormatSchemeXml(emptyScheme));

        var scheme = FormatScheme(saved);
        foreach (var listName in new[] { "fillStyleLst", "lnStyleLst", "effectStyleLst", "bgFillStyleLst" })
            scheme.Element(A + listName)!.Elements().Should().HaveCount(3, listName);

        ValidateThemePart(saved).Should().BeEmpty();
    }

    private static XDocument SaveTheme(WorkbookTheme theme)
    {
        using var target = XlsxPackageTestFixtures.CreatePackage();
        XlsxWorkbookThemeWriter.Save(target, theme);
        target.Position = 0;

        using var archive = new ZipArchive(target, ZipArchiveMode.Read, leaveOpen: false);
        return XlsxPackageTestFixtures.LoadPackageXml(archive, "xl/theme/theme1.xml");
    }

    private static XElement FormatScheme(XDocument theme) =>
        theme.Root!.Element(A + "themeElements")!.Element(A + "fmtScheme")!;

    private static List<string> ValidateThemePart(XDocument theme)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, autoSave: false))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            var themePart = workbookPart.AddNewPart<ThemePart>();
            using (var feed = new MemoryStream())
            {
                theme.Save(feed);
                feed.Position = 0;
                themePart.FeedData(feed);
            }

            return new OpenXmlValidator(FileFormatVersions.Microsoft365)
                .Validate(themePart)
                .Where(error => error.ErrorType == ValidationErrorType.Schema)
                .Select(error => $"{error.Path?.XPath}: {error.Description}")
                .ToList();
        }
    }
}
