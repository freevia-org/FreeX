namespace FreeW.Core.Model.Tests;

public sealed class ParagraphLogicalIndentTests
{
    [Theory]
    [InlineData(false, 36, 18)]
    [InlineData(true, 18, 36)]
    public void LogicalDefaultsUseFinalDirectionIncludingAnExplicitDirectOff(bool off, double left, double right)
    {
        var document = new TextDocument
        {
            DefaultParagraph = Logical(18, 36) with { Rtl = true, RtlIsSet = true },
        };
        var paragraph = new Paragraph { Formatting = off ? ParagraphFormatting.Default with { RtlIsSet = true } : ParagraphFormatting.Default };
        var before = paragraph.Formatting; var defaults = document.DefaultParagraph;
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Rtl.Should().Be(!off); effective.IndentLeftPt.Should().Be(left); effective.IndentRightPt.Should().Be(right);
        paragraph.Formatting.Should().BeSameAs(before); document.DefaultParagraph.Should().BeSameAs(defaults);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportedLogicalAxesWinOverPhysicalFallbackButExistingPhysicalSetterCanEditTheMappedAxis(bool rtl)
    {
        var native = new ParagraphLogicalIndents(18, 36, 60, 80);
        var source = ParagraphFormatting.Default with { LogicalIndents = native, IndentLeftPt = 60, IndentRightPt = 80,
            IndentLeftIsSet = true, IndentRightIsSet = true };
        var original = ParagraphLogicalIndents.Project(source, rtl);
        original.IndentLeftPt.Should().Be(rtl ? 36 : 18); original.IndentRightPt.Should().Be(rtl ? 18 : 36);
        var edited = source with { IndentLeftPt = 42 };
        var projected = ParagraphLogicalIndents.Project(edited, rtl);
        projected.IndentLeftPt.Should().Be(42); projected.IndentRightPt.Should().Be(rtl ? 18 : 36);
        source.LogicalIndents.Should().BeSameAs(native); source.IndentLeftPt.Should().Be(60);
    }

    [Fact]
    public void StyleDirectionReprojectsInheritedDefaultsAndPartialDirectAxesIndependently()
    {
        var document = new TextDocument { DefaultParagraph = Logical(18, 36) };
        document.Styles.Add("Rtl", new DocumentStyle { Id = "Rtl", Name = "Rtl",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        document.Styles.Add("Child", new DocumentStyle { Id = "Child", Name = "Child", BasedOnStyleId = "Rtl" });
        var paragraph = new Paragraph { StyleId = "Child", Formatting = Logical(7, null) };
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Rtl.Should().BeTrue(); effective.IndentLeftPt.Should().Be(36); effective.IndentRightPt.Should().Be(7);
    }

    private static ParagraphFormatting Logical(double? start, double? end) => ParagraphFormatting.Default with
    {
        LogicalIndents = new(start, end), IndentLeftPt = start ?? 0, IndentRightPt = end ?? 0,
        IndentLeftIsSet = start.HasValue, IndentRightIsSet = end.HasValue,
    };
}
