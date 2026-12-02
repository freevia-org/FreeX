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
}
