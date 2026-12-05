using UglyToad.PdfPig.Core;
using System.Text.Json;
using Avalonia.Media;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using UglyToad.PdfPig.Graphics.Core;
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
        CaptureNativeDiagnostic(view,bitmap);
        try
        {
            AssertNativeSeparator(view,bitmap,document);
            using var output=new MemoryStream();FreeWAvaloniaPdfExport.Save(view,output).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf=PdfDocument.Open(output.ToArray());pdf.NumberOfPages.Should().Be(1);
            var paths=pdf.GetPage(1).ExperimentalAccess.Paths.Where(path=>path.IsStroked).ToArray();
            paths.Where(path=>Hex(path.StrokeColor)=="#11AABB").Should().ContainSingle("one boundary between actual paragraphs, never between wrapped lines");
            paths.Where(path=>Hex(path.StrokeColor)=="#CC2233").Should().ContainSingle("the joined group has one top edge");
            paths.Where(path=>Hex(path.StrokeColor)=="#2255CC").Should().ContainSingle("the joined group has one bottom edge");
            first.Formatting.Should().BeSameAs(formatting);second.Formatting.Should().BeSameAs(formatting);
        }
        finally { CapturePdfDiagnostic(view); }
    },CancellationToken.None);

    private static void AssertNativeSeparator(DocumentView view,SKBitmap bitmap,TextDocument document)
    {
        const double scale=4d/3;var color=Color.Parse("#11AABB");
        var drawing=new DrawingGroup();using(var context=drawing.Open())view.Render(context);
        var strokes=new List<(Rect Bounds,double Width)>();var papers=new List<Rect>();
        Visit(drawing,Matrix.Identity);
        var paper=papers.Should().ContainSingle("the controlled fixture has one actual page").Which;
        var stroke=strokes.Should().ContainSingle("wrapped lines must not add extra between primitives").Which;
        stroke.Width.Should().BeApproximately(scale,.0001,"the authored separator is one point");
        stroke.Bounds.Height.Should().Be(0);
        stroke.Bounds.X.Should().BeApproximately(paper.Left+document.Page.MarginLeftPt*scale-2,.001);
        stroke.Bounds.Width.Should().BeApproximately((document.Page.WidthPt-document.Page.MarginLeftPt-document.Page.MarginRightPt)*scale+4,.001);
        var boundary=view.GetBlockTop(1);boundary.Should().BeGreaterThan(view.GetBlockTop(0)+18*scale,
            "the first paragraph genuinely wraps before the second paragraph begins");
        stroke.Bounds.Y.Should().BeApproximately(boundary,.001,
            "the zero-spacing fixture's separator belongs at the actual next paragraph boundary");
        var firstX=(int)Math.Ceiling(stroke.Bounds.Left+4);var lastX=(int)Math.Floor(stroke.Bounds.Right-4);
        var firstY=(int)Math.Ceiling(stroke.Bounds.Y-stroke.Width/2-.5);
        var lastY=(int)Math.Floor(stroke.Bounds.Y+stroke.Width/2-.5);
        var visible=0;var columns=0;var coverage=0d;
        for(var x=firstX;x<lastX;x++)
        {
            var column=false;
            for(var y=firstY;y<=lastY;y++)
            {
                var pixel=bitmap.GetPixel(x,y);var alpha=(255-pixel.Red)/(255d-color.R);
                if(pixel.Alpha!=255 || alpha<.1 || alpha>1
                    || Math.Abs(pixel.Green-(255-alpha*(255-color.G)))>2
                    || Math.Abs(pixel.Blue-(255-alpha*(255-color.B)))>2)continue;
                visible++;coverage+=alpha;column=true;
            }
            if(column)columns++;
        }
        visible.Should().BeGreaterThan(20,"actual pixels inside the stroke must match source cyan composited over white");
        columns.Should().BeGreaterThan((int)((lastX-firstX)*.8),"visible source-compatible coverage must span the separator");
        coverage.Should().BeGreaterThan((lastX-firstX)*stroke.Width*.5);

        void Visit(DrawingGroup group,Matrix parent)
        {
            var transform=(group.Transform?.Value??Matrix.Identity)*parent;
            foreach(var child in group.Children)
                if(child is DrawingGroup nested)Visit(nested,transform);
                else if(child is GeometryDrawing { Geometry: { } geometry } item)
                {
                    var bounds=geometry.Bounds.TransformToAABB(transform);
                    if(item.Brush is ISolidColorBrush fill && fill.Color==Colors.White
                        && Math.Abs(bounds.Width-document.Page.WidthPt*scale)<.001
                        && Math.Abs(bounds.Height-document.Page.HeightPt*scale)<.001)papers.Add(bounds);
                    if(item.Brush is not null || item.Pen is not {Brush:ISolidColorBrush brush} pen || brush.Color!=color)continue;
                    brush.Opacity.Should().Be(1);brush.Color.A.Should().Be(255);
                    transform.M11.Should().Be(1);transform.M22.Should().Be(1);
                    transform.M12.Should().Be(0);transform.M21.Should().Be(0);
                    strokes.Add((bounds,pen.Thickness));
                }
        }
    }

    private static string? DiagnosticDirectory => Environment.GetEnvironmentVariable("FREEX_PARAGRAPH_DECORATION_DIAGNOSTIC");

    private static void CaptureNativeDiagnostic(DocumentView view,SKBitmap bitmap)
    {
        if(DiagnosticDirectory is not { Length: >0 } directory)return;
        Directory.CreateDirectory(directory);
        try
        {
            using(var png=bitmap.Encode(SKEncodedImageFormat.Png,100))
                File.WriteAllBytes(Path.Combine(directory,"native.png"),png.ToArray());
            var drawing=new DrawingGroup();using(var context=drawing.Open())view.Render(context);
            var strokes=new List<object>();var samples=new List<object>();Visit(drawing,Matrix.Identity);
            File.WriteAllText(Path.Combine(directory,"native-strokes.json"),JsonSerializer.Serialize(new {strokes,samples},new JsonSerializerOptions {WriteIndented=true}));
            void Visit(DrawingGroup group,Matrix parent)
            {
                var transform=(group.Transform?.Value??Matrix.Identity)*parent;
                foreach(var child in group.Children)
                    if(child is DrawingGroup nested)Visit(nested,transform);
                    else if(child is GeometryDrawing { Geometry: { } geometry,Brush:null,Pen:{Brush:ISolidColorBrush brush} pen })
                    {
                        var bounds=geometry.Bounds.TransformToAABB(transform);
                        strokes.Add(new {color=brush.Color.ToString(),brushOpacity=brush.Opacity,width=pen.Thickness,
                            type=geometry.GetType().Name,bounds=new {bounds.X,bounds.Y,bounds.Width,bounds.Height},
                            transform=new {transform.M11,transform.M12,transform.M21,transform.M22,transform.M31,transform.M32}});
                        if(brush.Color.R!=17 || brush.Color.G!=170 || brush.Color.B!=187)continue;
                        var x=Math.Clamp((int)Math.Floor((bounds.Left+bounds.Right)/2),0,bitmap.Width-1);
                        var rows=new List<object>();var histogram=new Dictionary<string,int>();
                        var from=Math.Max(0,(int)Math.Floor(bounds.Top-pen.Thickness-3));
                        var to=Math.Min(bitmap.Height-1,(int)Math.Ceiling(bounds.Bottom+pen.Thickness+3));
                        for(var y=from;y<=to;y++)
                        {
                            var pixel=bitmap.GetPixel(x,y);
                            rows.Add(new {x,y,pixel.Red,pixel.Green,pixel.Blue,pixel.Alpha});
                            for(var column=Math.Max(0,(int)Math.Ceiling(bounds.Left));column<Math.Min(bitmap.Width,(int)Math.Floor(bounds.Right));column++)
                            {
                                var value=bitmap.GetPixel(column,y).ToString();histogram[value]=histogram.GetValueOrDefault(value)+1;
                            }
                        }
                        samples.Add(new {centerX=x,rows,histogram=histogram.OrderByDescending(pair=>pair.Value).Take(20).ToArray()});
                    }
            }
        }
        catch(Exception error) { File.WriteAllText(Path.Combine(directory,"native-diagnostic-error.txt"),error.ToString()); }
    }

    private static void CapturePdfDiagnostic(DocumentView view)
    {
        if(DiagnosticDirectory is not { Length: >0 } directory)return;
        Directory.CreateDirectory(directory);
        try
        {
            using var output=new MemoryStream();var backend=FreeWAvaloniaPdfExport.Save(view,output).Backend;
            File.WriteAllBytes(Path.Combine(directory,"public-save.pdf"),output.ToArray());
            using var pdf=PdfDocument.Open(output.ToArray());var strokes=new List<object>();
            for(var page=1;page<=pdf.NumberOfPages;page++)
                foreach(var path in pdf.GetPage(page).ExperimentalAccess.Paths.Where(path=>path.IsStroked))
                {
                    var lines=path.SelectMany(subpath=>subpath.Commands.OfType<PdfSubpath.Line>()).Select(line=>new
                        {x1=line.From.X,y1=line.From.Y,x2=line.To.X,y2=line.To.Y}).ToArray();
                    strokes.Add(new {page,color=Hex(path.StrokeColor),width=(double)path.LineWidth,lines});
                }
            File.WriteAllText(Path.Combine(directory,"pdf-strokes.json"),JsonSerializer.Serialize(new {backend=backend.ToString(),pages=pdf.NumberOfPages,strokes},new JsonSerializerOptions {WriteIndented=true}));
        }
        catch(Exception error) { File.WriteAllText(Path.Combine(directory,"pdf-diagnostic-error.txt"),error.ToString()); }
    }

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
