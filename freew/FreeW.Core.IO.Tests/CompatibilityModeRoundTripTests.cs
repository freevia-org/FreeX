using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class CompatibilityModeRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string WordUri = "http://schemas.microsoft.com/office/word";

    [Theory]
    [InlineData("11", 11, true)]
    [InlineData("12", 12, true)]
    [InlineData("14", 14, true)]
    [InlineData("15", 15, false)]
    public void CompatibilityModeSetting_IsReadAndSavedByteStably(string value, int expectedMode, bool legacy)
    {
        var source = BuildPackage(new XElement(W + "compat",
            new XElement(W + "useFELayout"),
            CompatibilitySetting("compatibilityMode", value),
            CompatibilitySetting("overrideTableStyleFontSizeAndJustification", "1")));

        var document = Read(source);

        document.CompatibilityMode.Should().Be(expectedMode);
        document.UsesLegacyCompatibilityLayout.Should().Be(legacy);
        document.CompatibilityFlags.Should().Equal("useFELayout");

        var firstSave = Write(document);
        var firstSettings = ReadSettings(firstSave);

        firstSettings.Element(W + "compat")!.Elements().Select(element => element.Name.LocalName)
            .Should().Equal("useFELayout", "compatSetting", "compatSetting");
        Read(firstSave).CompatibilityMode.Should().Be(expectedMode);
        XNode.DeepEquals(firstSettings, ReadSettings(Write(Read(firstSave)))).Should().BeTrue();
    }

    [Fact]
    public void CompatibilityModeWithoutUri_RetainsLegacyInterpretationAndRoundTrips()
    {
        var source = BuildPackage(new XElement(W + "compat",
            new XElement(W + "compatSetting", new XAttribute(W + "name", "compatibilityMode"),
                new XAttribute(W + "val", "15")),
            new XElement(W + "compatSetting", new XAttribute(W + "name", "compatibilityMode"),
                new XAttribute(W + "uri", "urn:other-vendor"), new XAttribute(W + "val", "11"))));
        var document = Read(source);
        document.CompatibilityMode.Should().Be(15);
        document.CompatibilitySettings.Should().Equal(new WordCompatibilitySetting("compatibilityMode", "urn:other-vendor", "11"));
        var saved = Write(document);
        XNode.DeepEquals(ReadSettings(source).Element(W + "compat"), ReadSettings(saved).Element(W + "compat")).Should().BeTrue();
        Read(saved).CompatibilityMode.Should().Be(15);
        Read(saved).CompatibilitySettings.Should().Equal(document.CompatibilitySettings);
    }

    [Fact]
    public void ForeignCompatibilityMode_DoesNotSetWordMode()
    {
        var document = Read(BuildPackage(new XElement(W + "compat",
            new XElement(W + "compatSetting", new XAttribute(W + "name", "compatibilityMode"),
                new XAttribute(W + "uri", "urn:other-vendor"), new XAttribute(W + "val", "15")))));
        document.CompatibilityMode.Should().Be(12);
        var reopened = Read(Write(document));
        reopened.CompatibilityMode.Should().Be(12);
        reopened.CompatibilitySettings.Should().Equal(document.CompatibilitySettings);
    }

    [Fact]
    public void CompatWithoutCompatibilityMode_IsWord2007()
    {
        var document = Read(BuildPackage(new XElement(W + "compat")));

        document.CompatibilityMode.Should().Be(12);
        document.UsesLegacyCompatibilityLayout.Should().BeTrue();
        Read(Write(document)).CompatibilityMode.Should().Be(12);
    }

    [Fact]
    public void SettingsWithoutCompat_IsWord2007()
    {
        var document = Read(BuildPackage(new XElement(W + "doNotTrackMoves")));

        document.CompatibilityMode.Should().Be(12);
        document.UsesLegacyCompatibilityLayout.Should().BeTrue();
    }

    [Fact]
    public void PackageWithoutSettingsPart_IsWord2007AndResavesWithoutOne()
    {
        var bytes = Write(new TextDocument());

        HasEntry(bytes, "word/settings.xml").Should().BeFalse();
        var reopened = Read(bytes);
        reopened.CompatibilityMode.Should().Be(12);
        HasEntry(Write(reopened), "word/settings.xml").Should().BeFalse();
    }

    [Fact]
    public void DisabledCompatFlag_IsNotReportedAsEnabled()
    {
        var document = Read(BuildPackage(new XElement(W + "compat",
            new XElement(W + "useFELayout", new XAttribute(W + "val", "0")),
            new XElement(W + "doNotExpandShiftReturn"))));

        document.CompatibilityFlags.Should().Equal("doNotExpandShiftReturn");
    }

    [Theory]
    [InlineData(12)]
    [InlineData(14)]
    public void AuthoredLegacyMode_RoundTripsThroughAFreshSettingsPart(int mode)
    {
        var document = new TextDocument { CompatibilityMode = mode };
        document.CompatibilityFlags.Add("doNotExpandShiftReturn");

        var firstSave = Write(document);
        var reopened = Read(firstSave);

        reopened.CompatibilityMode.Should().Be(mode);
        reopened.CompatibilityFlags.Should().Equal("doNotExpandShiftReturn");
        XNode.DeepEquals(ReadSettings(firstSave), ReadSettings(Write(reopened))).Should().BeTrue();
    }

    [Fact]
    public void AuthoredCurrentModeWithFlags_StaysCurrentAfterReopen()
    {
        var document = new TextDocument();
        document.CompatibilityFlags.Add("doNotExpandShiftReturn");

        Read(Write(document)).CompatibilityMode.Should().Be(TextDocument.CurrentCompatibilityMode);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("true")]
    [InlineData("false")]
    public void MirrorCompatibilitySetting_PreservesValueAndOtherUri(string value)
    {
        const string otherUri = "urn:other-vendor";
        var source = BuildPackage(new XElement(W + "compat",
            CompatibilitySetting("doNotFlipMirrorIndents", value),
            new XElement(W + "compatSetting", new XAttribute(W + "name", "doNotFlipMirrorIndents"),
                new XAttribute(W + "uri", otherUri), new XAttribute(W + "val", "0"))));
        var document = Read(source);
        document.DoNotFlipMirrorIndents.Should().Be(value is "1" or "true");
        document.CompatibilitySettings.Should().Equal(
            new WordCompatibilitySetting("doNotFlipMirrorIndents", otherUri, "0"));
        var saved = Write(document);
        ReadSettings(saved).Element(W + "compat")!.Elements(W + "compatSetting")
            .Single(element => (string?)element.Attribute(W + "uri") == WordUri)
            .Attribute(W + "val")!.Value.Should().Be(value);
        Read(saved).DoNotFlipMirrorIndents.Should().Be(document.DoNotFlipMirrorIndents);
        Read(saved).CompatibilitySettings.Should().Equal(document.CompatibilitySettings);
    }

    [Fact]
    public void MirrorCompatibilitySetting_AbsentAndOtherUriAreNotWordSetting()
    {
        var document = Read(BuildPackage(new XElement(W + "compat",
            new XElement(W + "compatSetting", new XAttribute(W + "name", "doNotFlipMirrorIndents"),
                new XAttribute(W + "uri", "urn:other-vendor"), new XAttribute(W + "val", "1")))));
        document.CompatibilitySettings.Should().NotContain(setting => setting.IsWordSetting("doNotFlipMirrorIndents"));
        var reopened = Read(Write(document));
        reopened.DoNotFlipMirrorIndents.Should().BeNull();
        reopened.CompatibilitySettings.Should().Equal(document.CompatibilitySettings);
        new TextDocument().CompatibilitySettings.Should().BeEmpty();
    }

    [Fact]
    public void AuthoredMirrorCompatibilitySetting_WritesWithoutOriginalSettings()
    {
        var document = new TextDocument();
        document.CompatibilitySettings.Add(new("doNotFlipMirrorIndents", WordUri, "0"));
        var saved = Write(document);
        var reopened = Read(saved);
        reopened.DoNotFlipMirrorIndents.Should().BeFalse();
        reopened.CompatibilitySettings.Should().BeEmpty();
        ReadSettings(saved).Element(W + "compat")!.Elements(W + "compatSetting")
            .Single(element => (string?)element.Attribute(W + "name") == "doNotFlipMirrorIndents")
            .Attribute(W + "val")!.Value.Should().Be("0");
    }

    private static XElement CompatibilitySetting(string name, string value) =>
        new(W + "compatSetting",
            new XAttribute(W + "name", name),
            new XAttribute(W + "uri", WordUri),
            new XAttribute(W + "val", value));

    private static byte[] BuildPackage(params XElement[] settingsChildren)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddXml(archive, "word/document.xml",
                new XDocument(new XElement(W + "document",
                    new XElement(W + "body", new XElement(W + "p")))));
            AddXml(archive, "word/settings.xml",
                new XDocument(new XElement(W + "settings",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    settingsChildren)));
        }

        return stream.ToArray();
    }

    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        return stream.ToArray();
    }

    private static TextDocument Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return DocxReader.Read(stream);
    }

    private static XElement ReadSettings(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var entry = archive.GetEntry("word/settings.xml")!.Open();
        return XDocument.Load(entry).Root!;
    }

    private static bool HasEntry(byte[] bytes, string entryName)
    {
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        return archive.GetEntry(entryName) is not null;
    }

    private static void AddXml(ZipArchive archive, string path, XDocument document)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open());
        document.Save(writer);
    }
}
