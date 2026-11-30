using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed partial class LineSpacingPresenceRoundTripTests
{
    private static readonly XNamespace Extension = "urn:freew:spacing-source-test";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceDefaultQNameBindingsStayInScopeAndLocalShadowingWins(bool localShadow)
    {
        var local = localShadow ? "xmlns:ext=\"urn:freew:local-binding\"" : "";
        var expected = localShadow ? "urn:freew:local-binding" : "urn:freew:ancestor-binding";
        var defaults = "<w:docDefaults mc:Ignorable=\"ext\" ext:Type=\"ext:Value\" " + local + "/>";
        var input = Package("<w:p>" + Body + "</w:p>", defaults,
            "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" xmlns:ext=\"urn:freew:ancestor-binding\" xmlns:unused=\"urn:freew:unused-parent-binding\"");
        var document = Read(input);
        document.Preserved.DocumentDefaults!.Original!.GetNamespaceOfPrefix("ext").Should().Be((XNamespace)expected);
        var saved = Write(document);
        var actual = Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults")!;
        actual.GetNamespaceOfPrefix("ext").Should().Be((XNamespace)expected);
        var second = Write(Read(saved));
        var third = Write(Read(second));
        second.Should().Equal(saved, "retained QName context must not add declarations on the second save");
        third.Should().Equal(second, "serializer-added parent declarations must not grow on later saves");
        ((string?)actual.Attribute((XNamespace)expected + "Type")).Should().Be("ext:Value");
        document = Read(saved);
        var clone = new PreservedParts(); clone.CopyFrom(document.Preserved);
        clone.DocumentDefaults!.Original!.GetNamespaceOfPrefix("ext").Should().Be((XNamespace)expected);
    }

    [Fact]
    public void NativeDefaultsDoNotAcquireRedundantParentNamespacesOnReopen()
    {
        var native = new TextDocument();
        native.Blocks.Add(new Paragraph("Native namespace stability control."));
        var first = Write(native);
        var second = Write(Read(first));
        var third = Write(Read(second));
        second.Should().Equal(first);
        third.Should().Equal(second);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("<w:docDefaults/>", true)]
    [InlineData("<w:docDefaults><w:rPrDefault/></w:docDefaults>", true)]
    [InlineData("<w:docDefaults><w:pPrDefault/></w:docDefaults>", true)]
    public void ImportedSourceOriginCanBeQueriedWithoutParsingXml(string defaults, bool hasRoot)
    {
        new TextDocument().Preserved.DocumentDefaults.Should().BeNull("a native document has no imported-source snapshot");
        var document = Read(Package("<w:p>" + Body + "</w:p>", defaults));
        document.Preserved.DocumentDefaults.Should().NotBeNull();
        document.Preserved.DocumentDefaults!.HasSourceRoot.Should().Be(hasRoot);
        var clone = new TextDocument(); DocumentModelCloner.CopyShellBase(document, clone);
        clone.Preserved.DocumentDefaults!.HasSourceRoot.Should().Be(hasRoot);
    }

    [Fact]
    public void BareShellClonePreservesImportedAbsentDefaultRoot()
    {
        var source = Read(Package("<w:p>" + Body + "</w:p>", ""));
        var clone = new TextDocument();
        DocumentModelCloner.CopyShellBase(source, clone);
        clone.Blocks.AddRange(DocumentModelCloner.CloneBlocks(source, RevisionClonePolicy.Preserve));
        var saved = Write(clone);
        Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults").Should().BeNull();
        Read(saved).UseWordApplicationDefaultLineSpacing.Should().BeTrue();
    }

    [Fact]
    public void DefaultSourceSnapshotDeepCopiesUnknownXmlAndLeavesPackageCapabilitiesUnchanged()
    {
        var source = Read(Package("<w:p>" + Body + "</w:p>", ExtendedDefaults));
        var copy = new PreservedParts(); copy.CopyFrom(source.Preserved);
        var original = source.Preserved.DocumentDefaults!; var cloned = copy.DocumentDefaults!;
        cloned.Should().NotBeSameAs(original);
        cloned.Original.Should().NotBeSameAs(original.Original);
        cloned.RunProjection.Should().NotBeSameAs(original.RunProjection);
        cloned.ParagraphProjection.Should().NotBeSameAs(original.ParagraphProjection);
        cloned.Original!.SetAttributeValue(Extension + "root", "changed-copy");
        ((string?)original.Original!.Attribute(Extension + "root")).Should().Be("retained");
        source.Preserved.IsEmpty.Should().BeTrue("source bookkeeping must not create a preserved-package conversion warning");
    }

    [Fact]
    public void DefaultRootParagraphDeclarationsAndUnknownXmlSurviveKnownRunNormalization()
    {
        var input = Package("<w:p>" + Body + "</w:p>", ExtendedDefaults);
        var expected = Xml(input, "word/styles.xml").Root!.Element(W + "docDefaults")!;
        var document = Read(input);
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document);
            var actual = Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults")!;
            XNode.DeepEquals(expected.Element(W + "pPrDefault"), actual.Element(W + "pPrDefault")).Should().BeTrue();
            ((string?)actual.Attribute(Extension + "root")).Should().Be("retained");
            XNode.DeepEquals(expected.Element(Extension + "rootChild"), actual.Element(Extension + "rootChild")).Should().BeTrue();
            var run = actual.Element(W + "rPrDefault")!.Element(W + "rPr")!;
            run.Element(Extension + "runChild").Should().NotBeNull();
            ((string?)run.Element(W + "rFonts")!.Attribute(Extension + "font")).Should().Be("retained");
            ((string?)run.Element(W + "sz")!.Attribute(Extension + "size")).Should().Be("retained");
            run.Element(W + "szCs").Should().NotBeNull("the established known-run normalization is retained");
            DirectLine(saved).Should().BeNull(); document = Read(saved);
        }
    }

    [Fact]
    public void ChangedKnownDefaultPropertiesOverlayWithoutDroppingUnknownXml()
    {
        var document = Read(Package("<w:p>" + Body + "</w:p>", ExtendedDefaults));
        document.DefaultParagraph = document.DefaultParagraph with { LineSpacing = 1.15, LineSpacingIsSet = true };
        document.DefaultRun = document.DefaultRun with { FontSizePt = 14 };
        for (var pass = 0; pass < 2; pass++)
        {
            var saved = Write(document); var root = Xml(saved, "word/styles.xml").Root!.Element(W + "docDefaults")!;
            ((string?)root.Attribute(Extension + "root")).Should().Be("retained");
            root.Element(Extension + "rootChild").Should().NotBeNull();
            var run = root.Element(W + "rPrDefault")!.Element(W + "rPr")!;
            ((string?)run.Element(W + "sz")!.Attribute(W + "val")).Should().Be("28");
            run.Element(Extension + "runChild").Should().NotBeNull();
            var paragraph = root.Element(W + "pPrDefault")!.Element(W + "pPr")!;
            paragraph.Element(Extension + "paragraphChild").Should().NotBeNull();
            var spacing = paragraph.Element(W + "spacing")!;
            ((string?)spacing.Attribute(W + "line")).Should().Be("276");
            ((string?)spacing.Attribute(Extension + "spacing")).Should().Be("retained");
            document = Read(saved);
        }
    }

    [Fact]
    public void KnownDefaultFontEditKeepsLegacyLiteralProjectionAndUnknownAttributes()
    {
        var defaults = "<w:docDefaults xmlns:ext=\"urn:freew:spacing-source-test\"><w:rPrDefault><w:rPr><w:rFonts w:asciiTheme=\"minorHAnsi\" w:hAnsiTheme=\"minorHAnsi\" ext:retained=\"yes\"/><w:sz w:val=\"24\"/></w:rPr></w:rPrDefault></w:docDefaults>";
        var document = Read(Package("<w:p>" + Body + "</w:p>", defaults));
        document.DefaultRun = document.DefaultRun with { FontFamily = "Arial" };
        var saved = Write(document);
        var fonts = Xml(saved, "word/styles.xml").Descendants(W + "rFonts").Single();
        ((string?)fonts.Attribute(W + "ascii")).Should().Be("Arial");
        fonts.Attribute(W + "asciiTheme").Should().BeNull();
        ((string?)fonts.Attribute(Extension + "retained")).Should().Be("yes");
        Read(saved).DefaultRun.FontFamily.Should().Be("Arial");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsafeRemovalOfAnExtendedDefaultPropertyIsRejectedBeforeWriting(bool filePath)
    {
        var defaults = "<w:docDefaults xmlns:ext=\"urn:freew:spacing-source-test\"><w:rPrDefault><w:rPr><w:color w:val=\"FF0000\" ext:retained=\"yes\"/></w:rPr></w:rPrDefault></w:docDefaults>";
        var document = Read(Package("<w:p>" + Body + "</w:p>", defaults));
        document.DefaultRun = document.DefaultRun with { ColorHex = null };
        var sentinel = new byte[] { 11, 22, 33 };
        if (filePath)
        {
            var directory = Path.Combine(Path.GetTempPath(), "freew-default-source-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory); var path = Path.Combine(directory, "control.docx");
            try
            {
                File.WriteAllBytes(path, sentinel);
                Action save = () => DocxWriter.Write(document, path);
                save.Should().Throw<InvalidDataException>().WithMessage("*preserved document-default property*");
                File.ReadAllBytes(path).Should().Equal(sentinel);
            }
            finally { Directory.Delete(directory, true); }
        }
        else
        {
            using var stream = new MemoryStream(); stream.Write(sentinel);
            Action save = () => DocxWriter.Write(document, stream);
            save.Should().Throw<InvalidDataException>().WithMessage("*preserved document-default property*");
            stream.ToArray().Should().Equal(sentinel);
        }
    }

    [Fact]
    public void CloneAndUnrelatedFormattingUndoKeepInheritedLineOmitted()
    {
        var document = Read(Package("<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr>" + Body + "</w:p>", Defaults(240)));
        var paragraph = (Paragraph)document.Blocks[0]; var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
        clone.Formatting.InheritedLineSpacing.HasValue.Should().BeTrue();
        clone.Formatting.InheritedLineSpacing.Matches(clone.Formatting).Should().BeTrue();
        document.Blocks[0] = clone; var before = Write(document); var context = new LifecycleContext(document);
        var command = new SetParagraphFormattingCommand(0, clone.Formatting with { Alignment = TextAlignment.Right });
        command.HasEffect(context).Should().BeTrue(); command.Apply(context);
        DirectLine(Write(document)).Should().BeNull(); command.Revert(context);
        Write(document).Should().Equal(before);
    }

    [Theory]
    [InlineData("exact", LineSpacingRule.Exact)]
    [InlineData("atLeast", LineSpacingRule.AtLeast)]
    public void InheritedPointRuleStaysOmittedUntilItsValueChanges(string token, LineSpacingRule rule)
    {
        var defaults = $"<w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:line=\"360\" w:lineRule=\"{token}\"/></w:pPr></w:pPrDefault></w:docDefaults>";
        var document = Read(Package("<w:p><w:pPr/>" + Body + "</w:p>", defaults));
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting.LineRule.Should().Be(rule); paragraph.Formatting.LineHeightPt.Should().Be(18);
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse(); DirectLine(Write(document)).Should().BeNull();
        paragraph.Formatting = paragraph.Formatting with { LineHeightPt = 24 };
        DirectLine(Write(document)).Should().Be("480");
    }

    private const string ExtendedDefaults = """
        <w:docDefaults xmlns:ext="urn:freew:spacing-source-test" ext:root="retained">
          <w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" ext:font="retained"/><w:sz w:val="24" ext:size="retained"/><ext:runChild/></w:rPr></w:rPrDefault>
          <w:pPrDefault><w:pPr><w:spacing w:line="240" w:lineRule="auto" ext:spacing="retained"/><ext:paragraphChild/></w:pPr></w:pPrDefault>
          <ext:rootChild/>
        </w:docDefaults>
        """;

    private sealed class LifecycleContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
