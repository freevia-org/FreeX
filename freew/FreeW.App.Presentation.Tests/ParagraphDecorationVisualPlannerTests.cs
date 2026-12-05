using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class ParagraphDecorationVisualPlannerTests
{
    [Fact]
    public void WrappedLinesRetainSourceAndDrawOnlyOneOuterBorderWithoutAnInternalBetween()
    {
        var owner=new object();var paragraph=new Paragraph("wrapped");var formatting=Formatting();
        var result=ParagraphDecorationVisualPlanner.BuildGroups([
            Fragment(owner,paragraph,0,10,formatting),Fragment(owner,paragraph,0,30,formatting)],1);
        var group=result.Should().ContainSingle().Which;group.Fragments.Should().HaveCount(2);
        group.Strokes.Select(stroke=>stroke.EdgeName).Should().BeEquivalentTo(["top","bottom","left","right"]);
        group.Strokes.Single(stroke=>stroke.EdgeName=="bottom").Y1.Should().Be(50);
    }

    [Fact]
    public void AdjoiningParagraphsUseOneBetweenAtPrecedingParagraphBottomAndIgnoreBetweenSpace()
    {
        var owner=new object();var formatting=Formatting() with { SpaceAfterPt=7 };
        var first=new Paragraph("first");var second=new Paragraph("second");
        var group=ParagraphDecorationVisualPlanner.BuildGroups([
            Fragment(owner,first,0,10,formatting),Fragment(owner,second,1,37,formatting)],1).Should().ContainSingle().Which;
        var between=group.Strokes.Where(stroke=>stroke.EdgeName=="between").Should().ContainSingle().Which;
        between.Y1.Should().Be(37);between.Source.SpacePt.Should().Be(99);
        group.Strokes.Where(stroke=>stroke.EdgeName=="top").Should().ContainSingle();
        group.Strokes.Where(stroke=>stroke.EdgeName=="bottom").Should().ContainSingle();
    }

    [Theory]
    [InlineData("story")] [InlineData("page")] [InlineData("column")] [InlineData("lane")] [InlineData("gap")]
    public void UnrelatedOwnersAndPhysicalFragmentsNeverJoinFromEqualFormatting(string change)
    {
        var owner=new object();var formatting=Formatting();var first=Fragment(owner,new("first"),0,10,formatting);
        var second=Fragment(change=="story" ? new object() : owner,new("second"),change=="gap" ? 2 : 1,30,formatting) with
        { PageIndex=change=="page" ? 1 : 0,ColumnIndex=change=="column" ? 1 : 0,FragmentLane=change=="lane" ? 1 : 0 };
        ParagraphDecorationVisualPlanner.BuildGroups([first,second],1).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(false,0,null)] [InlineData(true,0,10d)] [InlineData(true,1,110d)]
    public void BarIsOnlyAtTheInsidePhysicalEdgeOfMirroredPages(bool mirrored,int page,double? expectedX)
    {
        var fragment=Fragment(new object(),new("bar"),0,10,Formatting()) with { MirrorMargins=mirrored,PageIndex=page };
        var bar=ParagraphDecorationVisualPlanner.BuildGroups([fragment],1).Single().Strokes.Where(stroke=>stroke.EdgeName=="bar").ToArray();
        if(expectedX is null) bar.Should().BeEmpty();else bar.Should().ContainSingle().Which.X1.Should().Be(expectedX.Value);
    }

    [Fact]
    public void EveryNamedEdgeRetainsItsOwnColorGeometryAndOffStateWithoutMutatingSource()
    {
        var formatting=Formatting();var source=formatting.BorderDefinition!;
        var group=ParagraphDecorationVisualPlanner.BuildGroups([Fragment(new object(),new("edges"),0,10,formatting)],2).Single();
        var top=group.Strokes.Single(stroke=>stroke.EdgeName=="top");var left=group.Strokes.Single(stroke=>stroke.EdgeName=="left");
        top.Source.Color!.ColorHex.Should().Be("#FF0000");left.Source.Color!.ColorHex.Should().Be("#00AA00");
        top.Source.WidthPt.Should().Be(1);left.Source.WidthPt.Should().Be(2);
        top.Y1.Should().Be(10);source.Edges.Between!.SpacePt.Should().Be(99);
        formatting.BorderDefinition.Should().BeSameAs(source);
    }

    private static ParagraphDecorationFragment Fragment(object owner,Paragraph source,int ordinal,double y,ParagraphFormatting formatting) =>
        new(owner,source,ordinal,0,0,0,10,y,100,20,formatting);
    private static ParagraphFormatting Formatting()
    {
        ParagraphBorderStroke Edge(string color,double width)=>new() { Color=WordParagraphColor.Literal(color),WidthPt=width,SpacePt=0 };
        return new() { BorderDefinition=ParagraphBorder.FromNative(new(Edge("FF0000",1),Edge("00AA00",2),Edge("0000FF",3),
            Edge("AA00AA",4),Edge("000000",1) with { SpacePt=99 },Edge("00AAAA",1))) };
    }
}
