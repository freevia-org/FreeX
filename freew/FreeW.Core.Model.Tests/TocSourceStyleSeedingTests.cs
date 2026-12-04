using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class TocSourceStyleSeedingTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void MissingDeepSourceStyleKeepsItsNativeOutlineWhenTheTocOutputIsMappedToThree(int sourceLevel)
    {
        var d = new TextDocument(); var id = $"Heading{sourceLevel}";
        var p = new Paragraph("source") { StyleId = id }; d.Blocks.Add(p);
        d.Styles.Should().NotContainKey(id);
        TableOfContents.Build(d).Skip(1).Single().StyleId.Should().Be("TOC3");
        var raw = p.Formatting;

        TableOfContents.EnsureStyles(d);

        var source = d.Styles[id]; source.Id.Should().Be(id); source.Name.Should().Be($"Heading {sourceLevel}");
        ParagraphOutlineResolver.GetStyleOutlineLevel(source).Should().Be(sourceLevel - 1);
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().Be(sourceLevel);
        var output = TableOfContents.Build(d).Skip(1).Single(); output.StyleId.Should().Be("TOC3");
        output.Formatting.IndentLeftPt.Should().Be(3 * TableOfContents.IndentPerLevelPt);
        output.SpanningFieldOwner!.Instruction.Should().Contain($"Heading {sourceLevel},3");
        p.Formatting.Should().BeSameAs(raw); p.Formatting.OutlineLevel.Should().BeNull();
        p.StyleId.Should().Be(id); p.PlainText.Should().Be("source");
    }

    [Theory]
    [InlineData("Heading6")]
    [InlineData("Custom")]
    public void ExistingCustomizedSourceStyleIsNotReplacedByTocStyleSeeding(string id)
    {
        var d = new TextDocument();
        var style = new DocumentStyle
        {
            Id = id, Name = "Preserved source", OutlineLevel = 5,
            Paragraph = ParagraphFormatting.Default with { SpaceBeforePt = 7, SpaceBeforeIsSet = true },
            Run = RunFormatting.Default with { FontFamily = "Calibri", FontSizePt = 18, Bold = true }
        };
        d.Styles[id] = style; var p = new Paragraph("source") { StyleId = id }; d.Blocks.Add(p);
        TableOfContents.Build(d).Skip(1).Should().ContainSingle();
        var before = JsonSerializer.Serialize(style); var raw = p.Formatting;

        TableOfContents.EnsureStyles(d);

        d.Styles[id].Should().BeSameAs(style); JsonSerializer.Serialize(style).Should().Be(before);
        p.Formatting.Should().BeSameAs(raw); p.PlainText.Should().Be("source");
    }
}
