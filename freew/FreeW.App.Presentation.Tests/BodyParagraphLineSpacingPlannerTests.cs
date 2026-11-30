using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class BodyParagraphLineSpacingPlannerTests
{
    [Fact]
    public void ReferenceApplicationProfileUsesItsMeasuredTokenRatherThanThePlaceholder()
    {
        var formatting = ParagraphFormatting.Default;
        var plan = Resolve(new TextDocument(), formatting);
        plan.Intent.Should().Be(BodyLineSpacingIntent.ApplicationDefault);
        plan.Provenance.Should().Be(BodyLineSpacingProvenance.ApplicationOriginUnknown);
        plan.Multiple.Should().Be(278d / 240);
        plan.Advance(100, 4d / 3).Should().BeApproximately(100 * 278d / 240, 0.00001);
        formatting.LineSpacingIsSet.Should().BeFalse();
        formatting.LineSpacing.Should().Be(1.15);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.15)]
    [InlineData(278d / 240)]
    public void AuthoredResolvedMultipleWinsEvenWhenNumericallyEqualToAFallback(double multiple)
    {
        var plan = Resolve(new TextDocument(), ParagraphFormatting.Default with
        {
            LineSpacingIsSet = true, LineSpacing = multiple,
        });
        plan.Intent.Should().Be(BodyLineSpacingIntent.AuthoredMultiple);
        plan.Advance(100, 4d / 3).Should().BeApproximately(100 * multiple, 0.00001);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 1.15)]
    [InlineData(true, 1)]
    [InlineData(true, 1.15)]
    public void AuthoredStyleOrDocumentDefaultsWinBeforeApplicationFallback(bool documentDefault, double multiple)
    {
        var document = new TextDocument();
        var paragraph = new Paragraph("inherited");
        var authored = ParagraphFormatting.Default with { LineSpacing = multiple, LineSpacingIsSet = true };
        if (documentDefault) document.DefaultParagraph = authored;
        else
        {
            document.Styles["Spacing"] = new DocumentStyle { Id = "Spacing", Name = "Spacing", Paragraph = authored };
            paragraph.StyleId = "Spacing";
        }
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);
        var plan = Resolve(document, resolved);
        plan.Intent.Should().Be(BodyLineSpacingIntent.AuthoredMultiple);
        plan.Multiple.Should().Be(multiple);
        paragraph.Formatting.LineSpacingIsSet.Should().BeFalse();
    }

    [Theory]
    [InlineData(LineSpacingRule.Exact)]
    [InlineData(LineSpacingRule.AtLeast)]
    public void PointRulesRemainAuthoritative(LineSpacingRule rule)
    {
        var plan = Resolve(new TextDocument(), ParagraphFormatting.Default with
        {
            LineRule = rule, LineHeightPt = 20, LineSpacingIsSet = true,
        });
        plan.Advance(10, 4d / 3).Should().BeApproximately(20 * 4d / 3, 0.00001);
    }

    [Fact]
    public void AuthoritativeOmittedDefaultsRemainNatural()
    {
        var plan = Resolve(new TextDocument { UseWordApplicationDefaultLineSpacing = false }, ParagraphFormatting.Default);
        plan.Intent.Should().Be(BodyLineSpacingIntent.OmittedNatural);
        plan.Advance(100, 4d / 3).Should().Be(100);
    }

    [Fact]
    public void ExistingProfileDoesNotImplicitlySelectTheReferencePolicy()
    {
        var plan = BodyParagraphLineSpacingPlanner.Resolve(new TextDocument(), ParagraphFormatting.Default,
            BodyApplicationLineSpacingProfile.ExistingBehavior);
        plan.Intent.Should().Be(BodyLineSpacingIntent.OmittedNatural);
    }

    [Fact]
    public void ExplicitRunDefaultsDoNotChangeParagraphSpacingIntent()
    {
        var document = new TextDocument { UseWordApplicationDefaultRunFormatting = false };
        Resolve(document, ParagraphFormatting.Default).Intent.Should().Be(BodyLineSpacingIntent.ApplicationDefault);
    }

    [Fact]
    public void LegacyProgrammaticValueIsPreservedWithoutInventingAuthoredProvenance()
    {
        var plan = Resolve(new TextDocument(), ParagraphFormatting.Default with { LineSpacing = 2 });
        plan.Intent.Should().Be(BodyLineSpacingIntent.LegacyModelValue);
        plan.Advance(100, 4d / 3).Should().Be(200);
    }

    private static BodyParagraphLineSpacingPlan Resolve(TextDocument document, ParagraphFormatting formatting) =>
        BodyParagraphLineSpacingPlanner.Resolve(document, formatting,
            BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault);
}
