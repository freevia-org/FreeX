using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class QuickPartRunFormattingBridgeDocxTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalAppearanceSurvivesSavingUnderADifferentDestinationTheme(bool themed)
    {
        var source = Document("#112233", "Cambria");
        var format = new RunFormatting { FontSizePt = 14, Bold = true, ColorHex = "#112233",
            LanguageTag = "en-US", FontFamily = themed ? null : "Cambria",
            ThemeFonts = themed ? new RunThemeFontTokens("majorHAnsi", "majorHAnsi") : null,
            ThemeColor = themed ? new WordThemeColor("accent1", "112233") : null };
        var paragraph = new Paragraph { Runs = { new Run("Saved fragment", format) } };
        source.Blocks.Add(paragraph);
        var destination = Document("#AABBCC", "Arial"); var output = new Paragraph(); destination.Blocks.Add(output);
        QuickPartRunFormattingBridge.TryProject(source, paragraph, paragraph.Runs[0], destination, output, null,
            out var projected, out var reason).Should().BeTrue(); reason.Should().BeNull();
        output.Runs.Add(new Run("Saved fragment", projected));

        using var bytes = new MemoryStream(); DocxWriter.Write(destination, bytes); bytes.Position = 0;
        var fresh = DocxReader.Read(bytes); var run = fresh.Paragraphs.Single().Runs.Single();
        // Check the independently read effective result before the wire-shape requirements.
        RunStyleCascade.Resolve(fresh, fresh.Paragraphs.Single(), run).ColorHex.Should().Be("#112233");
        run.Formatting.FontFamily.Should().Be("Cambria"); run.Formatting.FontSizePt.Should().Be(14);
        run.Formatting.Bold.Should().BeTrue(); run.Text.Should().Be("Saved fragment");
        bytes.Position = 0; using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
        using var part = zip.GetEntry("word/document.xml")!.Open(); XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml = XDocument.Load(part); var properties = xml.Descendants(w + "rPr").Single();
        properties.Element(w + "color")!.Attribute(w + "themeColor").Should().BeNull();
        properties.Element(w + "rFonts")!.Attributes().Where(a => a.Name.LocalName.EndsWith("Theme", StringComparison.OrdinalIgnoreCase))
            .Should().BeEmpty("an absolute insertion font must not also select the destination theme in the same rFonts element");
        source.Theme.PrimaryColorHex.Should().Be("#112233"); destination.Theme.PrimaryColorHex.Should().Be("#AABBCC");
        paragraph.Runs[0].Formatting.Should().BeSameAs(format);
    }

    private static TextDocument Document(string accent, string headingFont)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear(); document.Properties.Clear();
        document.DefaultRun = new RunFormatting { FontSizePt = 12, LanguageTag = "en-US" };
        document.Theme = DocumentTheme.Default with { PrimaryColorHex = accent, HeadingFont = headingFont };
        return document;
    }
}
