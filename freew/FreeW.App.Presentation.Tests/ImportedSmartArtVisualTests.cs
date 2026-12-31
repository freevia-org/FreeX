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
    [InlineData(50000, 0.5, 1, 1)]
    [InlineData(25000, 1, 0.5, 0.25)]
    public void ImportedGradient_PreservesStopOpacity(int secondAlpha, double brushOpacity, double firstOpacity, double lastOpacity)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var gradient = $"<a:gradFill><a:gsLst><a:gs pos=\"0\"><a:srgbClr val=\"123456\"><a:alpha val=\"50000\"/></a:srgbClr></a:gs>"
            + $"<a:gs pos=\"100000\"><a:srgbClr val=\"FFFFFF\"><a:alpha val=\"{secondAlpha}\"/></a:srgbClr></a:gs></a:gsLst><a:lin ang=\"0\"/></a:gradFill>";
        var drawing = Drawing.Replace("<a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill>", gradient);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var node = plan.Nodes.Single();
        node.FillOpacity.Should().Be(brushOpacity);
        node.FillGradient!.GradientStops.Select(stop => stop.Opacity).Should().Equal(firstOpacity, lastOpacity);
    }

    [Theory]
    [InlineData("<a:redOff val=\"20000\"/><a:greenMod val=\"50000\"/><a:blue val=\"100000\"/>", "#451AFF")]
    [InlineData("<a:hue val=\"7200000\"/>", "#00FF00")]
    [InlineData("<a:sat val=\"0\"/>", "#808080")]
    [InlineData("<a:hueOff val=\"7200000\"/>", "#00FF00")]
    public void ImportedColor_ResolvesOrderedChannelTransforms(string transforms, string expected)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:srgbClr val=\"123456\"/>",
            $"<a:srgbClr val=\"FF0000\">{transforms}</a:srgbClr>");
        if (transforms.Contains("redOff", StringComparison.Ordinal))
            drawing = drawing.Replace("val=\"FF0000\"", "val=\"123456\"", StringComparison.Ordinal);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().FillHex.Should().Be(expected);
    }

    [Fact]
    public void ImportedOutline_ResolvesAlphaIndependentlyOfFill()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:ln><a:noFill/></a:ln>",
            "<a:ln w=\"19050\"><a:solidFill><a:srgbClr val=\"112233\"><a:alpha val=\"40000\"/></a:srgbClr></a:solidFill></a:ln>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().BorderOpacity.Should().BeApproximately(0.4, 0.00001);
        plan.Nodes.Single().FillOpacity.Should().Be(1);
    }

    [Fact]
    public void ImportedSolidFill_ResolvesAlphaTransformsInOrder()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:srgbClr val=\"123456\"/>",
            "<a:srgbClr val=\"123456\"><a:alpha val=\"50000\"/><a:alphaMod val=\"50000\"/><a:alphaOff val=\"10000\"/></a:srgbClr>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().FillHex.Should().Be("#123456");
        plan.Nodes.Single().FillOpacity.Should().BeApproximately(0.35, 0.00001);
    }

    [Fact]
    public void ImportedNoFill_PreservesTransparentShapeAndRejectsConflictingFills()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill>", "<a:noFill/>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().NoFill.Should().BeTrue();
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing.Replace("<a:noFill/>",
            "<a:noFill/><a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill>"), art.DrawingSignature()!);
        ChartSmartArtVisualPlanner.BuildSmartArtPlan(art).UsesImportedDrawing.Should().BeFalse();
    }

    [Theory]
    [InlineData("parallelogram", false, 10d)]
    [InlineData("trapezoid", false, 10d)]
    [InlineData("parallelogram", true, 20d)]
    [InlineData("trapezoid", true, 20d)]
    public void ImportedSlantedPreset_UsesShortSideForGuide(string preset, bool authored, double inset)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        var geometry = authored
            ? $"<a:prstGeom prst=\"{preset}\"><a:avLst><a:gd name=\"adj\" fmla=\"val 50000\"/></a:avLst></a:prstGeom>"
            : $"<a:prstGeom prst=\"{preset}\"/>";
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>", geometry);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);

        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var points = plan.LayoutGeometry!.Nodes.Single().PolygonPoints;
        points.Should().Equal(preset == "parallelogram"
            ? [new SmartArtLayoutPoint(20 + inset, 10), new(100, 10), new(100 - inset, 50), new(20, 50)]
            : [new SmartArtLayoutPoint(20 + inset, 10), new(100 - inset, 10), new(100, 50), new(20, 50)]);
    }

    [Theory]
    [InlineData("rtTriangle", 3, 20d, 10d)]
    [InlineData("hexagon", 6, 30d, 10d)]
    [InlineData("octagon", 8, 30d, 10d)]
    [InlineData("plus", 12, 50d, 10d)]
    public void ImportedPolygon_ProjectsAuthoredAdjustment(string preset, int count, double firstX, double firstY)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        var geometry = preset == "rtTriangle" ? "<a:prstGeom prst=\"rtTriangle\"/>"
            : $"<a:prstGeom prst=\"{preset}\"><a:avLst><a:gd name=\"adj\" fmla=\"val 25000\"/></a:avLst></a:prstGeom>";
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>", geometry);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var points = plan.LayoutGeometry!.Nodes.Single().PolygonPoints;
        points.Should().HaveCount(count);
        points[0].Should().Be(new SmartArtLayoutPoint(firstX, firstY));
        points.All(p => p.X >= 20 && p.X <= 100 && p.Y >= 10 && p.Y <= 50).Should().BeTrue();
    }

    [Theory]
    [InlineData("rightArrow", 20d, 20d)]
    [InlineData("leftArrow", 100d, 20d)]
    [InlineData("upArrow", 40d, 50d)]
    [InlineData("downArrow", 40d, 10d)]
    [InlineData("leftRightArrow", 20d, 30d)]
    [InlineData("upDownArrow", 60d, 10d)]
    public void ImportedArrowPreservesDirectionAndAdjustment(string preset, double firstX, double firstY)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>",
            $"<a:prstGeom prst=\"{preset}\"><a:avLst><a:gd name=\"adj1\" fmla=\"val 50000\"/>"
            + "<a:gd name=\"adj2\" fmla=\"val 50000\"/></a:avLst></a:prstGeom>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);

        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var points = plan.LayoutGeometry!.Nodes.Single().PolygonPoints;
        points.Should().HaveCount(preset is "leftRightArrow" or "upDownArrow" ? 10 : 7);
        points[0].Should().Be(new SmartArtLayoutPoint(firstX, firstY));
        points.All(p => p.X >= 20 && p.X <= 100 && p.Y >= 10 && p.Y <= 50).Should().BeTrue();
    }

    [Theory]
    [InlineData("lgDashDot", true)]
    [InlineData("unknownDash", false)]
    public void ImportedOutlineDash_PreservesSupportedPresets(string dash, bool supported)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:ln><a:noFill/></a:ln>",
            $"<a:ln w=\"19050\"><a:solidFill><a:srgbClr val=\"112233\"/></a:solidFill><a:prstDash val=\"{dash}\"/></a:ln>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);

        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().Be(supported);
        if (supported)
        {
            plan.Nodes.Single().BorderDashStyle.Should().Be(dash);
            plan.Nodes.Single().BorderThickness.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void ImportedMixedEmphasis_ProducesRunOffsets()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:t>Original</a:t></a:r>",
            "<a:t>Original</a:t></a:r><a:r><a:rPr sz=\"1200\" b=\"1\"><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill></a:rPr><a:t> bold</a:t></a:r>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().LabelEmphasis.Should().Equal(
            new SmartArtLabelEmphasis(0, 8, false, false, "#FFFFFF"), new SmartArtLabelEmphasis(8, 5, true, false, "#FFFFFF"));
    }

    [Fact]
    public void ImportedColorOnlyRuns_ProduceDistinctResolvedColors()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:t>Original</a:t></a:r>",
            "<a:t>Original</a:t></a:r><a:r><a:rPr sz=\"1200\"><a:solidFill><a:srgbClr val=\"CC2200\"/></a:solidFill></a:rPr><a:t> red</a:t></a:r>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().LabelEmphasis.Select(run => run.ColorHex).Should().Equal("#FFFFFF", "#CC2200");
    }

    [Fact]
    public void ImportedMixedFonts_ProducesRelativeSizesAndFamilies()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:t>Original</a:t></a:r>",
            "<a:t>Original</a:t></a:r><a:r><a:rPr sz=\"900\"><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:latin typeface=\"Arial\"/></a:rPr><a:t> small</a:t></a:r>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var spans = plan.Nodes.Single().LabelEmphasis;
        spans.Should().HaveCount(2);
        spans[1].FontScale.Should().BeApproximately(0.75, 0.00001);
        spans[1].FontFamilyName.Should().Be("Arial");
    }

    [Fact]
    public void ImportedDecoratedLabel_PreservesEvenUniformDecorations()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.ImportedDrawing = new SmartArtImportedDrawing("", Drawing.Replace(
            "<a:rPr sz=\"1200\">", "<a:rPr sz=\"1200\" u=\"sng\" strike=\"sngStrike\">"), art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var span = plan.Nodes.Single().LabelEmphasis.Single();
        span.Underline.Should().BeTrue();
        span.Strike.Should().BeTrue();
    }

    [Fact]
    public void ImportedMixedDirectionLabel_IsRetainedForShaping()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("Original</a:t>", "Hello \u0627\u0644\u0639\u0631\u0628\u064a\u0629</a:t>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().LabelEmphasis.Should().ContainSingle();
        SmartArtLabelDirection.RightToLeftBase(plan.Nodes.Single().Text).Should().BeFalse();
        SmartArtLabelDirection.RightToLeftBase("\u0627\u0644\u0639\u0631\u0628\u064a\u0629 Hello").Should().BeTrue();
    }

    [Theory]
    [InlineData("b=\"1\" i=\"true\"", true, true)]
    [InlineData("b=\"true\" i=\"0\"", true, false)]
    [InlineData("b=\"false\" i=\"1\"", false, true)]
    [InlineData("b=\"0\" i=\"false\"", false, false)]
    public void ImportedUniformEmphasis_IsPreserved(string attributes, bool bold, bool italic)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:rPr sz=\"1200\">", $"<a:rPr sz=\"1200\" {attributes}>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        plan.Nodes.Single().Bold.Should().Be(bold);
        plan.Nodes.Single().Italic.Should().Be(italic);
    }

    [Theory]
    [InlineData("<a:prstGeom prst=\"rect\"/>", "<a:prstGeom prst=\"star5\"/>")]
    [InlineData("<a:off x=\"110\" y=\"70\"/>", "<a:off x=\"bad\" y=\"70\"/>")]
    [InlineData("<a:srgbClr val=\"123456\"/>", "<a:srgbClr val=\"123456\"><a:alpha val=\"invalid\"/></a:srgbClr>")]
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

    [Theory]
    [InlineData("ellipse", 64)]
    [InlineData("triangle", 3)]
    [InlineData("diamond", 4)]
    [InlineData("chevron", 6)]
    [InlineData("rightArrow", 7)]
    public void ImportedPresetShapes_ProduceVectorContours(string preset, int pointCount)
    {
        var art = SmartArt.Create(SmartArtKind.Process, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        art.ImportedDrawing = new SmartArtImportedDrawing("",
            Drawing.Replace("prst=\"rect\"", $"prst=\"{preset}\""), art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var box = plan.LayoutGeometry!.Nodes.Single();
        box.PolygonPoints.Should().HaveCount(pointCount);
        box.PolygonPoints.Should().OnlyContain(p => p.X >= 20 - 0.0001 && p.X <= 100.0001
            && p.Y >= 10 - 0.0001 && p.Y <= 50.0001);
    }

    [Fact]
    public void ImportedArrow_UsesAuthoredShaftAndHeadGuides()
    {
        var art = SmartArt.Create(SmartArtKind.Process, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>",
            "<a:prstGeom prst=\"rightArrow\"><a:avLst><a:gd name=\"adj1\" fmla=\"val 25000\"/>"
            + "<a:gd name=\"adj2\" fmla=\"val 75000\"/></a:avLst></a:prstGeom>");
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var points = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art).LayoutGeometry!.Nodes.Single().PolygonPoints;
        points[0].Should().Be(new SmartArtLayoutPoint(20, 25));
        points[2].Should().Be(new SmartArtLayoutPoint(70, 10));
        points[3].Should().Be(new SmartArtLayoutPoint(100, 30));
    }

    [Fact]
    public void ImportedCustomPath_ProjectsLinesAndBezierCurves()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        const string custom = """
            <a:custGeom><a:pathLst><a:path w="100" h="100">
              <a:moveTo><a:pt x="0" y="0"/></a:moveTo>
              <a:lnTo><a:pt x="100" y="0"/></a:lnTo>
              <a:cubicBezTo><a:pt x="100" y="50"/><a:pt x="50" y="100"/><a:pt x="0" y="100"/></a:cubicBezTo>
              <a:quadBezTo><a:pt x="0" y="50"/><a:pt x="0" y="0"/></a:quadBezTo><a:close/>
            </a:path></a:pathLst></a:custGeom>
            """;
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>", custom);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var path = plan.LayoutGeometry!.Nodes.Single().CustomPath!;
        path.Start.Should().Be(new CustomShapePathPoint(20, 10));
        path.IsClosed.Should().BeTrue();
        path.Commands.Should().HaveCount(3);
        path.Commands[0].Should().Be(new CustomShapePathCommand(CustomShapePathCommandKind.LineTo, new(100, 10)));
        path.Commands[1].Should().Be(new CustomShapePathCommand(CustomShapePathCommandKind.CubicBezierTo,
            new(20, 50), new(100, 30), new(60, 50)));
        path.Commands[2].Kind.Should().Be(CustomShapePathCommandKind.CubicBezierTo);
        path.Commands[2].ControlPoint1!.Value.Y.Should().BeApproximately(50 - 20 * 2d / 3, 0.00001);
        path.Commands[2].ControlPoint2!.Value.Y.Should().BeApproximately(10 + 20 * 2d / 3, 0.00001);
        path.Commands[2].Point.Should().Be(path.Start);
    }

    [Theory]
    [InlineData(5400000, 60d, 50d)]
    [InlineData(-5400000, 60d, 10d)]
    [InlineData(21600000, 100d, 30d)]
    public void ImportedCustomArc_ProjectsSignedSweep(int sweep, double endX, double endY)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        art.WidthPt = 150;
        art.HeightPt = 75;
        var custom = "<a:custGeom><a:pathLst><a:path w=\"100\" h=\"100\">"
            + "<a:moveTo><a:pt x=\"100\" y=\"50\"/></a:moveTo>"
            + $"<a:arcTo wR=\"50\" hR=\"50\" stAng=\"0\" swAng=\"{sweep}\"/>"
            + "<a:lnTo><a:pt x=\"0\" y=\"0\"/></a:lnTo><a:close/>"
            + "</a:path></a:pathLst></a:custGeom>";
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>", custom);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var commands = plan.LayoutGeometry!.Nodes.Single().CustomPath!.Commands;
        var arc = commands.Take(commands.Count - 1).ToList();
        arc.Should().HaveCount(sweep == 21600000 ? 4 : 1);
        arc.Should().OnlyContain(c => c.Kind == CustomShapePathCommandKind.CubicBezierTo);
        arc[^1].Point.X.Should().BeApproximately(endX, 0.00001);
        arc[^1].Point.Y.Should().BeApproximately(endY, 0.00001);
    }

    [Theory]
    [InlineData("<a:pt x=\"0\" y=\"0\"/>", "<a:pt x=\"wd2\" y=\"0\"/>")]
    [InlineData("<a:close/>", "<a:moveTo><a:pt x=\"0\" y=\"0\"/></a:moveTo><a:close/>")]
    public void UnsupportedCustomPath_FallsBack(string from, string to)
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        const string custom = "<a:custGeom><a:pathLst><a:path w=\"100\" h=\"100\">"
            + "<a:moveTo><a:pt x=\"0\" y=\"0\"/></a:moveTo>"
            + "<a:lnTo><a:pt x=\"100\" y=\"0\"/></a:lnTo>"
            + "<a:lnTo><a:pt x=\"0\" y=\"100\"/></a:lnTo><a:close/>"
            + "</a:path></a:pathLst></a:custGeom>";
        var drawing = Drawing.Replace("<a:prstGeom prst=\"rect\"/>", custom.Replace(from, to));
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        ChartSmartArtVisualPlanner.BuildSmartArtPlan(art).UsesImportedDrawing.Should().BeFalse();
    }

    [Fact]
    public void ImportedLinearGradient_PreservesAngleAndTransformedStops()
    {
        var art = SmartArt.Create(SmartArtKind.List, ["Original"]);
        var drawing = Drawing.Replace("<a:solidFill><a:srgbClr val=\"123456\"/></a:solidFill>", """
            <a:gradFill><a:gsLst>
              <a:gs pos="0"><a:srgbClr val="000000"><a:tint val="50000"/></a:srgbClr></a:gs>
              <a:gs pos="100000"><a:srgbClr val="123456"/></a:gs>
            </a:gsLst><a:lin ang="5400000" scaled="1"/></a:gradFill>
            """);
        art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
        var plan = ChartSmartArtVisualPlanner.BuildSmartArtPlan(art);
        plan.UsesImportedDrawing.Should().BeTrue();
        var gradient = plan.Nodes.Single().FillGradient!;
        gradient.GradientAngle.Should().Be(5400000);
        gradient.GradientStops.Select(s => (s.Position, s.ColorHex))
            .Should().Equal((0, "#808080"), (100000, "#123456"));
    }
}
