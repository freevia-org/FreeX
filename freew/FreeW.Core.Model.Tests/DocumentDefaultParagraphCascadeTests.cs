using System.Text.Json;

namespace FreeW.Core.Model.Tests;

/// <summary>
/// Core default-cascade contracts, independent of which adapter populated DefaultParagraph.
/// DOCX's paragraph-default codec currently supports fewer axes than ordinary/style pPr.
/// No cancellation semantics are invented for RTL false, null border/shading, or default-valued
/// list metadata: those axes do not yet distinguish authored values from omission in this model.
/// </summary>
public sealed class DocumentDefaultParagraphCascadeTests
{
    [Theory]
    [InlineData(false, "alignment")]
    [InlineData(true, "alignment")]
    [InlineData(false, "left")]
    [InlineData(true, "left")]
    [InlineData(false, "right")]
    [InlineData(true, "right")]
    [InlineData(false, "first")]
    [InlineData(true, "first")]
    [InlineData(false, "border")]
    [InlineData(true, "border")]
    [InlineData(false, "shading")]
    [InlineData(true, "shading")]
    [InlineData(false, "widow")]
    [InlineData(true, "widow")]
    [InlineData(false, "hyphens")]
    [InlineData(true, "hyphens")]
    [InlineData(false, "lineNumbers")]
    [InlineData(true, "lineNumbers")]
    [InlineData(false, "rtl")]
    [InlineData(true, "rtl")]
    public void OmittedPropertiesInheritDocumentDefaultsWithOrWithoutABasedOnChain(bool named, string axis)
    {
        var (document, paragraph) = Create(named);
        var before = Snapshot(document);

        var effective = ParagraphStyleCascade.Resolve(document, paragraph);

        Axis(effective, axis).Should().Be(Expected(axis));
        AssertRawSource(document, paragraph, before);
    }

