using System.Text;
using FluentAssertions;
using Free.Shared.Drawing;

namespace Free.Shared.Pdf.Tests;

public sealed class WordShadingPatternFillTests
{
    [Theory]
    [InlineData("pct12",8)] [InlineData("pct37",24)] [InlineData("pct62",40)] [InlineData("pct87",56)]
    [InlineData("pct20",13)] [InlineData("pct25",16)] [InlineData("pct50",32)]
    public void PercentagesHaveRealForegroundCoverageAndIndependentBackground(string token,int expectedPixels)
    {
        var recipe=WordShadingPatternFillPlanner.Plan(token);
        recipe.TileWidth.Should().Be(8);recipe.TileHeight.Should().Be(8);
        var background=recipe.Primitives.OfType<DrawingMlPatternFillRectangle>()
            .Where(item=>item.ColorRole==DrawingMlPatternFillColorRole.Background).Should().ContainSingle().Which;
        (background.Width*background.Height).Should().Be(64);
        recipe.Primitives.OfType<DrawingMlPatternFillRectangle>().Where(item=>item.ColorRole==DrawingMlPatternFillColorRole.Foreground)
            .Sum(item=>item.Width*item.Height).Should().Be(expectedPixels);
        recipe.Primitives.Should().NotContain(item=>item is DrawingMlPatternFillLine);
        // This is a density/role contract, not an assertion that the dispersed grain equals Word's bitmap.
    }

    [Theory]
    [InlineData("clear",0)] [InlineData("solid",64)]
    public void ClearAndSolidKeepTheirDistinctColorRoles(string token,int foregroundArea)
    {
        var recipe=WordShadingPatternFillPlanner.Plan(token);
        recipe.Primitives.OfType<DrawingMlPatternFillRectangle>().Where(item=>item.ColorRole==DrawingMlPatternFillColorRole.Foreground)
            .Sum(item=>item.Width*item.Height).Should().Be(foregroundArea);
    }

    [Fact]
    public void NativeAndPdfAdaptersUseTheSameWordTileWhileDrawingMlAdapterStaysUnchanged()
    {
        var word=new PdfPatternFill(PdfPatternKind.Dot,new(204,34,51),new(34,119,204)) { WordPatternToken="pct25" };
        word.Recipe.Should().BeEquivalentTo(WordShadingPatternFillPlanner.Plan("pct25"));
        var dml=PdfPatternFill.FromPreset("pct25",PdfColor.Black,new(255,255,255));
        dml.WordPatternToken.Should().BeNull(); dml.Recipe.Family.Should().Be(DrawingMlPatternFillFamily.Vertical);
        var bytes=PortablePdfWriter.WriteToBytes(new PdfContentDocument([new PdfContentPage(100,100,
            [new PdfFillRectPattern(10,10,80,40,word)])]));
        var text=Encoding.ASCII.GetString(bytes);
        text.Should().Contain("/PatternType 1").And.Contain("/XStep 8").And.Contain("/YStep 8");
    }
}
