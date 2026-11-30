using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Independent expected XML for the explicitly authored Word2013+ mode15 profile.</summary>
internal static class CurrentCompatibilitySettingsContract
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static XElement CurrentMode() => new(W + "compat", new XElement(W + "compatSetting",
        new XAttribute(W + "name", "compatibilityMode"),
        new XAttribute(W + "uri", "http://schemas.microsoft.com/office/word"),
        new XAttribute(W + "val", "15")));
    public static XDocument WithCurrentMode(XDocument featureSettings)
    {
        var expected = new XDocument(featureSettings); var compat = CurrentMode();
        if (expected.Root!.Element(W + "doNotAutoCompressPictures") is { } following)
            following.AddBeforeSelf(compat);
        else expected.Root.Add(compat);
        return expected;
    }
    public static void AssertCurrentMode(XElement settings)
    {
        var compat = settings.Element(W + "compat"); compat.Should().NotBeNull();
        compat!.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).Should().BeEmpty();
        compat.Elements().Select(element => element.Name).Should().Equal(W + "compatSetting");
        var mode = compat.Element(W + "compatSetting")!;
        mode.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).Select(attribute => attribute.Name)
            .Should().Equal(W + "name", W + "uri", W + "val");
        ((string?)mode.Attribute(W + "name")).Should().Be("compatibilityMode");
        ((string?)mode.Attribute(W + "uri")).Should().Be("http://schemas.microsoft.com/office/word");
        ((string?)mode.Attribute(W + "val")).Should().Be("15");
        mode.Elements().Should().BeEmpty();
    }
    public static void AssertOnlyCurrentMode(XDocument settings)
    {
        settings.Root!.Elements().Select(element => element.Name).Should().Equal(W + "compat");
        AssertCurrentMode(settings.Root);
    }
    public static void AssertOnlyCurrentMode(ZipArchive archive)
    {
        archive.GetEntry("word/settings.xml").Should().NotBeNull();
        using var stream = archive.GetEntry("word/settings.xml")!.Open();
        AssertOnlyCurrentMode(XDocument.Load(stream));
    }
    public static void AssertOnlyCurrentMode(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes));
        AssertOnlyCurrentMode(archive);
    }
}
