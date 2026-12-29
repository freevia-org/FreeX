using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class ImportedSmartArtVisualTests
{
    private const string Drawing = """
        <dsp:drawing xmlns:dsp="http://schemas.microsoft.com/office/drawing/2008/diagram"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
          <dsp:spTree>
            <dsp:grpSpPr><a:xfrm><a:chOff x="10" y="20"/><a:chExt cx="1000" cy="500"/></a:xfrm></dsp:grpSpPr>
            <dsp:sp><dsp:spPr>
              <a:xfrm><a:off x="110" y="70"/><a:ext cx="400" cy="200"/></a:xfrm>
              <a:prstGeom prst="rect"/><a:solidFill><a:srgbClr val="123456"/></a:solidFill>
              <a:ln><a:noFill/></a:ln>
            </dsp:spPr><dsp:txBody><a:p><a:r><a:rPr sz="1200"><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill></a:rPr>
              <a:t>Original</a:t></a:r></a:p></dsp:txBody></dsp:sp>
          </dsp:spTree>
        </dsp:drawing>
        """;

    [Fact]
    public void ImportedFlatDrawing_UsesAuthoredBoundsAndStyleUntilEdited()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        art.ImportedDrawing = new SmartArtImportedDrawing("", Drawing, art.DrawingSignature()!);

        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().FillHex.Should().Be("#123456");
        plan.Nodes.Single().TextHex.Should().Be("#FFFFFF");
        plan.Nodes.Single().FontSizeDip.Should().Be(16);
        var box = plan.LayoutGeometry!.Nodes.Single();
        (box.X, box.Y, box.Width, box.Height).Should().Be((20d, 10d, 80d, 40d));

        art.Nodes[0].Text = "Edited";
        var edited = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        edited.UsesImportedDrawing.Should().BeFalse();
        edited.Nodes.Single().Text.Should().Be("Edited");
    }

    [Theory]
    [InlineData("<a:prstGeom prst=\"rect\"/>", "<a:prstGeom prst=\"star5\"/>")]
    [InlineData("<a:off x=\"110\" y=\"70\"/>", "<a:off x=\"bad\" y=\"70\"/>")]
    [InlineData("<a:srgbClr val=\"123456\"/>", "<a:srgbClr val=\"123456\"><a:alpha val=\"50000\"/></a:srgbClr>")]
    public void UnsupportedDrawing_FallsBackAsAWhole(string from, string to)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.ImportedDrawing = new SmartArtImportedDrawing("", Drawing.Replace(from, to), art.DrawingSignature()!);
        ChartSmartArtVisualPlanner.BuildSmartArtPlan(art).UsesImportedDrawing.Should().BeFalse();
    }

    [Theory]
    [InlineData("<a:tint val=\"50000\"/><a:shade val=\"50000\"/>", "#404040")]
    [InlineData("<a:shade val=\"50000\"/><a:tint val=\"50000\"/>", "#808080")]
    [InlineData("<a:lumMod val=\"50000\"/><a:lumOff val=\"50000\"/>", "#808080")]
    public void ImportedThemeColors_ApplyTransformsInOrder(string transforms, string expected)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:srgbClr val=\"123456\"/>",
            $"<a:schemeClr val=\"accent1\">{transforms}</a:schemeClr>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art, DocumentTheme.Default);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().FillHex.Should().Be(expected);
    }
}
