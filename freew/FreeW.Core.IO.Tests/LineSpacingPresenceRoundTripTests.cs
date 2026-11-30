using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed partial class LineSpacingPresenceRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Body = "<w:r><w:t>Spacing control</w:t></w:r>";

    [Theory]
    [InlineData("paragraph")]
    [InlineData("style")]
    [InlineData("defaults")]
    public void Explicit276SurvivesTwoSavesAtItsAuthoredCascadeLevel(string level)
    {
        var defaults = level == "style" ? "" : Defaults(level == "defaults" ? 276 : 240);
        var styles = level == "style"
            ? Style("Base", 240) + Style("Selected", 276, "Base")
            : level == "defaults" ? Style("Selected", 240) : "";
        var properties = level == "paragraph" ? "<w:pPr>" + Spacing(276) + "</w:pPr>"
            : "<w:pPr><w:pStyle w:val=\"Selected\"/></w:pPr>";
        var document = Read(Package("<w:p>" + properties + Body + "</w:p>", defaults + styles));
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document);
            var xml = Xml(saved, level == "paragraph" ? "word/document.xml" : "word/styles.xml");
            var spacing = level switch
            {
                "paragraph" => xml.Root!.Element(W + "body")!.Element(W + "p")!.Element(W + "pPr")?.Element(W + "spacing"),
                "style" => xml.Root!.Elements(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "Selected").Element(W + "pPr")?.Element(W + "spacing"),
                _ => xml.Root!.Element(W + "docDefaults")?.Element(W + "pPrDefault")?.Element(W + "pPr")?.Element(W + "spacing"),
            };
            ((string?)spacing?.Attribute(W + "line")).Should().Be("276", "the authored1.15 declaration must not collapse into the model placeholder");
            ((string?)spacing?.Attribute(W + "lineRule")).Should().Be("auto");
            document = Read(saved);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Inherited240KeepsItsRawValueWithoutAcquiringADirectDeclaration(bool emptyProperties)
    {
        var document = Read(Package("<w:p>" + (emptyProperties ? "<w:pPr/>" : "") + Body + "</w:p>", Defaults(240)));
        for (var pass = 0; pass < 2; pass++)
        {
            var paragraph = (Paragraph)document.Blocks[0];
            paragraph.Formatting.LineSpacing.Should().Be(1, "the reader's existing raw inherited value must remain available");
            paragraph.Formatting.LineSpacingIsSet.Should().BeFalse("this paragraph authored no line attribute");
            var saved = Write(document);
            DirectLine(saved).Should().BeNull("saving an inherited tuple must not create a direct override");
            document = Read(saved);
        }
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("empty")]
    [InlineData("run-only")]
    [InlineData("paragraph-only")]
    [InlineData("empty-paragraph-default")]
    public void OmittedLineKeepsItsQualifiedDefaultRootAndApplicationEligibility(string kind)
    {
        var sourceDefaults = kind switch
        {
            "absent" => "",
            "empty" => "<w:docDefaults/>",
            "run-only" => "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\"/><w:sz w:val=\"24\"/></w:rPr></w:rPrDefault></w:docDefaults>",
            "paragraph-only" => "<w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:after=\"160\"/></w:pPr></w:pPrDefault></w:docDefaults>",
            _ => "<w:docDefaults><w:pPrDefault/></w:docDefaults>",
        };
        var original = Package("<w:p>" + Body + "</w:p>", sourceDefaults);
        var root = Xml(original, "word/styles.xml").Root!.Element(W + "docDefaults");
        var document = Read(original);
        var expectedLineEligibility = document.UseWordApplicationDefaultLineSpacing;
        var expectedRunEligibility = document.UseWordApplicationDefaultRunFormatting;
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document);
            var result = Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults");
            (result is not null).Should().Be(root is not null, "absent and authoritative empty defaults are different sources");
            (result?.Element(W + "rPrDefault") is not null).Should().Be(root?.Element(W + "rPrDefault") is not null);
            (result?.Element(W + "pPrDefault") is not null).Should().Be(root?.Element(W + "pPrDefault") is not null);
            result?.Descendants(W + "spacing").Attributes(W + "line").Should().BeEmpty();
            DirectLine(saved).Should().BeNull();
            document = Read(saved);
            document.UseWordApplicationDefaultLineSpacing.Should().Be(expectedLineEligibility);
            document.UseWordApplicationDefaultRunFormatting.Should().Be(expectedRunEligibility);
            ((Paragraph)document.Blocks[0]).Formatting.LineSpacingIsSet.Should().BeFalse();
        }
    }

    [Theory]
    [InlineData(false, 240)]
    [InlineData(false, 276)]
    [InlineData(true, 240)]
    [InlineData(true, 276)]
    public void DirectAndStyle240And276RemainDistinct(bool style, int line)
    {
        var properties = style ? "<w:pPr><w:pStyle w:val=\"Selected\"/></w:pPr>"
            : "<w:pPr>" + Spacing(line) + "</w:pPr>";
        var document = Read(Package("<w:p>" + properties + Body + "</w:p>", style ? Style("Selected", line) : ""));
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document);
            var result = style ? (string?)Xml(saved, "word/styles.xml").Root!.Elements(W + "style").Single().Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line")
                : DirectLine(saved);
            result.Should().Be(line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (style) DirectLine(saved).Should().BeNull();
            document = Read(saved);
        }
    }

    [Fact]
    public void UnrelatedFormattingEditDoesNotMaterializeAnInheritedLine()
    {
        var document = Read(Package("<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr>" + Body + "</w:p>", Defaults(240)));
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting = paragraph.Formatting with { Alignment = TextAlignment.Right };
        var saved = Write(document);
        DirectLine(saved).Should().BeNull();
        paragraph.Formatting.LineSpacing.Should().Be(1);
    }

    [Theory]
    [InlineData(1.15, 276)]
    [InlineData(2, 480)]
    public void ProgrammaticChangeToAnInheritedTupleWritesItsNewValueEvenWithoutThePresenceFlag(double multiple, int line)
    {
        var document = Read(Package("<w:p><w:pPr/>" + Body + "</w:p>", Defaults(240)));
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting = paragraph.Formatting with { LineSpacing = multiple };
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document);
            DirectLine(saved).Should().Be(line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            document = Read(saved);
        }
    }

    [Fact]
    public void LegacyProgrammaticNondefaultUnsetValuesStillSerialize()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("Legacy")
        {
            Formatting = ParagraphFormatting.Default with { LineSpacing = 2 },
        });
        DirectLine(Write(document)).Should().Be("480");
    }

    private static string Spacing(int line) => $"<w:spacing w:line=\"{line}\" w:lineRule=\"auto\"/>";
    private static string Defaults(int line) => "<w:docDefaults><w:pPrDefault><w:pPr>" + Spacing(line) + "</w:pPr></w:pPrDefault></w:docDefaults>";
    private static string Style(string id, int line, string? basedOn = null) => $"<w:style w:type=\"paragraph\" w:styleId=\"{id}\"><w:name w:val=\"{id}\"/>" +
        (basedOn is null ? "" : $"<w:basedOn w:val=\"{basedOn}\"/>") + "<w:pPr>" + Spacing(line) + "</w:pPr></w:style>";
    private static byte[] Package(string body, string styles, string styleRootAttributes = "")
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Add(string path, string xml)
            {
                using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false)); writer.Write(xml);
            }
            Add("word/document.xml", $"<w:document xmlns:w=\"{W}\"><w:body>{body}</w:body></w:document>");
            Add("word/styles.xml", $"<w:styles xmlns:w=\"{W}\" {styleRootAttributes}>{styles}</w:styles>");
        }
        return stream.ToArray();
    }
    private static TextDocument Read(byte[] bytes) => DocxReader.Read(new MemoryStream(bytes));
    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray();
    }
    private static XDocument Xml(byte[] bytes, string path)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var stream = archive.GetEntry(path)!.Open(); return XDocument.Load(stream);
    }
    private static string? DirectLine(byte[] bytes) => (string?)Xml(bytes, "word/document.xml").Root!.Element(W + "body")!
        .Element(W + "p")!.Element(W + "pPr")?.Element(W + "spacing")?.Attribute(W + "line");
}
