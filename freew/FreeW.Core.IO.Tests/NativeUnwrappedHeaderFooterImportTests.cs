using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class NativeUnwrappedHeaderFooterImportTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SchemaValidUnwrappedFixtureAlreadyHasAnExactStrictOrderedProjection(bool footer)
    {
        using var input = Fixture(footer);
        using (var package = WordprocessingDocument.Open(input, false))
        {
            new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package)
                .Select(error => $"{error.Part?.Uri}: {error.Description}").Should().BeEmpty();
            package.PackageProperties.Creator.Should().BeNullOrEmpty();
            package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
        }
        input.Position = 0;
        AssertDirectSourceXml(input, footer);
        foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
        {
            using var xml = new MemoryStream(Entry(input, name), writable: false);
            XDocument.Load(xml).Descendants().Where(element => element.Name.LocalName is
                "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
        }
        input.Position = 0;
        AssertOrderedGraph(DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input), footer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitLegacyStillProvidesItsHistoricalFlatProjection(bool footer)
    {
        using var input = Fixture(footer);
        var story = Story(DocxFileAdapter.Docx(HeaderFooterImportMode.Legacy).Load(input), footer);
        story.HasOrderedBlocks.Should().BeFalse(); story.Table.Should().BeNull();
        story.OriginalSource.Should().BeNull(); story.IsReadOnly.Should().BeFalse();
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(Texts(footer));
        story.Paragraphs.Should().OnlyContain(paragraph => paragraph.BlockContentControl == null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultProductionCatalogAdmitsTheSameUnwrappedMixedGraph(bool footer)
    {
        using var input = Fixture(footer);
        var adapter = DocumentFileAdapterCatalog.CreateDefaultAdapters()
            .Single(candidate => candidate.Extension == ".docx" && candidate.FormatName == "Word Document");
        AssertOrderedGraph(adapter.Load(input), footer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicDefaultSaveAndFreshDefaultReopenKeepDirectMixedRootsAndAliases(bool footer)
    {
        using var input = Fixture(footer);
        // Establish an admitted, real ordered model independently of the default-reader oracle.
        // This reaches the public save/fresh-open boundary even while default admission is absent.
        var document = DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input);
        AssertOrderedGraph(document, footer);
        var story = Story(document, footer); var roots = story.OrderedBlocks!.ToArray();
        var paragraphs = story.Paragraphs.ToArray(); var table = (Table)roots[1];
        var cells = table.Rows[0].Cells.ToArray(); var runs = paragraphs.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        using var saved = new MemoryStream();
        DocxFileAdapter.Docx().Save(document, saved);
        story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(paragraphs);
        table.Rows[0].Cells.Should().Equal(cells);
        for (var index = 0; index < paragraphs.Length; index++) paragraphs[index].Runs.Should().Equal(runs[index]);
        AssertDirectSourceXml(saved, footer);
        saved.Position = 0;
        AssertOrderedGraph(DocxFileAdapter.Docx().Load(saved), footer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrepresentedComplexScriptItalicDoesNotEnterTheUnwrappedNativeSubset(bool footer)
    {
        using var input = Fixture(footer, unrepresentedItalic: true);
        var current = Story(DocxFileAdapter.Docx().Load(input), footer);
        current.HasOrderedBlocks.Should().BeFalse(); current.OriginalSource.Should().BeNull();
        input.Position = 0;
        var legacy = Story(DocxFileAdapter.Docx(HeaderFooterImportMode.Legacy).Load(input), footer);
        current.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal(legacy.Paragraphs.Select(paragraph => paragraph.PlainText));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedFieldDoesNotAcquireNativeAuthorityAndOpaqueGraphBytesRemainFenced(bool footer)
    {
        using var input = Fixture(footer, unsupportedField: true);
        var defaultStory = Story(DocxFileAdapter.Docx().Load(input), footer);
        defaultStory.HasOrderedBlocks.Should().BeFalse(); defaultStory.OriginalSource.Should().BeNull();
        input.Position = 0;
        var legacyStory = Story(DocxFileAdapter.Docx(HeaderFooterImportMode.Legacy).Load(input), footer);
        defaultStory.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal(legacyStory.Paragraphs.Select(paragraph => paragraph.PlainText));
        input.Position = 0;
        var preserving = DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);
        var document = preserving.Load(input); var story = Story(document, footer);
        story.IsReadOnly.Should().BeTrue(); story.HasOrderedBlocks.Should().BeFalse(); story.Paragraphs.Should().BeEmpty();
        var source = story.OriginalSource.Should().NotBeNull().And.BeOfType<HeaderFooterOriginalSource>().Which;
        source.Constraints.Should().Be(HeaderFooterSourceConstraints.None);
        source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeTrue();
        var graph = source.PartNames.ToDictionary(name => name, name => Entry(input, name.TrimStart('/')));
        document.Blocks.Add(new Paragraph("Owned body change"));
        using var saved = new MemoryStream(); preserving.Save(document, saved);
        foreach (var item in graph) Entry(saved, item.Key.TrimStart('/')).Should().Equal(item.Value);

        var root = document.Preserved.Parts.Single(part => part.PartName == source.PartName);
        var originalByte = root.Bytes[0]; root.Bytes[0] ^= 1;
        try
        {
            source.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults).Should().BeFalse();
            using var refused = new MemoryStream(); refused.Write(new byte[] { 0x50, 0x52, 0x45 }); refused.Position = 1;
            Action save = () => preserving.Save(document, refused);
            save.Should().Throw<HeaderFooterIntegrityException>();
            refused.ToArray().Should().Equal(0x50, 0x52, 0x45); refused.Position.Should().Be(1);
            story.OriginalSource.Should().BeSameAs(source); story.Paragraphs.Should().BeEmpty();
        }
        finally { root.Bytes[0] = originalByte; }
    }

    private static void AssertOrderedGraph(TextDocument document, bool footer)
    {
        document.Sections.Should().HaveCount(2);
        var story = Story(document, footer);
        story.Should().NotBeNull();
        // The baseline's default-reader failures must stop here before later graph/history claims.
        story.HasOrderedBlocks.Should().BeTrue("the same supported p/tbl/p payload needs no rich-text wrapper to retain its table");
        story.OriginalSource.Should().BeNull(); story.IsReadOnly.Should().BeFalse(); story.EnsureValidStructure();
        var roots = story.OrderedBlocks!;
        roots.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        roots.Should().OnlyContain(block => block.BlockContentControl == null && block.BlockCustomXml == null);
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(Texts(footer));
        story.Paragraphs[0].Should().BeSameAs(roots[0]); story.Paragraphs[3].Should().BeSameAs(roots[2]);
        var table = (Table)roots[1]; table.AutoFit.Should().Be(AutoFitMode.Fixed);
        table.PreferredWidthPt.Should().Be(360); table.ColumnWidthsPt.Should().Equal(180, 180);
        table.Rows.Should().ContainSingle(); table.Rows[0].Cells.Should().HaveCount(2);
        table.Rows[0].Cells.Should().OnlyContain(cell => cell.GridSpan == 1 && cell.NestedTables.Count == 0);
        table.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(story.Paragraphs[1]);
        table.Rows[0].Cells[1].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(story.Paragraphs[2]);
        table.Borders.Should().NotBeNull();
        foreach (var border in new[] { table.Borders!.Top, table.Borders.Left, table.Borders.Bottom,
            table.Borders.Right, table.Borders.InsideHorizontal, table.Borders.InsideVertical })
        {
            border.Should().NotBeNull(); border!.Style.Should().Be(BorderLineStyle.Single);
            border.WidthPt.Should().Be(1); border.ColorToken.Should().Be("336699");
        }
        foreach (var paragraph in story.Paragraphs)
        {
            paragraph.Runs.Should().ContainSingle(); paragraph.Runs[0].Formatting.FontFamily.Should().Be("Calibri");
            paragraph.Runs[0].Formatting.FontSizePt.Should().Be(12);
            paragraph.ParagraphFormatRevision.Should().BeNull("tracked pPr admission is a separate scope");
        }
        document.Sections[1].HeadersFooters.IsEmpty.Should().BeTrue("absent references remain inherited, without new storage");
    }

    private static void AssertDirectSourceXml(Stream input, bool footer)
    {
        var root = XDocument.Load(new MemoryStream(Entry(input, Part(footer)), writable: false)).Root!;
        root.Name.Should().Be(W + (footer ? "ftr" : "hdr"));
        root.Elements().Select(element => element.Name).Should().Equal(W + "p", W + "tbl", W + "p");
        root.Descendants(W + "sdt").Should().BeEmpty();
        root.Descendants(W + "pPrChange").Should().BeEmpty();
        root.Element(W + "tbl")!.Element(W + "tblGrid")!.Elements(W + "gridCol")
            .Select(column => (string?)column.Attribute(W + "w")).Should().Equal("3600", "3600");
        root.Descendants(W + "t").Select(text => text.Value).Should().Equal(Texts(footer));
    }
    private static HeaderFooter Story(TextDocument document, bool footer) =>
        (footer ? document.Sections[0].HeadersFooters.Footer : document.Sections[0].HeadersFooters.Header)!;
    private static string[] Texts(bool footer)
    { var prefix = footer ? "S1" : "S0"; return [prefix + "Lead", prefix + "Left", prefix + "Right", prefix + "Tail"]; }
    private static string Part(bool footer) => footer ? "word/footer1.xml" : "word/header1.xml";

    private static MemoryStream Fixture(bool footer, bool unsupportedField = false, bool unrepresentedItalic = false)
    {
        using var input = File.OpenRead(TestWorkspaceFileLocator.Find("freew", "FreeW.Core.IO.Tests", "Fixtures",
            "NativeHeaderFooterSdt", "unbound-richtext-six-slots.docx"));
        var output = new MemoryStream(); input.CopyTo(output); output.Position = 0;
        using (var archive = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry(Part(footer))!; XElement root;
            using (var source = entry.Open()) root = XDocument.Load(source).Root!;
            var wrapper = root.Elements().Should().ContainSingle().Which;
            wrapper.Name.Should().Be(W + "sdt");
            wrapper.Element(W + "sdtPr")!.Element(W + "richText").Should().NotBeNull();
            var blocks = wrapper.Element(W + "sdtContent")!.Elements().Select(element => new XElement(element)).ToArray();
            blocks.Select(element => element.Name).Should().Equal(W + "p", W + "tbl", W + "p");
            root.ReplaceNodes(blocks);
            if (unsupportedField) root.Elements(W + "p").First().Add(new XElement(W + "fldSimple",
                new XAttribute(W + "instr", "PAGE"), new XElement(W + "r", new XElement(W + "t", "1"))));
            if (unrepresentedItalic) root.Descendants(W + "rPr").First().Element(W + "rFonts")!
                .AddAfterSelf(new XElement(W + "iCs"));
            entry.Delete(); using var target = archive.CreateEntry(Part(footer)).Open(); new XDocument(root).Save(target);
        }
        output.Position = 0; return output;
    }
    private static byte[] Entry(Stream input, string name)
    {
        input.Position = 0; using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        using var entry = archive.GetEntry(name)!.Open(); using var bytes = new MemoryStream(); entry.CopyTo(bytes); return bytes.ToArray();
    }
}