    [Theory]
    [InlineData(false, "alignment")]
    [InlineData(true, "alignment")]
    [InlineData(false, "left")]
    [InlineData(true, "left")]
    [InlineData(false, "right")]
    [InlineData(true, "right")]
    [InlineData(false, "first")]
    [InlineData(true, "first")]
    [InlineData(false, "widow")]
    [InlineData(true, "widow")]
    [InlineData(false, "hyphens")]
    [InlineData(true, "hyphens")]
    [InlineData(false, "lineNumbers")]
    [InlineData(true, "lineNumbers")]
    public void AuthoredDefaultValuedLocalPropertiesOverrideDocumentDefaults(bool named, string axis)
    {
        var (document, paragraph) = Create(named);
        paragraph.Formatting = LocalDefault(axis);
        if (axis == "widow") document.DefaultParagraph = document.DefaultParagraph with { WidowControl = true };
        var before = Snapshot(document);

        var effective = ParagraphStyleCascade.Resolve(document, paragraph);

        Axis(effective, axis).Should().Be(Axis(LocalDefault(axis), axis));
        Snapshot(document).Should().Be(before);
        paragraph.Formatting.Should().Be(LocalDefault(axis));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabOperationsComposeFromDefaultsThroughStylesAndDirectFormattingWithoutMutatingAnySource(bool named)
    {
        var (document, paragraph) = Create(named);
        document.DefaultParagraph = document.DefaultParagraph with
        {
            TabStops = new List<TabStop> { new(12), new(36), new(72) }
        };
        if (named)
        {
            document.Styles["Base"].Paragraph = ParagraphFormatting.Default with
            {
                TabStops = new List<TabStop> { new(36, IsClear: true), new(24) }
            };
            document.Styles["Leaf"].Paragraph = document.Styles["Leaf"].Paragraph with
            {
                TabStops = new List<TabStop> { new(12, IsClear: true), new(72, Leader: TabLeader.Dots) }
            };
            paragraph.Formatting = ParagraphFormatting.Default with
            {
                TabStops = new List<TabStop> { new(24, IsClear: true), new(96) }
            };
        }
        else paragraph.Formatting = ParagraphFormatting.Default with
        {
            TabStops = new List<TabStop> { new(36, IsClear: true), new(72, Leader: TabLeader.Dots), new(96) }
        };
        var before = Snapshot(document);

        var effective = ParagraphStyleCascade.Resolve(document, paragraph);

        effective.TabStops.Should().Equal(named
            ? new[] { new TabStop(72, Leader: TabLeader.Dots), new TabStop(96) }
            : new[] { new TabStop(12), new TabStop(72, Leader: TabLeader.Dots), new TabStop(96) });
        effective.TabStops.Should().NotBeSameAs(paragraph.Formatting.TabStops)
            .And.NotBeSameAs(document.DefaultParagraph.TabStops);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NumberingLevelIndentBeatsDefaultsWhileAuthoredLocalZeroBeatsTheNumberingLevel(bool named)
    {
        var (document, paragraph) = Create(named);
        paragraph.Formatting = ParagraphFormatting.Default with
        {
            ListKind = ListKind.Number, ListLevel = 1,
            ListLevelIndentLeftPt = 48, ListLevelFirstLineIndentPt = -12
        };
        var before = Snapshot(document);
        var numbered = ParagraphStyleCascade.Resolve(document, paragraph);
        numbered.IndentLeftPt.Should().Be(48); numbered.FirstLineIndentPt.Should().Be(-12);
        numbered.IndentRightPt.Should().Be(24);
        Snapshot(document).Should().Be(before);

        paragraph.Formatting = paragraph.Formatting with
        {
            IndentLeftPt = 0, IndentLeftIsSet = true,
            FirstLineIndentPt = 0, FirstLineIndentIsSet = true
        };
        before = Snapshot(document);
        var local = ParagraphStyleCascade.Resolve(document, paragraph);
        local.IndentLeftPt.Should().Be(0); local.FirstLineIndentPt.Should().Be(0);
        local.IndentRightPt.Should().Be(24);
        local.ListKind.Should().Be(ListKind.Number); local.ListLevel.Should().Be(1);
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingSpacingAndFlowDefaultsRetainPresenceAndAcceptExplicitLocalOffOrZero(bool named)
    {
        var (document, paragraph) = Create(named);
        document.DefaultParagraph = document.DefaultParagraph with
        {
            SpaceBeforePt = 14, SpaceBeforeIsSet = true, BeforeAutoSpacing = true,
            SpaceAfterPt = 14, SpaceAfterIsSet = true, AfterAutoSpacing = true,
            LineRule = LineSpacingRule.Exact, LineHeightPt = 15, LineSpacingIsSet = true,
            PageBreakBefore = true, PageBreakBeforeIsSet = true,
            KeepWithNext = true, KeepWithNextIsSet = true,
            KeepLinesTogether = true, KeepLinesTogetherIsSet = true, ContextualSpacing = true
        };
        // Keep this chain's unrelated authored axis from cancelling the flow default under test.
        if (named) document.Styles["Leaf"].Paragraph = ParagraphFormatting.Default with
            { Alignment = TextAlignment.Left, AlignmentIsSet = true };
        var before = Snapshot(document);
        var inherited = ParagraphStyleCascade.Resolve(document, paragraph);
        inherited.SpaceBeforePt.Should().Be(14); inherited.SpaceAfterPt.Should().Be(14);
        inherited.SpaceBeforeIsSet.Should().BeTrue(); inherited.SpaceAfterIsSet.Should().BeTrue();
        inherited.BeforeAutoSpacing.Should().BeTrue(); inherited.AfterAutoSpacing.Should().BeTrue();
        inherited.LineRule.Should().Be(LineSpacingRule.Exact); inherited.LineHeightPt.Should().Be(15);
        inherited.LineSpacingIsSet.Should().BeTrue();
        inherited.PageBreakBefore.Should().BeTrue(); inherited.KeepWithNext.Should().BeTrue();
        inherited.KeepLinesTogether.Should().BeTrue(); inherited.ContextualSpacing.Should().BeTrue();
        inherited.PageBreakBeforeIsSet.Should().BeTrue(); inherited.KeepWithNextIsSet.Should().BeTrue();
        inherited.KeepLinesTogetherIsSet.Should().BeTrue();
        Snapshot(document).Should().Be(before);

        paragraph.Formatting = ParagraphFormatting.Default with
        {
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, BeforeAutoSpacing = false,
            SpaceAfterPt = 0, SpaceAfterIsSet = true, AfterAutoSpacing = false,
            LineSpacing = 1.15, LineSpacingIsSet = true,
            PageBreakBefore = false, PageBreakBeforeIsSet = true,
            KeepWithNext = false, KeepWithNextIsSet = true,
            KeepLinesTogether = false, KeepLinesTogetherIsSet = true, ContextualSpacing = false
        };
        before = Snapshot(document);
        var local = ParagraphStyleCascade.Resolve(document, paragraph);
        local.SpaceBeforePt.Should().Be(0); local.SpaceAfterPt.Should().Be(0);
        local.SpaceBeforeIsSet.Should().BeTrue(); local.SpaceAfterIsSet.Should().BeTrue();
        local.BeforeAutoSpacing.Should().BeFalse(); local.AfterAutoSpacing.Should().BeFalse();
        local.LineRule.Should().Be(LineSpacingRule.Multiple); local.LineSpacing.Should().Be(1.15);
        local.LineHeightPt.Should().Be(0);
        local.LineSpacingIsSet.Should().BeTrue();
        local.PageBreakBefore.Should().BeFalse(); local.KeepWithNext.Should().BeFalse();
        local.KeepLinesTogether.Should().BeFalse(); local.ContextualSpacing.Should().BeFalse();
        local.PageBreakBeforeIsSet.Should().BeTrue(); local.KeepWithNextIsSet.Should().BeTrue();
        local.KeepLinesTogetherIsSet.Should().BeTrue(); Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void AuthoredDefaultValuedDerivedStylePropertiesOverrideDefaultsWithoutBecomingDirectParagraphFormatting()
    {
        var (document, paragraph) = Create(named: true);
        document.DefaultParagraph = document.DefaultParagraph with { WidowControl = true };
        document.Styles["Leaf"].Paragraph = ParagraphFormatting.Default with
        {
            Alignment = TextAlignment.Left, AlignmentIsSet = true,
            IndentLeftPt = 0, IndentLeftIsSet = true,
            IndentRightPt = 0, IndentRightIsSet = true,
            FirstLineIndentPt = 0, FirstLineIndentIsSet = true,
            WidowControl = false, WidowControlIsSet = true,
            SuppressAutoHyphens = false, SuppressAutoHyphensIsSet = true,
            SuppressLineNumbers = false, SuppressLineNumbersIsSet = true
        };
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Alignment.Should().Be(TextAlignment.Left);
        effective.IndentLeftPt.Should().Be(0); effective.IndentRightPt.Should().Be(0); effective.FirstLineIndentPt.Should().Be(0);
        effective.WidowControl.Should().BeFalse(); effective.WidowControlIsSet.Should().BeTrue();
        effective.SuppressAutoHyphens.Should().BeFalse(); effective.SuppressAutoHyphensIsSet.Should().BeTrue();
        effective.SuppressLineNumbers.Should().BeFalse(); effective.SuppressLineNumbersIsSet.Should().BeTrue();
        AssertRawSource(document, paragraph, before);
    }

    [Fact]
    public void ImplicitNamedDefaultStyleRemainsBetweenDocumentDefaultsAndDirectFormatting()
    {
        var (document, paragraph) = Create(named: false);
        document.Styles["Implicit"] = new DocumentStyle
        {
            Id = "Implicit", Name = "Implicit paragraph default", IsDefault = true,
            Paragraph = ParagraphFormatting.Default with { IndentRightPt = 30, IndentRightIsSet = true }
        };
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.IndentRightPt.Should().Be(30);
        effective.IndentLeftPt.Should().Be(18); effective.FirstLineIndentPt.Should().Be(6);
        paragraph.StyleId.Should().BeNull();
        AssertRawSource(document, paragraph, before);
    }

    private static (TextDocument Document, Paragraph Paragraph) Create(bool named)
    {
        var document = new TextDocument
        {
            DefaultParagraph = ParagraphFormatting.Default with
            {
                Alignment = TextAlignment.Center, AlignmentIsSet = true,
                IndentLeftPt = 18, IndentLeftIsSet = true,
                IndentRightPt = 24, IndentRightIsSet = true,
                FirstLineIndentPt = 6, FirstLineIndentIsSet = true,
                Border = new ParagraphBorder("#123456", 1.25, BottomOnly: true),
                ShadingColorHex = "#DDEEFF", ShadingPattern = ShadingPattern.Pct25,
                WidowControl = false, WidowControlIsSet = true,
                SuppressAutoHyphens = true, SuppressAutoHyphensIsSet = true,
                SuppressLineNumbers = true, SuppressLineNumbersIsSet = true, Rtl = true
            }
        };
        if (named)
        {
            document.Styles["Base"] = new DocumentStyle { Id = "Base", Name = "Default cascade base" };
            // An unrelated authored axis forces a real overlay instead of merely returning the base record.
            document.Styles["Leaf"] = new DocumentStyle { Id = "Leaf", Name = "Default cascade leaf", BasedOnStyleId = "Base",
                Paragraph = ParagraphFormatting.Default with { KeepWithNext = false, KeepWithNextIsSet = true } };
        }
        var paragraph = new Paragraph { StyleId = named ? "Leaf" : null };
        paragraph.Runs.Add(Run.ComplexFieldRun(" PAGE ", "cached-page", formatting: RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default with { Italic = true }) { NoteReferenceMark = NoteReferenceMarkKind.Footnote });
        paragraph.Runs.Add(new Run("literal", RunFormatting.Default with { FontSizePt = 13 }));
        document.Blocks.Add(paragraph);
        return (document, paragraph);
    }

    private static object Axis(ParagraphFormatting formatting, string axis) => axis switch
    {
        "alignment" => formatting.Alignment, "left" => formatting.IndentLeftPt,
        "right" => formatting.IndentRightPt, "first" => formatting.FirstLineIndentPt,
        "border" => formatting.Border!, "shading" => (formatting.ShadingColorHex, formatting.ShadingPattern),
        "widow" => (formatting.WidowControl, formatting.WidowControlIsSet),
        "hyphens" => (formatting.SuppressAutoHyphens, formatting.SuppressAutoHyphensIsSet),
        "lineNumbers" => (formatting.SuppressLineNumbers, formatting.SuppressLineNumbersIsSet),
        "rtl" => formatting.Rtl, _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
    private static object Expected(string axis) => axis switch
    {
        "alignment" => TextAlignment.Center, "left" => 18d, "right" => 24d, "first" => 6d,
        "border" => new ParagraphBorder("#123456", 1.25, BottomOnly: true),
        "shading" => ("#DDEEFF", ShadingPattern.Pct25), "widow" => (false, true),
        "hyphens" or "lineNumbers" => (true, true), "rtl" => true,
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
    private static ParagraphFormatting LocalDefault(string axis) => axis switch
    {
        "alignment" => ParagraphFormatting.Default with { Alignment = TextAlignment.Left, AlignmentIsSet = true },
        "left" => ParagraphFormatting.Default with { IndentLeftPt = 0, IndentLeftIsSet = true },
        "right" => ParagraphFormatting.Default with { IndentRightPt = 0, IndentRightIsSet = true },
        "first" => ParagraphFormatting.Default with { FirstLineIndentPt = 0, FirstLineIndentIsSet = true },
        "widow" => ParagraphFormatting.Default with { WidowControl = false, WidowControlIsSet = true },
        "hyphens" => ParagraphFormatting.Default with { SuppressAutoHyphens = false, SuppressAutoHyphensIsSet = true },
        "lineNumbers" => ParagraphFormatting.Default with { SuppressLineNumbers = false, SuppressLineNumbersIsSet = true },
        _ => throw new ArgumentOutOfRangeException(nameof(axis))
    };
    private static void AssertRawSource(TextDocument document, Paragraph paragraph, string before)
    {
        Snapshot(document).Should().Be(before); paragraph.Formatting.Should().Be(ParagraphFormatting.Default);
        paragraph.Runs[0].Text.Should().Be("cached-page"); paragraph.Runs[0].ComplexField!.Keyword.Should().Be("PAGE");
        paragraph.Runs[1].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
        paragraph.Runs[1].Text.Should().BeEmpty(); paragraph.Runs[2].Text.Should().Be("literal");
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.DefaultParagraph, document.Styles, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray() });
}
