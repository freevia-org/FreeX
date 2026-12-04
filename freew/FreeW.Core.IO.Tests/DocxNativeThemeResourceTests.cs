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
    public void ConflictingWriterOwnedThemeRootIsRefusedBeforeChangingStreamSourceOrHistory(string collision, bool withResources)
    {
        var source = withResources ? Read(Native("word/theme/theme1.xml", "source")) : Read(Write(TextDocument.CreateEmpty()));
        source.Theme.NativeThemeXml.Should().NotBeNull();
        if (withResources) source.Theme.NativeResources.Should().NotBeEmpty();
        else source.Theme.NativeResources.Should().BeEmpty();
        var originalTheme = source.Theme;
        var bus = new DocumentCommandBus(new Context(source));
        bus.Execute(new DesignCatalogCommand("Theme Colors", document =>
            DocumentTheme.ApplyColors(document, document.Theme with { PrimaryColorHex = "#AABBCC" })));
        var currentTheme = source.Theme;
        var unrelated = new PreservedPart(collision, Encoding.UTF8.GetBytes("<unrelated/>"), "application/xml");
        source.Preserved.Parts.Add(unrelated);
        using var output = new MemoryStream(); output.Write(new byte[] { 11, 22, 33 });
        var before = output.ToArray();
        var write = () => DocxWriter.Write(source, output);
        write.Should().Throw<InvalidDataException>();
        output.ToArray().Should().Equal(before);
        source.Theme.Should().BeSameAs(currentTheme);
        source.Preserved.Parts.Any(part => ReferenceEquals(part, unrelated)).Should().BeTrue();
        unrelated.Bytes.Should().Equal(Encoding.UTF8.GetBytes("<unrelated/>"));
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        bus.Undo().Should().BeTrue(); source.Theme.Should().BeSameAs(originalTheme);
        bus.CanUndo.Should().BeFalse();
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;

    private static void AssertTexture(byte[] bytes, string label)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var root = Xml(zip, "word/theme/theme1.xml");
        root.Descendants(A + "blip").Select(blip => (string?)blip.Attribute(R + "embed")).Should().Contain("texture-" + label);
        root.Descendants(A + "blip").Select(blip => (string?)blip.Attribute(R + "link")).Should().Contain("external-" + label);
        var rels = Xml(zip, "word/theme/_rels/theme1.xml.rels").Root!.Elements(OpcRelationships.Namespace + "Relationship").ToArray();
        var image = rels.Single(item => (string?)item.Attribute("Id") == "texture-" + label);
        image.Attribute("Type")!.Value.Should().Be(ImageType);
        var imageName = OpcPathHelper.ResolveRelationshipTargetZipPath("word/theme", image.Attribute("Target")!.Value);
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
