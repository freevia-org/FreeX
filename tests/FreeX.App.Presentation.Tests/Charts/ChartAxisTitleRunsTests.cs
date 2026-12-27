using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAxisTitleRunsTests
{
    [Fact]
    public void Read_ResolvesRunColorsAndTransformsAgainstWorkbookTheme()
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p>
                <a:r><a:rPr><a:solidFill><a:srgbClr val="204060"><a:shade val="50000"/></a:srgbClr></a:solidFill></a:rPr><a:t>A</a:t></a:r>
                <a:r><a:rPr><a:solidFill><a:schemeClr val="accent1"><a:tint val="0"/></a:schemeClr></a:solidFill></a:rPr><a:t>B</a:t></a:r>
                <a:r><a:rPr><a:solidFill><a:schemeClr val="accent1"><a:shade val="50000"/></a:schemeClr></a:solidFill></a:rPr><a:t>C</a:t></a:r>
                <a:r><a:rPr><a:solidFill><a:srgbClr val="204060"><a:shade val="invalid"/></a:srgbClr></a:solidFill></a:rPr><a:t>D</a:t></a:r>
              </a:p></c:rich></c:tx>
            </c:title>
            """;

        var runs = ChartAxisTitleRuns.Read(xml, "ABCD", WorkbookTheme.Office);

        Assert.NotNull(runs);
        Assert.Equal(new CellColor(16, 32, 48), runs[0].Color);
        Assert.Equal(new CellColor(255, 255, 255), runs[1].Color);
        Assert.Equal(new CellColor(10, 48, 65), runs[2].Color);
        Assert.Equal(new CellColor(32, 64, 96), runs[3].Color);
    }

    [Fact]
    public void Read_ResolvesLuminanceModifiersAndIgnoresStaleText()
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p><a:r><a:rPr><a:solidFill>
                <a:srgbClr val="000000"><a:lumMod val="60000"/><a:lumOff val="40000"/></a:srgbClr>
              </a:solidFill></a:rPr><a:t>A</a:t></a:r></a:p></c:rich></c:tx>
            </c:title>
            """;

        var runs = ChartAxisTitleRuns.Read(xml, "A", WorkbookTheme.Office);

        Assert.NotNull(runs);
        Assert.Equal(new CellColor(102, 102, 102), runs[0].Color);
        Assert.Null(ChartAxisTitleRuns.Read(xml, "B", WorkbookTheme.Office));
    }

    [Fact]
    public void Read_ResolvesOpacityInOrderAndHonorsNoFillOverParagraphDefaults()
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p>
                <a:pPr><a:defRPr><a:solidFill><a:schemeClr val="accent1"><a:alpha val="25000"/></a:schemeClr></a:solidFill></a:defRPr></a:pPr>
                <a:r><a:t>A</a:t></a:r>
                <a:r><a:rPr><a:noFill/></a:rPr><a:t>B</a:t></a:r>
                <a:r><a:rPr><a:solidFill><a:srgbClr val="204060"><a:alpha val="80000"/><a:alphaMod val="50000"/><a:alphaOff val="10000"/></a:srgbClr></a:solidFill></a:rPr><a:t>C</a:t></a:r>
                <a:r><a:rPr><a:solidFill><a:srgbClr val="204060"/></a:solidFill></a:rPr><a:t>D</a:t></a:r>
              </a:p></c:rich></c:tx>
            </c:title>
            """;

        var runs = ChartAxisTitleRuns.Read(xml, "ABCD", WorkbookTheme.Office);
        Assert.NotNull(runs);
        Assert.Equal(.25, runs[0].Opacity, 6);
        Assert.Equal(0, runs[1].Opacity);
        Assert.Equal(.5, runs[2].Opacity, 6);
        Assert.Equal(1, runs[3].Opacity);
        Assert.Null(runs[1].Color);
    }
}
