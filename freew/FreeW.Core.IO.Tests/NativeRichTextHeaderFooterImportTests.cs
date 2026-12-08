using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class NativeRichTextHeaderFooterImportTests
{
    public static IEnumerable<object[]> Slots => Enumerable.Range(0, 6).Select(slot => new object[] { slot });

    [Fact]
    public void SyntheticInputIsSchemaValidAndHasBlankOfficeIdentityMetadata()
    {
        using var input = Fixture();
        using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package)
            .Select(error => $"{error.Part?.Uri}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty();
        package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void StrictOrderedControlAlreadyDecodesTheExactSupportedClass(int slot)
    {
        using var input = Fixture();
        var document = DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input);
        AssertNative(document, slot);
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void DefaultProductionAdapterImportsTheSupportedClassAsNativeOrderedContent(int slot)
    {
        using var input = Fixture();
        var adapter = DocumentFileAdapterCatalog.CreateDefaultAdapters()
            .Single(candidate => candidate.Extension == ".docx" && candidate.FormatName == "Word Document");
        var document = adapter.Load(input);
        AssertNative(document, slot);
    }

    [Theory]
    [InlineData("constructor")]
    [InlineData("docx")]
    [InlineData("docm")]
    [InlineData("dotx")]
    [InlineData("dotm")]
    [InlineData("strict")]
    public void DefaultWordFactoriesRecognizeTheSameNativeClass(string factory)
    {
        using var input = Fixture();
        var adapter = factory switch
        {
            "constructor" => new DocxFileAdapter(), "docx" => DocxFileAdapter.Docx(),
            "docm" => DocxFileAdapter.Docm(), "dotx" => DocxFileAdapter.Dotx(),
            "dotm" => DocxFileAdapter.Dotm(), "strict" => DocxFileAdapter.Strict(),
            _ => throw new ArgumentOutOfRangeException(nameof(factory)),
        };
        var document = adapter.Load(input);
        for (var slot = 0; slot < 6; slot++) AssertNative(document, slot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeWrapperOrderOwnershipAndFixedColumnsSurviveDefaultAndStrictSaveReopen(bool strict)
    {
        using var input = Fixture();
        var document = DocxFileAdapter.Docx().Load(input);
        var adapter = strict ? DocxFileAdapter.Strict() : DocxFileAdapter.Docx();
        using var saved = new MemoryStream();
        adapter.Save(document, saved);
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var xml = archive.GetEntry("word/header1.xml")!.Open();
            XDocument.Load(xml).Root!.Name.NamespaceName.Should().Be(strict
                ? "http://purl.oclc.org/ooxml/wordprocessingml/main" : W.NamespaceName);
        }
        saved.Position = 0;
        var reopened = DocxFileAdapter.Docx().Load(saved);
        reopened.Preserved.SourceDocxConformance.Should().Be(strict
            ? OoxmlDocumentConformance.Strict : OoxmlDocumentConformance.Transitional);
        reopened.Sections[1].HeadersFooters.IsEmpty.Should().BeTrue("the later section inherits by absent references");
        for (var slot = 0; slot < 6; slot++) AssertNative(reopened, slot);
    }

    [Theory]
    [InlineData("static")]
    [InlineData("explicit")]
    [InlineData("catalog")]
    [InlineData("old-snapshot")]
    public void LegacyCallersAndUnmarkedOldSnapshotsDoNotOptIntoPromotion(string caller)
    {
        using var input = Fixture();
        var document = caller switch
        {
            "static" => DocxReader.Read(input),
            "explicit" => DocxFileAdapter.Docx(HeaderFooterImportMode.Legacy).Load(input),
            "catalog" => DocumentFileAdapterCatalog.CreateDefaultAdapters(HeaderFooterImportMode.Legacy)
                .Single(adapter => adapter.Extension == ".docx" && adapter.FormatName == "Word Document").Load(input),
            "old-snapshot" => DocxSnapshotCodec.FileAdapter.Load(input),
            _ => throw new ArgumentOutOfRangeException(nameof(caller)),
        };
        for (var slot = 0; slot < 6; slot++)
        {
            var story = Slot(document.Sections[0].HeadersFooters, slot)!;
            story.HasOrderedBlocks.Should().BeFalse();
            story.OriginalSource.Should().BeNull();
            story.Paragraphs.Select(paragraph => paragraph.PlainText)
                .Should().Equal($"S{slot}Lead", $"S{slot}Left", $"S{slot}Right", $"S{slot}Tail");
        }
    }

    [Theory]
    [InlineData("Legacy")]
    [InlineData("SourceOnlyOpaque")]
    public void ExplicitSnapshotStoryContractWinsOverNativeAdapterRecognition(string contractName)
    {
        using var input = Fixture();
        var contract = Enum.Parse<SnapshotStoryContract>(contractName);
        var profiles = new Dictionary<string, SnapshotStoryProfile>
        {
            ["/word/header1.xml"] = new(contract, HeaderFooterSourceConstraints.None),
        };
        var document = DocxReader.Read(input, new DocxReadOptions(HeaderFooterImportMode.NativeRichTextSubset)
        {
            SnapshotStories = profiles,
        });
        var story = document.Sections[0].HeadersFooters.Header!;
        story.HasOrderedBlocks.Should().BeFalse();
        story.IsReadOnly.Should().Be(contract == SnapshotStoryContract.SourceOnlyOpaque);
        if (story.IsReadOnly)
        {
            story.Paragraphs.Should().BeEmpty();
            story.OriginalSource!.PartName.Should().Be("/word/header1.xml");
        }
        else story.Paragraphs.Should().HaveCount(4);
        AssertNative(document, 1);
        var cloned = DocxSnapshotCodec.Clone(document);
        var clonedStory = cloned.Sections[0].HeadersFooters.Header!;
        clonedStory.HasOrderedBlocks.Should().BeFalse();
        clonedStory.IsReadOnly.Should().Be(story.IsReadOnly);
        if (story.IsReadOnly) clonedStory.OriginalSource!.MatchesParts(cloned.Preserved.Parts,
            cloned.Preserved.ContentTypeDefaults).Should().BeTrue();
        AssertNative(cloned, 1);
    }

    [Theory]
    [InlineData("relationship")]
    [InlineData("part")]
    [InlineData("root")]
    public void NativeDefaultRetainsLegacyMissingReferenceBehaviorRatherThanStrictExceptions(string missing)
    {
        using var input = ChangedPackage(missing == "relationship" ? "word/_rels/document.xml.rels" : "word/header1.xml",
            root =>
            {
                if (missing == "relationship") root.Elements().Single(element => (string?)element.Attribute("Target") == "header1.xml").Remove();
                else root.Name = W + "p";
            }, delete: missing == "part");
        var document = DocxFileAdapter.Docx().Load(input);
        document.Sections[0].HeadersFooters.Header.Should().BeNull();
        AssertNative(document, 1);
        input.Position = 0;
        var strict = () => DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input);
        strict.Should().Throw<OrderedHeaderFooterUnsupportedException>();
    }

    [Theory]
    [InlineData("w14")]
    [InlineData("w14 w15")]
    public void DeclaredButUnusedRootIgnorablePrefixesDoNotMakeAnOtherwiseNativeStoryOpaque(string prefixes)
    {
        using var input = ChangedPackage("word/header1.xml", root =>
        {
            root.SetAttributeValue(XNamespace.Xmlns + "mc", Mc.NamespaceName);
            root.SetAttributeValue(XNamespace.Xmlns + "w14", "urn:freew:test:unused:14");
            root.SetAttributeValue(XNamespace.Xmlns + "w15", "urn:freew:test:unused:15");
            root.SetAttributeValue(Mc + "Ignorable", prefixes);
        });
        var strict = DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(input);
        AssertNative(strict, 0);
        input.Position = 0;
        AssertNative(DocxFileAdapter.Docx().Load(input), 0);
    }

    public static IEnumerable<object[]> NearMisses => new[]
    {
        "data-binding", "doc-part", "nested-wrapper", "duplicate-rich-text", "duplicate-tag", "unknown-control-property",
        "unknown-control-attribute", "unknown-paragraph-property", "unknown-run-attribute", "unknown-paragraph-attribute",
        "duplicate-spacing", "field", "drawing", "autofit", "missing-grid", "grid-width-mismatch", "cell-width-mismatch",
        "missing-cell-width", "merged-cell", "nested-table", "used-ignorable-prefix", "unbound-ignorable-prefix",
        "other-compatibility-directive", "alternate-content", "invalid-lock", "unknown-grid-attribute",
        "duplicate-ignorable-prefix", "reserved-ignorable-prefix", "invalid-ignorable-prefix", "used-ignorable-element",
        "distributed-paragraph", "thai-distributed-paragraph", "complex-script-italic", "triple-border",
        "small-gap-border", "distributed-cell", "cell-interior-border", "border-spacing", "table-look-mask",
        "percent-margin", "automatic-margin", "nil-margin",
    }.Select(value => new object[] { value });

    [Theory]
    [MemberData(nameof(NearMisses))]
    public void UnsupportedNearMissKeepsLegacyDefaultAndWholeSourceOnlyWhenExplicitlyRequested(string mutation)
    {
        using var input = ChangedPackage("word/header1.xml", root => Mutate(root, mutation));
        var currentDocument = DocxFileAdapter.Docx().Load(input);
        var current = currentDocument.Sections[0].HeadersFooters.Header!;
        current.HasOrderedBlocks.Should().BeFalse();
        if (mutation == "drawing")
        {
            // Deliberately incomplete drawing safety input. Default drawing admission now
            // preserves unknown source instead of silently flattening/discarding that payload.
            current.IsReadOnly.Should().BeTrue(); current.Paragraphs.Should().BeEmpty(); current.Table.Should().BeNull();
            current.OriginalSource.Should().NotBeNull();
            current.OriginalSource!.MatchesParts(currentDocument.Preserved.Parts, currentDocument.Preserved.ContentTypeDefaults).Should().BeTrue();
            var originalHeader = Entry(input, "word/header1.xml");
            currentDocument.Preserved.Parts.Single(part => part.PartName == "/word/header1.xml").Bytes.Should().Equal(originalHeader);
            var commands = new DocumentCommandBus(new NativeDrawingContext(currentDocument));
            commands.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
            { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); }));
            using var defaultSaved = new MemoryStream(); DocxFileAdapter.Docx().Save(currentDocument, defaultSaved);
            Entry(defaultSaved, "word/header1.xml").Should().Equal(originalHeader);
            defaultSaved.Position = 0;
            var reopened = DocxFileAdapter.Docx().Load(defaultSaved);
            reopened.Blocks[0].Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
            reopened.Sections[0].HeadersFooters.Header!.OriginalSource.Should().NotBeNull();
            reopened.Sections[0].HeadersFooters.Header!.OriginalSource!.MatchesParts(reopened.Preserved.Parts, reopened.Preserved.ContentTypeDefaults).Should().BeTrue();
        }
        else
        {
            current.OriginalSource.Should().BeNull();
            input.Position = 0;
            var legacy = DocxFileAdapter.Docx(HeaderFooterImportMode.Legacy).Load(input).Sections[0].HeadersFooters.Header!;
            current.Paragraphs.Select(paragraph => paragraph.PlainText)
                .Should().Equal(legacy.Paragraphs.Select(paragraph => paragraph.PlainText));
        }
        input.Position = 0;
        var preserving = DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);
        var document = preserving.Load(input);
        var source = document.Sections[0].HeadersFooters.Header!;
        source.IsReadOnly.Should().BeTrue();
        source.Paragraphs.Should().BeEmpty();
        document.Preserved.Parts.Single(part => part.PartName == "/word/header1.xml").Bytes
            .Should().Equal(Entry(input, "word/header1.xml"));
        using var saved = new MemoryStream();
        if (source.OriginalSource!.Constraints != HeaderFooterSourceConstraints.None)
        {
            var save = () => preserving.Save(document, saved);
            save.Should().Throw<NotSupportedException>("unsupported package-affinity policies remain explicit");
            saved.Length.Should().Be(0);
        }
        else
        {
            preserving.Save(document, saved);
            Entry(saved, "word/header1.xml").Should().Equal(Entry(input, "word/header1.xml"));
        }
    }

    [Theory]
    [InlineData("keepNext", false)]
    [InlineData("keepLines", false)]
    [InlineData("pageBreakBefore", false)]
    [InlineData("bCs", true)]
    [InlineData("dstrike", true)]
    [InlineData("vanish", true)]
    [InlineData("webHidden", true)]
    [InlineData("rtl", true)]
    [InlineData("highlight", true)]
    public void UnrepresentedExplicitOffOverInheritedOnDoesNotEnterNativeEditing(string property, bool runProperty)
    {
        using var first = ChangedPackage("word/header1.xml", root =>
        {
            var parent = root.Descendants(W + (runProperty ? "rPr" : "pPr")).First();
            var reset = new XElement(W + property, new XAttribute(W + "val", property == "highlight" ? "none" : "0"));
            if (runProperty)
            {
                if (property is "rtl" or "highlight") parent.Add(reset);
                else parent.Element(W + "rFonts")!.AddAfterSelf(reset);
            }
            else parent.AddFirst(reset);
        });
        using var input = ChangedPackage(first, "word/styles.xml", root =>
        {
            var normal = root.Elements(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "Normal");
            normal.Add(new XElement(W + (runProperty ? "rPr" : "pPr"), new XElement(W + property,
                property == "highlight" ? new XAttribute(W + "val", "yellow") : null)));
        });
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var source = zip.GetEntry("word/header1.xml")!.Open();
            XDocument.Load(source).Descendants(W + property).Single().Attribute(W + "val")!.Value.Should().Be(property == "highlight" ? "none" : "0");
            using var styles = zip.GetEntry("word/styles.xml")!.Open();
            XDocument.Load(styles).Descendants(W + "style").Single().Descendants(W + property).Should().ContainSingle();
        }
        input.Position = 0;
        DocxFileAdapter.Docx().Load(input).Sections[0].HeadersFooters.Header!.HasOrderedBlocks.Should().BeFalse();
    }

    [Theory]
    [InlineData("b", true)]
    [InlineData("i", true)]
    [InlineData("strike", true)]
    [InlineData("caps", true)]
    [InlineData("smallCaps", true)]
    [InlineData("widowControl", false)]
    [InlineData("contextualSpacing", false)]
    public void RepresentedExplicitOffControlsRemainNativeRatherThanRejectingEveryReset(string property, bool runProperty)
    {
        using var input = ChangedPackage("word/header1.xml", root =>
        {
            var parent = root.Descendants(W + (runProperty ? "rPr" : "pPr")).First();
            var reset = new XElement(W + property, new XAttribute(W + "val", "0"));
            if (runProperty) parent.Element(W + "rFonts")!.AddAfterSelf(reset);
            else if (property == "contextualSpacing") parent.Add(reset);
            else parent.AddFirst(reset);
        });
        using (var package = WordprocessingDocument.Open(input, false))
            new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Should().BeEmpty();
        input.Position = 0;
        AssertNative(DocxFileAdapter.Docx().Load(input), 0);
    }

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private static void Mutate(XElement root, string mutation)
    {
        var wrapper = root.Element(W + "sdt")!;
        var properties = wrapper.Element(W + "sdtPr")!;
        var content = wrapper.Element(W + "sdtContent")!;
        var table = content.Element(W + "tbl")!;
        var paragraph = content.Element(W + "p")!;
        var run = paragraph.Element(W + "r")!;
        switch (mutation)
        {
            case "percent-margin": case "automatic-margin": case "nil-margin":
                var margin = table.Element(W + "tblPr")!.Element(W + "tblCellMar")!.Element(W + "left")!;
                margin.SetAttributeValue(W + "type", mutation == "percent-margin" ? "pct" : mutation == "automatic-margin" ? "auto" : "nil");
                margin.SetAttributeValue(W + "w", "120"); break;
            case "complex-script-italic": run.Element(W + "rPr")!.Add(new XElement(W + "iCs")); run.Element(W + "t")!.Value = "مرحبا"; break;
            case "triple-border": table.Descendants(W + "top").First().SetAttributeValue(W + "val", "triple"); break;
            case "small-gap-border": table.Descendants(W + "top").First().SetAttributeValue(W + "val", "dashSmallGap"); break;
            case "distributed-cell": table.Descendants(W + "tcPr").First().Add(new XElement(W + "vAlign", new XAttribute(W + "val", "both"))); break;
            case "cell-interior-border": table.Descendants(W + "tcPr").First().Add(new XElement(W + "tcBorders", new XElement(W + "insideH", new XAttribute(W + "val", "double")))); break;
            case "border-spacing": table.Descendants(W + "top").First().SetAttributeValue(W + "space", "6"); break;
            case "table-look-mask": table.Element(W + "tblPr")!.Add(new XElement(W + "tblLook", new XAttribute(W + "val", "04A0"))); break;
            case "distributed-paragraph": paragraph.Element(W + "pPr")!.Add(new XElement(W + "jc", new XAttribute(W + "val", "distribute"))); break;
            case "thai-distributed-paragraph": paragraph.Element(W + "pPr")!.Add(new XElement(W + "jc", new XAttribute(W + "val", "thaiDistribute"))); break;
            case "data-binding": properties.Add(new XElement(W + "dataBinding", new XAttribute(W + "xpath", "/sample"))); break;
            case "doc-part": properties.Add(new XElement(W + "docPartObj")); break;
            case "nested-wrapper": paragraph.ReplaceWith(new XElement(W + "sdt", new XElement(W + "sdtPr", new XElement(W + "richText")), new XElement(W + "sdtContent", paragraph))); break;
            case "duplicate-rich-text": properties.Add(new XElement(W + "richText")); break;
            case "duplicate-tag": properties.Add(new XElement(properties.Element(W + "tag")!)); break;
            case "unknown-control-property": properties.Add(new XElement(W + "futureControl")); break;
            case "unknown-control-attribute": wrapper.SetAttributeValue(W + "future", "1"); break;
            case "unknown-paragraph-property": paragraph.Element(W + "pPr")!.Add(new XElement(W + "futureProperty")); break;
            case "unknown-run-attribute": run.SetAttributeValue(W + "future", "1"); break;
            case "unknown-paragraph-attribute": paragraph.SetAttributeValue(W + "future", "1"); break;
            case "duplicate-spacing": paragraph.Element(W + "pPr")!.Add(new XElement(paragraph.Descendants(W + "spacing").Single())); break;
            case "field": run.AddAfterSelf(new XElement(W + "fldSimple", new XAttribute(W + "instr", "PAGE"), new XElement(W + "r", new XElement(W + "t", "7")))); break;
            case "drawing": run.Add(new XElement(W + "drawing")); break;
            case "autofit": table.Element(W + "tblPr")!.Element(W + "tblLayout")!.SetAttributeValue(W + "type", "autofit"); break;
            case "missing-grid": table.Element(W + "tblGrid")!.Remove(); break;
            case "grid-width-mismatch": table.Descendants(W + "gridCol").First().SetAttributeValue(W + "w", "3599"); break;
            case "cell-width-mismatch": table.Descendants(W + "tcW").First().SetAttributeValue(W + "w", "3599"); break;
            case "missing-cell-width": table.Descendants(W + "tcW").First().Remove(); break;
            case "merged-cell": table.Descendants(W + "tcPr").First().Add(new XElement(W + "vMerge", new XAttribute(W + "val", "restart"))); break;
            case "nested-table": table.Descendants(W + "tc").First().AddFirst(new XElement(table)); break;
            case "used-ignorable-prefix": root.SetAttributeValue(XNamespace.Xmlns + "w14", "urn:freew:test:unused:14"); root.SetAttributeValue(Mc + "Ignorable", "w14"); paragraph.SetAttributeValue(XName.Get("future", "urn:freew:test:unused:14"), "1"); break;
            case "unbound-ignorable-prefix": root.SetAttributeValue(Mc + "Ignorable", "unbound"); break;
            case "duplicate-ignorable-prefix": root.SetAttributeValue(XNamespace.Xmlns + "w14", "urn:freew:test:unused:14"); root.SetAttributeValue(Mc + "Ignorable", "w14 w14"); break;
            case "reserved-ignorable-prefix": root.SetAttributeValue(Mc + "Ignorable", "xmlns"); break;
            case "invalid-ignorable-prefix": root.SetAttributeValue(Mc + "Ignorable", "w14:future"); break;
            case "used-ignorable-element": root.SetAttributeValue(XNamespace.Xmlns + "w14", "urn:freew:test:unused:14"); root.SetAttributeValue(Mc + "Ignorable", "w14"); run.Add(new XElement(XName.Get("future", "urn:freew:test:unused:14"))); break;
            case "other-compatibility-directive": root.SetAttributeValue(XNamespace.Xmlns + "w14", "urn:freew:test:unused:14"); root.SetAttributeValue(Mc + "PreserveElements", "w14:future"); break;
            case "alternate-content": content.Add(new XElement(Mc + "AlternateContent")); break;
            case "invalid-lock": properties.Element(W + "lock")!.SetAttributeValue(W + "val", "futureLock"); break;
            case "unknown-grid-attribute": table.Element(W + "tblGrid")!.SetAttributeValue(W + "future", "1"); break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation));
        }
    }

    private static MemoryStream ChangedPackage(string part, Action<XElement> change, bool delete = false)
    {
        using var input = Fixture();
        return ChangedPackage(input, part, change, delete);
    }

    private static MemoryStream ChangedPackage(Stream input, string part, Action<XElement> change, bool delete = false)
    {
        input.Position = 0;
        var result = new MemoryStream(); input.CopyTo(result); result.Position = 0;
        using (var zip = new ZipArchive(result, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry(part)!;
            XElement root;
            using (var source = entry.Open()) root = XDocument.Load(source).Root!;
            entry.Delete();
            if (!delete)
            {
                change(root);
                using var target = zip.CreateEntry(part).Open();
                new XDocument(root).Save(target);
            }
        }
        result.Position = 0;
        return result;
    }

    private static byte[] Entry(Stream stream, string name)
    {
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var input = zip.GetEntry(name)!.Open();
        using var bytes = new MemoryStream(); input.CopyTo(bytes); return bytes.ToArray();
    }

    private static void AssertNative(TextDocument document, int slot)
    {
        document.Sections.Should().HaveCount(2);
        var story = Slot(document.Sections[0].HeadersFooters, slot)!;
        story.Should().NotBeNull();
        story.HasOrderedBlocks.Should().BeTrue("the supported wrapper must not flatten its table into paragraphs");
        story.OriginalSource.Should().BeNull("this class has a complete native display/edit projection");
        story.IsReadOnly.Should().BeFalse();
        story.EnsureValidStructure();
        var roots = story.OrderedBlocks!;
        roots.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        var wrapper = roots[0].BlockContentControl!;
        wrapper.Should().NotBeNull();
        wrapper.Kind.Should().Be(BlockContentControlKind.RichText);
        wrapper.Tag.Should().Be($"native-group-{slot}");
        wrapper.Alias.Should().Be($"Native group {slot}");
        wrapper.WordMetadata!.Id.Should().Be((1000 + slot).ToString());
        wrapper.LockMode.Should().Be(ContentControlLockMode.Unlocked);
        roots.Should().OnlyContain(block => ReferenceEquals(block.BlockContentControl, wrapper));
        story.Paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal($"S{slot}Lead", $"S{slot}Left", $"S{slot}Right", $"S{slot}Tail");
        var table = (Table)roots[1];
        table.Rows.Should().ContainSingle();
        table.Rows[0].Cells.Should().HaveCount(2);
        story.Paragraphs[1].Should().BeSameAs(table.Rows[0].Cells[0].Paragraphs[0]);
        story.Paragraphs[2].Should().BeSameAs(table.Rows[0].Cells[1].Paragraphs[0]);
    }

    private static HeaderFooter? Slot(SectionHeadersFooters slots, int slot) => slot switch
    {
        0 => slots.Header, 1 => slots.Footer, 2 => slots.EvenHeader, 3 => slots.EvenFooter,
        4 => slots.FirstHeader, 5 => slots.FirstFooter,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    private static Stream Fixture() => File.OpenRead(TestWorkspaceFileLocator.Find("freew", "FreeW.Core.IO.Tests",
        "Fixtures", "NativeHeaderFooterSdt", "unbound-richtext-six-slots.docx"));
    private sealed class NativeDrawingContext(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }

}
