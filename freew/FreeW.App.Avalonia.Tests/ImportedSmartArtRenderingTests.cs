using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ImportedSmartArtRenderingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutlineOnlyOrTranslucentShape_PreservesPdfStroke(bool translucent)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var art = SmartArt.Create(SmartArtKind.List, ["Semantic"]);
            art.WidthPt = 150;
            art.HeightPt = 75;
            const string drawing = """
                <d:drawing xmlns:d="http://schemas.microsoft.com/office/drawing/2008/diagram"
                           xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <d:spTree>
                    <d:grpSpPr><a:xfrm><a:chOff x="0" y="0"/><a:chExt cx="1000" cy="500"/></a:xfrm></d:grpSpPr>
                    <d:sp><d:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1000" cy="500"/></a:xfrm>
                      <a:prstGeom prst="rect"/><a:noFill/><a:ln w="19050"><a:solidFill><a:srgbClr val="112233"/></a:solidFill></a:ln>
                    </d:spPr><d:txBody><a:p><a:r><a:t>Outline</a:t></a:r></a:p></d:txBody></d:sp>
                  </d:spTree>
                </d:drawing>
                """;
            var source = translucent ? drawing.Replace("<a:noFill/>",
                "<a:solidFill><a:srgbClr val=\"123456\"><a:alpha val=\"50000\"/></a:srgbClr></a:solidFill>") : drawing;
            if (translucent)
                source = source.Replace("<a:srgbClr val=\"112233\"/>",
                    "<a:srgbClr val=\"112233\"><a:alpha val=\"40000\"/></a:srgbClr>");
            art.ImportedDrawing = new SmartArtImportedDrawing("", source, art.DrawingSignature()!);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromSmartArt(art));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var paths = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfPath>();
            if (translucent)
            {
                var groups = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfOpacityGroup>().ToList();
                groups.Should().ContainSingle(group => group.Opacity == 0.5);
                groups.Single(group => group.Opacity == 0.4).Ops.OfType<PdfPath>()
                    .Should().ContainSingle(path => path.FillColor == null && path.StrokeColor == new PdfColor(17, 34, 51));
            }
            else
                paths.Should().ContainSingle(path => path.FillColor == null && path.StrokeColor == new PdfColor(17, 34, 51));
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ScreenAndPdfUseImportedDrawingInsteadOfGalleryLayout(int alphaMode)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var art = SmartArt.Create(SmartArtKind.List, ["Semantic"]);
            art.WidthPt = 150;
            art.HeightPt = 75;
            const string drawing = """
                <d:drawing xmlns:d="http://schemas.microsoft.com/office/drawing/2008/diagram"
                           xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <d:spTree>
                    <d:grpSpPr><a:xfrm><a:chOff x="0" y="0"/><a:chExt cx="1000" cy="500"/></a:xfrm></d:grpSpPr>
                    <d:sp><d:spPr><a:xfrm><a:off x="100" y="50"/><a:ext cx="800" cy="200"/></a:xfrm>
                      <a:custGeom><a:pathLst><a:path w="100" h="100">
                        <a:moveTo><a:pt x="0" y="0"/></a:moveTo>
                        <a:lnTo><a:pt x="100" y="0"/></a:lnTo>
                        <a:cubicBezTo><a:pt x="100" y="50"/><a:pt x="50" y="100"/><a:pt x="0" y="100"/></a:cubicBezTo>
                        <a:close/>
                      </a:path></a:pathLst></a:custGeom><a:gradFill><a:gsLst>
                        <a:gs pos="0"><a:srgbClr val="123456"/></a:gs>
                        <a:gs pos="100000"><a:srgbClr val="FFFFFF"/></a:gs>
                      </a:gsLst><a:lin ang="0"/></a:gradFill>
                    </d:spPr><d:txBody><a:p><a:r><a:rPr sz="1200" b="1" i="1"/><a:t>Cached</a:t></a:r>
                      <a:r><a:rPr sz="900" u="sng" strike="sngStrike"><a:solidFill><a:srgbClr val="CC2200"/></a:solidFill><a:latin typeface="Arial"/></a:rPr><a:t> label</a:t></a:r></a:p></d:txBody></d:sp>
                  </d:spTree>
                </d:drawing>
                """;
            var source = alphaMode != 0 ? drawing
                .Replace("<a:srgbClr val=\"123456\"/>", "<a:srgbClr val=\"123456\"><a:alpha val=\"50000\"/></a:srgbClr>")
                .Replace("<a:srgbClr val=\"FFFFFF\"/>", $"<a:srgbClr val=\"FFFFFF\"><a:alpha val=\"{(alphaMode == 1 ? 50000 : 25000)}\"/></a:srgbClr>") : drawing;
            art.ImportedDrawing = new SmartArtImportedDrawing("", source, art.DrawingSignature()!);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromSmartArt(art));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var screen = new global::Avalonia.Media.DrawingGroup();
            using (var context = screen.Open())
                view.Render(context);
            screen.Children.Should().NotBeEmpty();
            var pages = view.BuildPdfContent().Pages;
            var ops = pages.SelectMany(page => page.Ops).ToList();
            var gradient = alphaMode == 1
                ? ops.OfType<PdfOpacityGroup>().Single(group => group.Opacity == 0.5).Ops.OfType<PdfPathLinearGradient>().Single()
                : ops.OfType<PdfPathLinearGradient>().Single();
            if (alphaMode == 2)
                gradient.FillGradient!.Stops.Select(stop => stop.Opacity).Should().Equal(0.5, 0.25);
            gradient.Contours.Single().Segments.Should().Contain(segment => segment.Kind == PdfPathSegmentKind.CubicBezier);
            var text = pages.SelectMany(page => Text(page.Ops)).ToList();
            string.Concat(text).Should().Contain("Cached");
            text.Should().NotContain("Semantic");
            pages.SelectMany(page => TextOps(page.Ops)).Where(t => t.Face == PdfFontFace.BoldItalic)
                .Select(t => t.Text).Aggregate(string.Concat).Should().Be("Cached");
            var labels = pages.SelectMany(page => TextOps(page.Ops)).ToList();
            labels.Where(t => t.Face == PdfFontFace.Regular).Select(t => t.Text).Aggregate(string.Concat)
                .Trim().Should().Be("label");
            labels.First(t => t.Face == PdfFontFace.Regular).X.Should()
                .BeGreaterThan(labels.First(t => t.Face == PdfFontFace.BoldItalic).X);
            labels.Where(t => t.Face == PdfFontFace.Regular).Should().OnlyContain(t => t.Color == new PdfColor(204, 34, 0));
            labels.Where(t => t.Face == PdfFontFace.Regular).Should().OnlyContain(t => t.FontFamily == "Arial"
                && t.FontSize < labels.First(b => b.Face == PdfFontFace.BoldItalic).FontSize);
            pages.SelectMany(p => Lines(p.Ops)).Count(line => line.Color == new PdfColor(204, 34, 0)).Should().Be(2);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task MixedDirectionLabel_ExportsShapedGlyphs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var art = SmartArt.Create(SmartArtKind.List, ["Semantic"]);
            art.WidthPt = 150;
            art.HeightPt = 75;
            const string drawing = """
                <d:drawing xmlns:d="http://schemas.microsoft.com/office/drawing/2008/diagram"
                           xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <d:spTree>
                    <d:grpSpPr><a:xfrm><a:chOff x="0" y="0"/><a:chExt cx="1000" cy="500"/></a:xfrm></d:grpSpPr>
                    <d:sp><d:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="1000" cy="500"/></a:xfrm>
                      <a:prstGeom prst="rect"/><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill>
                    </d:spPr><d:txBody><a:p><a:r><a:rPr sz="1200"/><a:t>Hello &#x627;&#x644;&#x639;&#x631;&#x628;&#x64A;&#x629;</a:t></a:r></a:p></d:txBody></d:sp>
                  </d:spTree>
                </d:drawing>
                """;
            art.ImportedDrawing = new SmartArtImportedDrawing("", drawing, art.DrawingSignature()!);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromSmartArt(art));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var labels = view.BuildPdfContent().Pages.SelectMany(p => TextOps(p.Ops)).ToList();
            labels.Should().Contain(t => t.Text.Contains('\u0627') && t.Glyphs != null && t.Glyphs.Count > 0);
            string.Concat(labels.Select(t => t.Text)).Should().Contain("Hello");
        });
        ran.Should().BeTrue();
    }

    private static IEnumerable<string> Text(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfText text) yield return text.Text;
            if (operation is PdfClipGroup clip)
                foreach (var nested in Text(clip.Ops)) yield return nested;
            if (operation is PdfRotationGroup rotation)
                foreach (var nested in Text(rotation.Ops)) yield return nested;
        }
    }

    private static IEnumerable<PdfText> TextOps(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfText text) yield return text;
            if (operation is PdfClipGroup clip)
                foreach (var nested in TextOps(clip.Ops)) yield return nested;
            if (operation is PdfRotationGroup rotation)
                foreach (var nested in TextOps(rotation.Ops)) yield return nested;
        }
    }

    private static IEnumerable<PdfLine> Lines(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfLine line) yield return line;
            if (operation is PdfClipGroup clip)
                foreach (var nested in Lines(clip.Ops)) yield return nested;
        }
    }
}
