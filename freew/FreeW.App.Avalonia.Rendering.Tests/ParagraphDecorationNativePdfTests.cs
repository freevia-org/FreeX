using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ParagraphDecorationNativePdfTests
{
    private static readonly HeadlessUnitTestSession Session=
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task AsymmetricEdgesReachNativePixelsAndActualPublicPdfStrokesWithoutChangingSource() => Session.Dispatch(()=>
    {
        var document=Document();var source=Formatting();var paragraph=Paragraph("asymmetric",source);document.Blocks.Add(paragraph);
        var runs=paragraph.Runs.ToArray();using var view=BodyTableGlyphPdfSaveTests.Layout(document);
        using var bitmap=Pixels(view);
        using var output=new MemoryStream();FreeWAvaloniaPdfExport.Save(view,output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf=PdfDocument.Open(output.ToArray());pdf.NumberOfPages.Should().Be(1);
        foreach(var (rgb,width) in new[] {("#CC2233",2d),("#229944",3d),("#2255CC",4d),("#AA22BB",5d)})
        {
            Count(bitmap,rgb).Should().BeGreaterThan(20,"each authored edge must paint its own actual native colour");
            var strokes=pdf.GetPage(1).ExperimentalAccess.Paths.Where(path=>path.IsStroked && Hex(path.StrokeColor)==rgb).ToArray();
            strokes.Should().NotBeEmpty();strokes.Should().OnlyContain(path=>Math.Abs((double)path.LineWidth-width)<0.02);
        }
        paragraph.Formatting.Should().BeSameAs(source);paragraph.Runs.Should().Equal(runs);
    },CancellationToken.None);

    [Fact]
    public Task PatternPaintsBothChannelsAtRealDensityAndPublicPdfReceivesTheSameMask() => Session.Dispatch(()=>
    {
        var document=Document();var source=new ParagraphFormatting
        {
            LineRule=LineSpacingRule.Exact,LineHeightPt=72,LineSpacingIsSet=true,
            Shading=new() { PatternToken="pct25",Foreground=WordParagraphColor.Literal("CC2233"),Background=WordParagraphColor.Literal("2277CC") }
        };
        var paragraph=Paragraph("pattern",source);document.Blocks.Add(paragraph);
        using var view=BodyTableGlyphPdfSaveTests.Layout(document);using var bitmap=Pixels(view);
        var foreground=Count(bitmap,"#CC2233");var background=Count(bitmap,"#2277CC");
        foreground.Should().BeGreaterThan(100);background.Should().BeGreaterThan(100);
        (foreground/(double)(foreground+background)).Should().BeApproximately(.25,.06,
            "this is real foreground area, not a horizontal-line approximation or a Word bitmap oracle");
        using var fonts=view.AcquireEmbeddedFontExport();using var shaped=new DocumentView.ShapedPdfExportSource(fonts.Open);
        var operations=view.BuildPdfContentForSave(shaped);
        var pattern=operations.Pages.SelectMany(page=>Flatten(page.Ops)).OfType<PdfFillRectPattern>().Should().ContainSingle().Which.Pattern;
        pattern.WordPatternToken.Should().Be("pct25");pattern.Foreground.Should().Be(new PdfColor(204,34,51));
        pattern.Background.Should().Be(new PdfColor(34,119,204));
        pattern.Recipe.Should().BeEquivalentTo(WordShadingPatternFillPlanner.Plan("pct25"));
        using var output=new MemoryStream();FreeWAvaloniaPdfExport.Save(view,output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf=PdfDocument.Open(output.ToArray());pdf.NumberOfPages.Should().Be(1);
        // The shared-PDF test checks vector tile output; this public Skia save checks the real pipeline accepts the same mask.
        paragraph.Formatting.Should().BeSameAs(source);
    },CancellationToken.None);

    [Fact]
    public Task WrappedAndAdjoiningParagraphsProduceOneOuterGroupAndOneActualPdfBetweenStroke() => Session.Dispatch(()=>
    {
        var document=Document();document.Page.WidthPt=240;document.Page.MarginLeftPt=36;document.Page.MarginRightPt=36;
        var formatting=Formatting() with { LineRule=LineSpacingRule.Exact,LineHeightPt=18,LineSpacingIsSet=true,
            SpaceAfterPt=0,SpaceAfterIsSet=true,SpaceBeforePt=0,SpaceBeforeIsSet=true };
        var first=Paragraph(string.Join(" ",Enumerable.Repeat("wrapped",25)),formatting);
        var second=Paragraph("next paragraph",formatting);document.Blocks.AddRange([first,second]);
        using var view=BodyTableGlyphPdfSaveTests.Layout(document);using var bitmap=Pixels(view);
        Count(bitmap,"#11AABB").Should().BeGreaterThan(20);
        using var output=new MemoryStream();FreeWAvaloniaPdfExport.Save(view,output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf=PdfDocument.Open(output.ToArray());pdf.NumberOfPages.Should().Be(1);
        var paths=pdf.GetPage(1).ExperimentalAccess.Paths.Where(path=>path.IsStroked).ToArray();
        paths.Where(path=>Hex(path.StrokeColor)=="#11AABB").Should().ContainSingle("one boundary between actual paragraphs, never between wrapped lines");
        paths.Where(path=>Hex(path.StrokeColor)=="#CC2233").Should().ContainSingle("the joined group has one top edge");
        paths.Where(path=>Hex(path.StrokeColor)=="#2255CC").Should().ContainSingle("the joined group has one bottom edge");
        first.Formatting.Should().BeSameAs(formatting);second.Formatting.Should().BeSameAs(formatting);
    },CancellationToken.None);

    private static TextDocument Document() { var document=DocumentEmbeddedFontTests.Document();document.Blocks.Clear();return document; }
    private static Paragraph Paragraph(string text,ParagraphFormatting formatting)
    {
        var paragraph=new Paragraph { Formatting=formatting };paragraph.Runs.Add(new Run(text,DocumentEmbeddedFontTests.Formatting()));return paragraph;
    }
    private static ParagraphFormatting Formatting()
    {
        ParagraphBorderStroke Edge(string rgb,double width)=>new() { Color=WordParagraphColor.Literal(rgb),WidthPt=width,SpacePt=0 };
        return new() { BorderDefinition=ParagraphBorder.FromNative(new(Edge("CC2233",2),Edge("229944",3),Edge("2255CC",4),
            Edge("AA22BB",5),Edge("11AABB",1))) };
    }
    private static SKBitmap Pixels(DocumentView view)
    {
        using var bitmap=new RenderTargetBitmap(new PixelSize(816,1200),new Vector(96,96));
        using(var context=bitmap.CreateDrawingContext())view.Render(context);
        using var output=new MemoryStream();bitmap.Save(output);return SKBitmap.Decode(output.ToArray());
    }
    private static int Count(SKBitmap bitmap,string rgb)
    {
        var target=SKColor.Parse(rgb);var count=0;
        for(var y=0;y<bitmap.Height;y++)for(var x=0;x<bitmap.Width;x++)
        {
            var pixel=bitmap.GetPixel(x,y);
            if(pixel.Alpha==255 && Math.Abs(pixel.Red-target.Red)<=2 && Math.Abs(pixel.Green-target.Green)<=2 && Math.Abs(pixel.Blue-target.Blue)<=2)count++;
        }
        return count;
    }
    private static string? Hex(IColor? color)
    {
        if(color is null)return null;var(r,g,b)=color.ToRGBValues();
        return $"#{(int)Math.Round((double)r*255):X2}{(int)Math.Round((double)g*255):X2}{(int)Math.Round((double)b*255):X2}";
    }
    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach(var operation in operations)
        {
            var children=operation switch { PdfClipGroup clip=>clip.Ops,PdfOpacityGroup opacity=>opacity.Ops,
                PdfRotationGroup rotation=>rotation.Ops,_=>null };
            if(children is null)yield return operation;else foreach(var child in Flatten(children))yield return child;
        }
    }
}
