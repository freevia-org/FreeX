using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class ParagraphDecorationInkBoundsTests
{
    [Theory]
    [InlineData(BorderLineStyle.Single,54d,1)]
    [InlineData(BorderLineStyle.Double,57d,2)]
    [InlineData(BorderLineStyle.Wave,58d,100)]
    public void ActualStrokeSpaceAndOutsetsDetermineOccupiedInkRatherThanOnlyTextRect(
        BorderLineStyle style,double expectedBottom,int expectedSegments)
    {
        var stroke=new ParagraphBorderStroke {StyleToken=BorderLineStyles.ToToken(style),WidthPt=4,SpacePt=12,
            Color=WordParagraphColor.Literal("CC2233")};
        var formatting=new ParagraphFormatting {BorderDefinition=ParagraphBorder.FromNative(new(Bottom:stroke))};
        var source=new Paragraph("source") {Formatting=formatting};
        var fragment=new ParagraphDecorationFragment(new object(),source,0,0,0,0,10,20,100,20,formatting);
        var group=ParagraphDecorationVisualPlanner.BuildGroups([fragment],1).Single();
        var paint=ParagraphDecorationVisualPlanner.BuildStrokePlans(group,1).Should().ContainSingle().Which;
        paint.Segments.Should().HaveCount(expectedSegments);
        var ink=ParagraphDecorationVisualPlanner.InkBounds(group,1)!.Value;
        ink.Bottom.Should().BeApproximately(expectedBottom,.0001);
        ink.Bottom.Should().BeGreaterThan(fragment.Bottom);
        source.Formatting.Should().BeSameAs(formatting);formatting.BorderDefinition!.Edges.Bottom.Should().BeSameAs(stroke);
    }

    [Fact]
    public void ExplicitOffDecorationHasNoPhantomInkOutsideTheParagraph()
    {
        var formatting=new ParagraphFormatting {BorderDefinition=ParagraphBorder.Cleared,Shading=ParagraphShading.Nil};
        var fragment=new ParagraphDecorationFragment(new object(),new("off"),0,0,0,0,10,20,100,20,formatting);
        var group=ParagraphDecorationVisualPlanner.BuildGroups([fragment],1).Single();
        ParagraphDecorationVisualPlanner.InkBounds(group,1).Should().BeNull();
    }
}
