using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    private static DocxFileAdapter PreservingAdapter() =>
        DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);

    private static string OpaqueContent(string text = "source") =>
        "<w:sdt><w:sdtContent><w:customXml>" + P(text) + "</w:customXml></w:sdtContent></w:sdt>";

    [Fact]
    public void PreservingProfile_PublicAdapterKeepsSupportedParagraphTableParagraphOrder()
    {
        using var input = SourcePackage(P("before") + T(P("cell")) + P("after"));
        var document = PreservingAdapter().Load(input);

        document.Header!.HasOrderedBlocks.Should().BeTrue();
        document.Header.OrderedBlocks!.Select(block => block.GetType())
            .Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        document.Header.Paragraphs[0].Runs[0].Text = "changed";
        using var output = new MemoryStream();
        PreservingAdapter().Save(document, output);
        output.Position = 0;
        PreservingAdapter().Load(output).Header!.Paragraphs.Select(p => p.PlainText)
            .Should().Equal("changed", "cell", "after");
    }

    [Fact]
    public void PreservingProfile_UnsupportedStoryRetainsWholeRootAndLocalRelationshipClosureOnBodyEdit()
    {
        var graph = SourceGraph();
        using var input = SourcePackage(OpaqueContent(), graph);
        var sourceRoot = ReadEntry(input, "word/header1.xml");

        var document = PreservingAdapter().Load(input);
        document.Header!.IsReadOnly.Should().BeTrue();
        document.Header.HasContent.Should().BeTrue();
        document.Header.Paragraphs.Should().BeEmpty("source-only preservation supplies no editable/display projection");
        document.Header.OriginalSource!.PartName.Should().Be("/word/header1.xml");
        document.Preserved.Parts.Should().Contain(part => part.PartName == "/word/header1.xml");
        document.Blocks.Add(new Paragraph("body edit"));
        using var output = new MemoryStream();
        PreservingAdapter().Save(document, output);

        ReadEntry(output, "word/header1.xml").Should().Equal(sourceRoot);
        foreach (var pair in graph)
            ReadEntry(output, pair.Key).Should().Equal(pair.Value);
        output.Position = 0;
        using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        archive.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void PreservingProfile_NewModeledHeaderCannotOverwriteAPreservedHeaderPart()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var sourceRoot = ReadEntry(input, "word/header1.xml");
        var document = PreservingAdapter().Load(input);
        var source = document.Header!;
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("new editable header")]);
        document.FirstHeader = source;
        using var output = new MemoryStream();

        PreservingAdapter().Save(document, output);

        ReadEntry(output, "word/header1.xml").Should().Equal(sourceRoot);
        output.Position = 0;
        var read = PreservingAdapter().Load(output);
        read.Header!.PlainText.Should().Be("new editable header");
        read.FirstHeader.Should().NotBeNull("an inactive source-owned first-page slot must remain attached");
    }

    [Fact]
    public void PreservingProfile_DefaultAndStrictMigrationReadersRetainTheirExistingModes()
    {
        using var legacy = SourcePackage(OpaqueContent());
        new DocxFileAdapter().Load(legacy).Header!.HasOrderedBlocks.Should().BeFalse();
        using var strict = SourcePackage(OpaqueContent());
        var read = () => DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(strict);
        read.Should().Throw<OrderedHeaderFooterUnsupportedException>();
    }

    [Theory]
    [InlineData("paragraph")]
    [InlineData("table")]
    [InlineData("graph")]
    [InlineData("types")]
    public void PreservingProfile_UnawareProjectionOrSourceGraphEditsFailBeforeAnyTargetOperation(string change)
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var document = PreservingAdapter().Load(input);
        if (change == "paragraph") document.Header!.Paragraphs.Add(new Paragraph("source"));
        else if (change == "table") document.Header!.Table = Table.Create(1, 1);
        else if (change == "graph") document.Preserved.Parts.Single(part => part.PartName == "/word/media/source.png").Bytes[0] ^= 1;
        else document.Preserved.ContentTypeDefaults.Remove("png");
        using var target = new OperationTrackingStream();

        var save = () => PreservingAdapter().Save(document, target);

        save.Should().Throw<HeaderFooterIntegrityException>();
        target.Operations.Should().BeEmpty();
    }

    [Theory]
    [InlineData("privacy")]
    [InlineData("numbering")]
    [InlineData("comments")]
    [InlineData("macro")]
    public void PreservingProfile_UnsupportedPolicyTransformsFailBeforeDestinationAccess(string policy)
    {
        var content = OpaqueContent();
        if (policy == "numbering")
        {
            var root = XElement.Parse("<w:hdr xmlns:w=\"" + W + "\">" + content + "</w:hdr>");
            root.Descendants(W + "p").First().AddFirst(new XElement(W + "pPr",
                new XElement(W + "numPr", new XElement(W + "numId", new XAttribute(W + "val", "1")))));
            content = string.Concat(root.Elements().Select(element => element.ToString()));
        }
        if (policy == "comments") content += "<w:p><w:commentRangeStart w:id=\"1\"/><w:commentRangeEnd w:id=\"1\"/></w:p>";
        var graph = SourceGraph();
        if (policy == "macro")
        {
            graph["word/_rels/header1.xml.rels"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(graph["word/_rels/header1.xml.rels"])
                .Replace("</Relationships>", "<Relationship Id=\"macro\" Type=\"http://schemas.microsoft.com/office/2006/relationships/vbaProject\" Target=\"vbaProject.bin\"/></Relationships>", StringComparison.Ordinal));
            graph["word/vbaProject.bin"] = [9, 8, 7];
        }
        using var input = SourcePackage(content, graph);
        var document = PreservingAdapter().Load(input);
        document.RemovePersonalInformation = policy == "privacy";
        using var target = new OperationTrackingStream();

        var save = () => PreservingAdapter().Save(document, target);

        save.Should().Throw<NotSupportedException>();
        target.Operations.Should().BeEmpty();
    }

    [Fact]
    public void PreservingProfile_CloneKeepsImmutableSnapshotAndIndependentGraphBytes()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var document = PreservingAdapter().Load(input);
        var clone = new TextDocument();
        DocumentModelCloner.CopyShellBase(document, clone);
        clone.Preserved.CopyFrom(document.Preserved);
        clone.Blocks.AddRange(DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve));
        clone.Header = DocumentModelCloner.CloneHeaderFooter(document.Header, RevisionClonePolicy.Preserve);

        clone.Header!.OriginalSource.Should().NotBeSameAs(document.Header!.OriginalSource);
        clone.Header.IsReadOnly.Should().BeTrue();
        clone.Preserved.Parts[0].Bytes.Should().NotBeSameAs(document.Preserved.Parts[0].Bytes);
        using var output = new MemoryStream();
        PreservingAdapter().Save(clone, output);
        clone.Preserved.Parts.Single(part => part.PartName == "/word/media/source.png").Bytes[0] ^= 1;
        using var sourceOutput = new MemoryStream();
        PreservingAdapter().Save(document, sourceOutput);
        ReadEntry(sourceOutput, "word/header1.xml").Should().Equal(ReadEntry(output, "word/header1.xml"));
    }

    [Fact]
    public void PreservingProfile_StrictNamespaceInputRemainsCoherentThroughStrictSave()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph(), strict: true);
        var adapter = DocxFileAdapter.Strict(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);
        var document = adapter.Load(input);
        using var output = new MemoryStream();

        adapter.Save(document, output);

        using var headerStream = new MemoryStream(ReadEntry(output, "word/header1.xml"));
        XDocument.Load(headerStream).Root!.Name.NamespaceName
            .Should().Be("http://purl.oclc.org/ooxml/wordprocessingml/main");
        output.Position = 0;
        adapter.Load(output).Header!.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void PreservingProfile_UnrelatedMacroPartsStillFollowTheNativeTargetDropPolicy()
    {
        var graph = SourceGraph(); graph["word/vbaProject.bin"] = [9, 8, 7];
        using var input = SourcePackage(OpaqueContent(), graph);
        var document = PreservingAdapter().Load(input);
        using var output = new MemoryStream();

        PreservingAdapter().Save(document, output);

        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        zip.GetEntry("word/vbaProject.bin").Should().BeNull();
        zip.GetEntry("word/header1.xml").Should().NotBeNull();
    }

    [Fact]
    public void PreservingProfile_PercentCellWidthsAreSourceOnlyRatherThanRewrittenAsDxa()
    {
        using var input = SourcePackage(T(P("cell")).Replace("<w:tc>",
            "<w:tc><w:tcPr><w:tcW w:type=\"pct\" w:w=\"2500\"/></w:tcPr>", StringComparison.Ordinal));
        var original = ReadEntry(input, "word/header1.xml");

        var document = PreservingAdapter().Load(input);

        document.Header!.IsReadOnly.Should().BeTrue();
        using var output = new MemoryStream();
        PreservingAdapter().Save(document, output);
        ReadEntry(output, "word/header1.xml").Should().Equal(original);
    }

    [Fact]
    public void PreservingProfile_DetachingAnOpaqueOwnerCannotSilentlyLeaveItsSourceAsOrphanData()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var document = PreservingAdapter().Load(input);
        document.Header = new HeaderFooter();
        using var target = new OperationTrackingStream();

        var save = () => PreservingAdapter().Save(document, target);

        save.Should().Throw<HeaderFooterIntegrityException>();
        target.Operations.Should().BeEmpty();
    }

    [Fact]
    public void PreservingProfile_LateBibliographyCleanupCannotLeaveTheOpaqueRelationshipDangling()
    {
        var document = TextDocument.CreateEmpty();
        var parts = new[]
        {
            new PreservedPart("/word/header1.xml", Encoding.UTF8.GetBytes("<w:hdr xmlns:w=\"" + W + "\"/>"),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml"),
            new PreservedPart("/word/_rels/header1.xml.rels", Encoding.UTF8.GetBytes(
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"data\" Type=\"urn:synthetic:opaque\" Target=\"../customXml/item1.xml\"/></Relationships>")),
            new PreservedPart("/customXml/item1.xml", Encoding.UTF8.GetBytes(
                "<b:Sources xmlns:b=\"http://schemas.openxmlformats.org/officeDocument/2006/bibliography\"/>")),
        };
        document.Preserved.Parts.AddRange(parts);
        document.Preserved.ContentTypeDefaults["rels"] = "application/vnd.openxmlformats-package.relationships+xml";
        document.Preserved.ContentTypeDefaults["xml"] = "application/xml";
        document.Header = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(parts[0].PartName,
            "Unsupported", parts, requiredContentTypeDefaults: document.Preserved.ContentTypeDefaults));
        document.Header.OriginalSource!.MatchesParts(document.Preserved.Parts, document.Preserved.ContentTypeDefaults)
            .Should().BeTrue("the source graph is intact before the writer applies its cleanup policy");
        using var target = new OperationTrackingStream();

        var save = () => PreservingAdapter().Save(document, target);

        save.Should().Throw<HeaderFooterIntegrityException>();
        target.Operations.Should().BeEmpty();
        var directory = Path.Combine(Path.GetTempPath(), "freew-late-source-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "existing.docx");
            File.WriteAllBytes(path, [4, 3, 2, 1]);
            var savePath = () => DocxWriter.Write(document, path);
            savePath.Should().Throw<HeaderFooterIntegrityException>();
            File.ReadAllBytes(path).Should().Equal(4, 3, 2, 1);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void PreservingProfile_SourcePolicyRefusalCannotTruncateAnExistingPath()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var document = PreservingAdapter().Load(input);
        document.Header!.Paragraphs.Add(new Paragraph("source"));
        var directory = Path.Combine(Path.GetTempPath(), "freew-source-path-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "existing.docx");
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            var save = () => DocxWriter.Write(document, path);
            save.Should().Throw<HeaderFooterIntegrityException>();
            File.ReadAllBytes(path).Should().Equal(1, 2, 3, 4);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("Header", "header", "default")]
    [InlineData("Footer", "footer", "default")]
    [InlineData("EvenHeader", "header", "even")]
    [InlineData("EvenFooter", "footer", "even")]
    [InlineData("FirstHeader", "header", "first")]
    [InlineData("FirstFooter", "footer", "first")]
    public void PreservingProfile_EverySourceSlotSurvivesEvenWhenItsPageFlagIsInactive(string slot, string kind, string type)
    {
        var graph = SourceGraph();
        using var baseline = SourcePackage(OpaqueContent());
        graph["[Content_Types].xml"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ReadEntry(baseline, "[Content_Types].xml"))
            .Replace("wordprocessingml.header+xml", "wordprocessingml." + kind + "+xml", StringComparison.Ordinal));
        graph["word/header1.xml"] = Encoding.UTF8.GetBytes("<w:" + (kind == "header" ? "hdr" : "ftr") + " xmlns:w=\"" + W + "\">"
            + OpaqueContent() + "</w:" + (kind == "header" ? "hdr" : "ftr") + ">");
        graph["word/_rels/document.xml.rels"] = Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"header\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/"
            + kind + "\" Target=\"header1.xml\"/></Relationships>");
        graph["word/document.xml"] = Encoding.UTF8.GetBytes("<w:document xmlns:w=\"" + W + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>"
            + P("body") + "<w:sectPr><w:" + kind + "Reference w:type=\"" + type + "\" r:id=\"header\"/></w:sectPr></w:body></w:document>");
        using var input = SourcePackage(OpaqueContent(), graph);
        var document = PreservingAdapter().Load(input);
        SourceSlot(document, slot)!.OriginalSource.Should().NotBeNull();
        document.Page.DifferentFirstPage.Should().BeFalse();
        document.Page.DifferentOddEvenPages.Should().BeFalse();
        using var output = new MemoryStream();

        PreservingAdapter().Save(document, output);

        ReadEntry(output, "word/header1.xml").Should().Equal(graph["word/header1.xml"]);
        output.Position = 0;
        SourceSlot(PreservingAdapter().Load(output), slot)!.OriginalSource.Should().NotBeNull();
    }

    [Fact]
    public void PreservingProfile_NestedPartDirectoriesAndReachableCycleKeepTheirOriginalPaths()
    {
        var graph = SourceGraph();
        using var baseline = SourcePackage(OpaqueContent());
        graph["[Content_Types].xml"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ReadEntry(baseline, "[Content_Types].xml"))
            .Replace("/word/header1.xml", "/word/stories/source.xml", StringComparison.Ordinal));
        graph["word/_rels/document.xml.rels"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ReadEntry(baseline, "word/_rels/document.xml.rels"))
            .Replace("header1.xml", "stories/source.xml", StringComparison.Ordinal));
        graph["word/stories/source.xml"] = ReadEntry(baseline, "word/header1.xml");
        graph["word/stories/_rels/source.xml.rels"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(graph["word/_rels/header1.xml.rels"])
            .Replace("media/source.png", "../media/source.png", StringComparison.Ordinal));
        graph.Remove("word/_rels/header1.xml.rels");
        graph["word/media/_rels/source.png.rels"] = Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"cycle\" Type=\"urn:synthetic:cycle\" Target=\"../stories/source.xml\"/></Relationships>");
        using var input = SourcePackage(OpaqueContent(), graph);
        var document = PreservingAdapter().Load(input);
        document.Header!.OriginalSource!.PartName.Should().Be("/word/stories/source.xml");
        using var output = new MemoryStream();

        PreservingAdapter().Save(document, output);

        foreach (var name in new[] { "word/stories/source.xml", "word/stories/_rels/source.xml.rels", "word/media/source.png", "word/media/_rels/source.png.rels" })
            ReadEntry(output, name).Should().Equal(graph[name]);
        output.Position = 0;
        PreservingAdapter().Load(output).Header!.IsReadOnly.Should().BeTrue();
    }

    private static HeaderFooter? SourceSlot(TextDocument document, string slot) => slot switch
    {
        "Header" => document.Header, "Footer" => document.Footer,
        "FirstHeader" => document.FirstHeader, "FirstFooter" => document.FirstFooter,
        "EvenHeader" => document.EvenHeader, "EvenFooter" => document.EvenFooter,
        _ => null,
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreservingProfile_ModeledMediaCannotChangeAnOpaquePartsDeclaredContentType(bool conflictingImage)
    {
        var document = TextDocument.CreateEmpty();
        var parts = new[]
        {
            new PreservedPart("/word/header1.xml", Encoding.UTF8.GetBytes("<w:hdr xmlns:w=\"" + W + "\"/>"),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml"),
            new PreservedPart("/word/_rels/header1.xml.rels", Encoding.UTF8.GetBytes(
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"opaque\" Type=\"urn:synthetic:opaque\" Target=\"media/source.png\"/></Relationships>")),
            // The extension is arbitrary for this unknown data part; its declared MIME type owns its meaning.
            new PreservedPart("/word/media/source.png", [7, 8, 9]),
        };
        document.Preserved.Parts.AddRange(parts);
        document.Preserved.ContentTypeDefaults["rels"] = "application/vnd.openxmlformats-package.relationships+xml";
        document.Preserved.ContentTypeDefaults["png"] = "application/octet-stream";
        document.Header = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(parts[0].PartName,
            "Unsupported", parts, requiredContentTypeDefaults: document.Preserved.ContentTypeDefaults));
        if (conflictingImage)
            document.Paragraphs.Single().Runs.Add(Run.FromImage(new InlineImage(SourceGraph()["word/media/source.png"], 10, 10, ImageFormat.Png)));

        if (conflictingImage)
        {
            using var target = new OperationTrackingStream();
            var save = () => PreservingAdapter().Save(document, target);
            save.Should().Throw<NotSupportedException>();
            target.Operations.Should().BeEmpty();
        }
        else
        {
            using var output = new MemoryStream();
            PreservingAdapter().Save(document, output);
            ReadEntry(output, "word/media/source.png").Should().Equal(7, 8, 9);
        }
    }

    private static Dictionary<string, byte[]> SourceGraph() => new()
    {
        ["word/_rels/header1.xml.rels"] = Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"sourceImage\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/source.png\"/>"
            + "<Relationship Id=\"sourceLink\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.invalid/source\" TargetMode=\"External\"/>"
            + "</Relationships>"),
        ["word/media/source.png"] = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGD4DwABBAEAX+XDSwAAAABJRU5ErkJggg=="),
    };

    private static byte[] ReadEntry(MemoryStream package, string name)
    {
        package.Position = 0;
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = zip.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        package.Position = 0;
        return bytes.ToArray();
    }
}
