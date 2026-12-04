using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNativeThemeResourceTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    // Existing generic 1x1 PNG fixture, also used by OrderedHeaderFooterDocxMetadataTests.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a5xkAAAAASUVORK5CYII=");
    private const string ImageType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";

    [Theory]
    [InlineData("word/theme/theme1.xml")]
    [InlineData("word/native/themes/source.xml")]
    public void TextureFillKeepsOwnRelationshipsBytesTypesAndTransitiveResourcesAcrossTwoSaves(string sourcePart)
    {
        var source = Read(Native(sourcePart, "source"));
        var original = source.Theme;
        var first = Write(source);
        AssertTexture(first, "source");
        var second = Write(Read(first));
        AssertTexture(second, "source");
        source.Theme.Should().BeSameAs(original);
        source.Theme.NativeThemePartName.Should().Be("/" + sourcePart);
    }

    [Fact]
    public void TextureGraphRenamesACollidingUnrelatedPartWithoutOverwritingEitherPayload()
    {
        var source = Read(Native("word/theme/theme1.xml", "source"));
        var unrelated = Encoding.UTF8.GetBytes("unrelated payload");
        source.Preserved.Parts.Add(new PreservedPart("/word/media/texture.png", unrelated, "application/octet-stream"));
        var bytes = Write(source);
        AssertTexture(bytes, "source");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Bytes(zip, "word/media/texture.png").Should().Equal(unrelated);
        var themeRels = Xml(zip, "word/theme/_rels/theme1.xml.rels");
        var texture = themeRels.Root!.Elements(OpcRelationships.Namespace + "Relationship").Single(item => (string?)item.Attribute("Id") == "texture-source");
        OpcPathHelper.ResolveRelationshipTargetZipPath("word/theme", texture.Attribute("Target")!.Value).Should().NotBe("word/media/texture.png");
        zip.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void ApplyingColorsRetainsTheTargetsTextureGraphRatherThanTheSourcesEffectsAndResources()
    {
        var source = Read(Native("word/native/themes/source.xml", "source"));
        var target = Read(Native("word/target/native.xml", "target"));
        source.Theme = source.Theme with { PrimaryColorHex = "#AABBCC" };
        var targetResources = target.Theme.NativeResources;
        var targetOrigin = target.Theme.NativeThemePartName;
        DocumentTheme.ApplyColors(target, source.Theme);
        target.Theme.PrimaryColorHex.Should().Be("#AABBCC");
        target.Theme.NativeThemePartName.Should().Be(targetOrigin);
        target.Theme.NativeResources.Should().BeSameAs(targetResources);
        AssertTexture(Write(target), "target");
        AssertTexture(Write(source), "source");
    }

    [Fact]
    public void ApplyingFullImportedThemeCarriesAnIndependentGraphAndDefensiveByteExposures()
    {
        var source = Read(Native("word/native/themes/source.xml", "source"));
        var target = TextDocument.CreateEmpty();
        DocumentTheme.Apply(target, source.Theme);
        target.Theme.NativeResources.Should().NotBeSameAs(source.Theme.NativeResources);
        var sourceImage = source.Theme.NativeResources.Single(part => part.PartName.EndsWith("texture.png", StringComparison.Ordinal));
        var targetImage = target.Theme.NativeResources.Single(part => part.PartName.EndsWith("texture.png", StringComparison.Ordinal));
        targetImage.Should().NotBeSameAs(sourceImage);
        var exposed = targetImage.CopyPart().Bytes;
        exposed[0] ^= 0xFF;
        AssertTexture(Write(target), "source");
        AssertTexture(Write(source), "source");
        target.Theme = target.Theme with { PrimaryColorHex = "#ABCDEF" };
        source.Theme.PrimaryColorHex.Should().NotBe("#ABCDEF");
    }

    [Theory]
    [InlineData("/word/theme/theme1.xml", true)]
    [InlineData("/word/theme/_rels/theme1.xml.rels", true)]
    [InlineData("/word/theme/theme1.xml", false)]
    [InlineData("/word/theme/_rels/theme1.xml.rels", false)]
    public void OccupiedThemeRootRelocatesTheActiveThemeWithoutChangingSourceOrHistory(string collision, bool withResources)
    {
        var source = withResources ? Read(Native("word/theme/theme1.xml", "source")) : Read(Write(TextDocument.CreateEmpty()));
        var originalTheme = source.Theme;
        var bus = new DocumentCommandBus(new Context(source));
        bus.Execute(new DesignCatalogCommand("Theme Colors", document =>
            DocumentTheme.ApplyColors(document, document.Theme with { PrimaryColorHex = "#AABBCC" })));
        var currentTheme = source.Theme;
        var occupied = Occupy(source, collision);
        var first = Write(source);
        Verify(first, "word/theme/theme2.xml");
        Verify(Write(Read(first)), "word/theme/theme2.xml");
        source.Theme.Should().BeSameAs(currentTheme);
        foreach (var part in occupied)
            source.Preserved.Parts.Any(candidate => ReferenceEquals(candidate, part)).Should().BeTrue();
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        bus.Undo().Should().BeTrue(); source.Theme.Should().BeSameAs(originalTheme);
        bus.CanUndo.Should().BeFalse();

        void Verify(byte[] bytes, string active)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            ThemePath(zip).Should().Be(active);
            zip.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
            foreach (var part in occupied)
            {
                Bytes(zip, part.PartName.TrimStart('/')).Should().Equal(part.Bytes);
                ContentType(zip, part.PartName.TrimStart('/')).Should().Be(part.ContentTypeOverride);
            }
            Read(bytes).Theme.PrimaryColorHex.Should().Be("#AABBCC");
            ContentType(zip, active).Should().Be("application/vnd.openxmlformats-officedocument.theme+xml");
            if (withResources) AssertTexture(bytes, "source");
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AllocationSkipsCaseInsensitiveRootAndRelationshipReservations(bool withResources)
    {
        var source = withResources ? Read(Native("word/theme/theme1.xml", "source")) : TextDocument.CreateEmpty();
        Occupy(source, "/word/theme/THEME1.XML");
        Occupy(source, "/word/theme/_rels/theme2.xml.rels");
        var first = Write(source);
        using var zip = new ZipArchive(new MemoryStream(first), ZipArchiveMode.Read);
        ThemePath(zip).Should().Be("word/theme/theme3.xml");
        zip.Entries.Select(entry => entry.FullName.ToUpperInvariant()).Should().OnlyHaveUniqueItems();
        using var second = new ZipArchive(new MemoryStream(Write(Read(first))), ZipArchiveMode.Read);
        ThemePath(second).Should().Be("word/theme/theme3.xml");
        if (withResources) AssertTexture(first, "source");
    }

    [Theory]
    [InlineData("word/theme/theme1.xml")]
    [InlineData("word/native/themes/source.xml")]
    public void RelocatingTheRootRetainsTheOriginalXmlBaseContext(string origin)
    {
        var source = Read(Native(origin, "source"));
        var native = XDocument.Parse(source.Theme.NativeThemeXml!);
        native.Root!.SetAttributeValue(XNamespace.Xml + "base", "theme-assets/");
        source.Theme = source.Theme with { NativeThemeXml = native.ToString(SaveOptions.DisableFormatting) };
        Occupy(source, "/word/theme/theme1.xml");
        var bytes = Write(source);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var active = ThemePath(zip);
        active.Should().Be("word/theme/theme2.xml");
        var expected = new Uri(new Uri("https://example.invalid/" + origin), "theme-assets/").AbsolutePath;
        var basis = (string?)Xml(zip, active).Root!.Attribute(XNamespace.Xml + "base");
        basis.Should().Be(expected);
        source.Theme.NativeThemeXml.Should().Be(native.ToString(SaveOptions.DisableFormatting));
        AssertTexture(bytes, "source");
    }

    [Fact]
    public void AnUnmodelledAliasToModelledStylesDoesNotCreateDuplicatePackageEntries()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Add(new Paragraph("source text"));
        using var input = new ZipArchive(new MemoryStream(Write(document)), ZipArchiveMode.Read);
        var parts = input.Entries.ToDictionary(entry => entry.FullName, entry => Bytes(input, entry.FullName));
        var rels = Parse(parts["word/_rels/document.xml.rels"]);
        rels.Root!.Add(OpcRelationships.CreateRelationship("alias", "urn:freew:test:style-alias", "styles.xml"));
        parts["word/_rels/document.xml.rels"] = Serialize(rels);
        using var fixture = new MemoryStream();
        using (var zip = new ZipArchive(fixture, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var part in parts)
            {
                using var output = zip.CreateEntry(part.Key).Open(); output.Write(part.Value);
            }
        var read = Read(fixture.ToArray());
        var written = Write(read);
        using var result = new ZipArchive(new MemoryStream(written), ZipArchiveMode.Read);
        result.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
        Xml(result, "[Content_Types].xml").Root!.Elements(Ct + "Override")
            .Select(item => (string?)item.Attribute("PartName")).Should().OnlyHaveUniqueItems();
        Read(written).Blocks.OfType<Paragraph>().Should().Contain(paragraph => paragraph.PlainText == "source text");
    }

    private static IReadOnlyList<PreservedPart> Occupy(TextDocument document, string path)
    {
        var isRelationships = path.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);
        var owner = isRelationships ? path.Replace("/_rels/", "/")[..^5] : path;
        var part = new PreservedPart(owner, Encoding.UTF8.GetBytes("<unrelated/>"), "application/xml", "urn:freew:test:unrelated-theme");
        document.Preserved.Parts.Add(part);
        if (!isRelationships) return [part];
        var rels = new PreservedPart(path, Serialize(new XDocument(OpcRelationships.CreateRoot())), "application/vnd.openxmlformats-package.relationships+xml");
        document.Preserved.Parts.Add(rels);
        return [part, rels];
    }

    private static string ThemePath(ZipArchive zip)
    {
        var target = Xml(zip, "word/_rels/document.xml.rels").Root!
            .Elements(OpcRelationships.Namespace + "Relationship")
            .Single(item => item.Attribute("Type")!.Value.EndsWith("/theme", StringComparison.Ordinal)).Attribute("Target")!.Value;
        return OpcPathHelper.ResolveRelationshipTargetZipPath("word", target);
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;

    private static void AssertTexture(byte[] bytes, string label)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var active = ThemePath(zip);
        var root = Xml(zip, active);
        root.Descendants(A + "blip").Select(blip => (string?)blip.Attribute(R + "embed")).Should().Contain("texture-" + label);
        root.Descendants(A + "blip").Select(blip => (string?)blip.Attribute(R + "link")).Should().Contain("external-" + label);
        var rels = Xml(zip, OpcPathHelper.GetRelationshipPartPath(active)).Root!.Elements(OpcRelationships.Namespace + "Relationship").ToArray();
        var image = rels.Single(item => (string?)item.Attribute("Id") == "texture-" + label);
        image.Attribute("Type")!.Value.Should().Be(ImageType);
        var imageName = OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(active), image.Attribute("Target")!.Value);
        Bytes(zip, imageName).Should().Equal(Png);
        ContentType(zip, imageName).Should().Be("image/png");
        var external = rels.Single(item => (string?)item.Attribute("Id") == "external-" + label);
        external.Attribute("TargetMode")!.Value.Should().Be("External");
        external.Attribute("Target")!.Value.Should().Be("https://example.invalid/" + label + ".png");
        var childRels = Xml(zip, OpcPathHelper.GetRelationshipPartPath(imageName)).Root!.Elements(OpcRelationships.Namespace + "Relationship").Single();
        var metadataName = OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(imageName), childRels.Attribute("Target")!.Value);
        Encoding.UTF8.GetString(Bytes(zip, metadataName)).Should().Be("<texture>" + label + "</texture>");
        ContentType(zip, metadataName).Should().Be("application/xml");
    }

    private static byte[] Native(string partName, string label)
    {
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var zip = new ZipArchive(new MemoryStream(Write(TextDocument.CreateEmpty())), ZipArchiveMode.Read))
            foreach (var entry in zip.Entries) parts[entry.FullName] = Bytes(zip, entry.FullName);
        var theme = Parse(parts["word/theme/theme1.xml"]);
        var fills = theme.Root!.Element(A + "themeElements")!.Element(A + "fmtScheme")!.Element(A + "fillStyleLst")!;
        fills.Elements().First().ReplaceWith(new XElement(A + "blipFill",
            new XElement(A + "blip", new XAttribute(R + "embed", "texture-" + label)), new XElement(A + "tile")));
        fills.Elements().Skip(1).First().ReplaceWith(new XElement(A + "blipFill",
            new XElement(A + "blip", new XAttribute(R + "link", "external-" + label)), new XElement(A + "tile")));
        parts.Remove("word/theme/theme1.xml"); parts[partName] = Serialize(theme);
        var documentRels = Parse(parts["word/_rels/document.xml.rels"]);
        documentRels.Root!.Elements(OpcRelationships.Namespace + "Relationship")
            .Single(item => item.Attribute("Type")!.Value.EndsWith("/theme", StringComparison.Ordinal))
            .SetAttributeValue("Target", partName["word/".Length..]);
        parts["word/_rels/document.xml.rels"] = Serialize(documentRels);
        var contentTypes = Parse(parts["[Content_Types].xml"]);
        contentTypes.Root!.Elements(Ct + "Override").Single(item => (string?)item.Attribute("PartName") == "/word/theme/theme1.xml")
            .SetAttributeValue("PartName", "/" + partName);
        if (!contentTypes.Root!.Elements(Ct + "Default").Any(item => (string?)item.Attribute("Extension") == "png"))
            contentTypes.Root.Add(new XElement(Ct + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")));
        parts["[Content_Types].xml"] = Serialize(contentTypes);
        var imageName = OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(partName), "../media/texture.png");
        parts[imageName] = (byte[])Png.Clone();
        var rootRels = new XDocument(OpcRelationships.CreateRoot());
        rootRels.Root!.Add(OpcRelationships.CreateRelationship("texture-" + label, ImageType, "../media/texture.png"));
        var external = OpcRelationships.CreateRelationship("external-" + label, ImageType, "https://example.invalid/" + label + ".png");
        external.SetAttributeValue("TargetMode", "External"); rootRels.Root!.Add(external);
        parts[OpcPathHelper.GetRelationshipPartPath(partName)] = Serialize(rootRels);
        var nested = new XDocument(OpcRelationships.CreateRoot());
        nested.Root!.Add(OpcRelationships.CreateRelationship("metadata", "urn:freew:test:texture-metadata", "meta/info.xml"));
        parts[OpcPathHelper.GetRelationshipPartPath(imageName)] = Serialize(nested);
        var info = OpcPathHelper.ResolveRelationshipTargetZipPath(OpcPathHelper.GetDirectoryName(imageName), "meta/info.xml");
        parts[info] = Encoding.UTF8.GetBytes("<texture>" + label + "</texture>");
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var part in parts)
            {
                using var stream = zip.CreateEntry(part.Key).Open(); stream.Write(part.Value);
            }
        return output.ToArray();
    }

    private static string ContentType(ZipArchive zip, string name)
    {
        var root = Xml(zip, "[Content_Types].xml").Root!;
        return (string?)root.Elements(Ct + "Override").SingleOrDefault(item => (string?)item.Attribute("PartName") == "/" + name)?.Attribute("ContentType")
            ?? root.Elements(Ct + "Default").Single(item => (string?)item.Attribute("Extension") == Path.GetExtension(name).TrimStart('.')).Attribute("ContentType")!.Value;
    }
    private static byte[] Bytes(ZipArchive zip, string name) { using var input = zip.GetEntry(name)!.Open(); using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray(); }
    private static XDocument Xml(ZipArchive zip, string name) { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static XDocument Parse(byte[] bytes) { using var input = new MemoryStream(bytes); return XDocument.Load(input); }
    private static byte[] Serialize(XDocument document) { using var output = new MemoryStream(); document.Save(output, SaveOptions.DisableFormatting); return output.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes); return DocxReader.Read(input); }
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
}
