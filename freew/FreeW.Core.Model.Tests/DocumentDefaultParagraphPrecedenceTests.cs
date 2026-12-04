using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class DocumentDefaultParagraphPrecedenceTests
{
    [Fact]
    public void EmptyDocumentDefaultsDoNotCreateArtificialFormattingOrTabOperations()
    {
        var document = new TextDocument(); var paragraph = new Paragraph("default source");
        document.Blocks.Add(paragraph); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Should().Be(ParagraphFormatting.Default); effective.TabStops.Should().BeEmpty();
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void DefaultsBaseLeafAndDirectOriginsComposeWithoutReplacingTheRawGraph()
    {
        var (document, paragraph) = Create(named: true);
        document.DefaultParagraph = document.DefaultParagraph with { TabStops = new List<TabStop> { new(12), new(36) } };
        document.Styles["Base"].Paragraph = ParagraphFormatting.Default with
        {
            Alignment = TextAlignment.Center, AlignmentIsSet = true,
            IndentLeftPt = 24, IndentLeftIsSet = true,
            Border = new ParagraphBorder("#224466", 2),
            ShadingColorHex = "#222222", ShadingPattern = ShadingPattern.Pct25,
            WidowControl = true, WidowControlIsSet = true,
            SuppressAutoHyphens = false, SuppressAutoHyphensIsSet = true,
            SuppressLineNumbers = false, SuppressLineNumbersIsSet = true,
            TabStops = new List<TabStop> { new(12, IsClear: true), new(24) }
        };
        document.Styles["Leaf"].Paragraph = ParagraphFormatting.Default with
        {
            Alignment = TextAlignment.Left, AlignmentIsSet = true,
            IndentRightPt = 30, IndentRightIsSet = true,
            ShadingColorHex = "#333333", ShadingPattern = ShadingPattern.Pct50,
            TabStops = new List<TabStop> { new(36, IsClear: true), new(48) }
        };
        var before = Snapshot(document);
        var inherited = ParagraphStyleCascade.Resolve(document, paragraph);
        inherited.Alignment.Should().Be(TextAlignment.Left);
        inherited.IndentLeftPt.Should().Be(24); inherited.IndentRightPt.Should().Be(30);
        inherited.FirstLineIndentPt.Should().Be(6); inherited.Rtl.Should().BeTrue();
        inherited.Border.Should().Be(new ParagraphBorder("#224466", 2));
        inherited.ShadingColorHex.Should().Be("#333333"); inherited.ShadingPattern.Should().Be(ShadingPattern.Pct50);
        inherited.WidowControl.Should().BeTrue(); inherited.WidowControlIsSet.Should().BeTrue();
        inherited.SuppressAutoHyphens.Should().BeFalse(); inherited.SuppressAutoHyphensIsSet.Should().BeTrue();
        inherited.SuppressLineNumbers.Should().BeFalse(); inherited.SuppressLineNumbersIsSet.Should().BeTrue();
        inherited.TabStops.Should().Equal(new TabStop(24), new TabStop(48));
        Snapshot(document).Should().Be(before);

        paragraph.Formatting = ParagraphFormatting.Default with
        {
            FirstLineIndentPt = 0, FirstLineIndentIsSet = true,
            Border = new ParagraphBorder("#884422", 3),
            ShadingColorHex = "#444444", ShadingPattern = ShadingPattern.Clear,
            WidowControl = false, WidowControlIsSet = true,
            SuppressLineNumbers = true, SuppressLineNumbersIsSet = true,
            TabStops = new List<TabStop> { new(24, IsClear: true), new(60) }
        };
        before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Alignment.Should().Be(TextAlignment.Left);
        effective.IndentLeftPt.Should().Be(24); effective.IndentRightPt.Should().Be(30);
        effective.FirstLineIndentPt.Should().Be(0); effective.Rtl.Should().BeTrue();
        effective.Border.Should().Be(new ParagraphBorder("#884422", 3));
        effective.ShadingColorHex.Should().Be("#444444"); effective.ShadingPattern.Should().Be(ShadingPattern.Clear);
        effective.WidowControl.Should().BeFalse(); effective.WidowControlIsSet.Should().BeTrue();
        effective.SuppressAutoHyphens.Should().BeFalse(); effective.SuppressAutoHyphensIsSet.Should().BeTrue();
        effective.SuppressLineNumbers.Should().BeTrue(); effective.SuppressLineNumbersIsSet.Should().BeTrue();
        effective.TabStops.Should().Equal(new TabStop(48), new TabStop(60));
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedDirectFlowDeclarationDoesNotMaskOtherDocumentDefaults(bool named)
    {
        var (document, paragraph) = Create(named);
        paragraph.Formatting = ParagraphFormatting.Default with { KeepLinesTogether = false, KeepLinesTogetherIsSet = true };
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Alignment.Should().Be(TextAlignment.Right);
        effective.IndentLeftPt.Should().Be(12); effective.IndentRightPt.Should().Be(18); effective.FirstLineIndentPt.Should().Be(6);
        effective.Border.Should().Be(new ParagraphBorder("#123456", 1));
        effective.ShadingColorHex.Should().Be("#111111"); effective.ShadingPattern.Should().Be(ShadingPattern.Pct10);
        effective.WidowControl.Should().BeFalse(); effective.WidowControlIsSet.Should().BeTrue();
        effective.SuppressAutoHyphens.Should().BeTrue(); effective.SuppressAutoHyphensIsSet.Should().BeTrue();
        effective.SuppressLineNumbers.Should().BeTrue(); effective.SuppressLineNumbersIsSet.Should().BeTrue();
        effective.Rtl.Should().BeTrue(); effective.KeepLinesTogether.Should().BeFalse();
        effective.KeepLinesTogetherIsSet.Should().BeTrue();
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("alignment")]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("first")]
    public void ExistingNonDefaultLocalValuesRemainUsableWithoutNewPresenceFlags(string axis)
    {
        var (document, paragraph) = Create(named: false);
        paragraph.Formatting = axis switch
        {
            "alignment" => ParagraphFormatting.Default with { Alignment = TextAlignment.Justify },
            "left" => ParagraphFormatting.Default with { IndentLeftPt = 99 },
            "right" => ParagraphFormatting.Default with { IndentRightPt = 99 },
            "first" => ParagraphFormatting.Default with { FirstLineIndentPt = -9 },
            _ => throw new ArgumentOutOfRangeException(nameof(axis))
        };
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        switch (axis)
        {
            case "alignment": effective.Alignment.Should().Be(TextAlignment.Justify); break;
            case "left": effective.IndentLeftPt.Should().Be(99); break;
            case "right": effective.IndentRightPt.Should().Be(99); break;
            case "first": effective.FirstLineIndentPt.Should().Be(-9); break;
        }
        Snapshot(document).Should().Be(before);
    }

    private static (TextDocument Document, Paragraph Paragraph) Create(bool named)
    {
        var document = new TextDocument
        {
            DefaultParagraph = ParagraphFormatting.Default with
            {
                Alignment = TextAlignment.Right, AlignmentIsSet = true,
                IndentLeftPt = 12, IndentLeftIsSet = true,
                IndentRightPt = 18, IndentRightIsSet = true,
                FirstLineIndentPt = 6, FirstLineIndentIsSet = true,
                Border = new ParagraphBorder("#123456", 1),
                ShadingColorHex = "#111111", ShadingPattern = ShadingPattern.Pct10,
                WidowControl = false, WidowControlIsSet = true,
                SuppressAutoHyphens = true, SuppressAutoHyphensIsSet = true,
                SuppressLineNumbers = true, SuppressLineNumbersIsSet = true,
                KeepLinesTogether = true, KeepLinesTogetherIsSet = true, Rtl = true
            }
        };
        if (named)
        {
            document.Styles["Base"] = new DocumentStyle { Id = "Base", Name = "Precedence base" };
            document.Styles["Leaf"] = new DocumentStyle { Id = "Leaf", Name = "Precedence leaf", BasedOnStyleId = "Base" };
        }
        var paragraph = new Paragraph("unchanged source") { StyleId = named ? "Leaf" : null };
        paragraph.Runs[0].Formatting = RunFormatting.Default with { Bold = true };
        paragraph.Runs.Add(Run.ComplexFieldRun(" PAGE ", "cached-source"));
        document.Blocks.Add(paragraph);
        return (document, paragraph);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.DefaultParagraph, document.Styles, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray() });
}
