using Avalonia;
using Avalonia.Media;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public partial class DocumentView
{
    private sealed record ParagraphDecorationItem(Rect Rect, ParagraphFormatting Formatting, Paragraph Source, int BlockIndex, int FragmentLane)
    {
        // Retain existing three-value geometry consumers while carrying the actual source/fragment ownership.
        public void Deconstruct(out Rect rect, out ParagraphShading? shading, out ParagraphBorder? border) =>
            (rect,shading,border)=(Rect,Formatting.Shading,Formatting.Border);
    }

    private IReadOnlyList<ParagraphDecorationGroup> BodyParagraphDecorationGroups() =>
        ParagraphDecorationVisualPlanner.BuildGroups(_paragraphDecorations.Select(item => new ParagraphDecorationFragment(
            _doc,item.Source,item.BlockIndex,PageIndexFromPageSpaceY(item.Rect.Top+0.01),ColumnIndexFor(item.Rect.X),item.FragmentLane,
            item.Rect.X,item.Rect.Y,item.Rect.Width,item.Rect.Height,item.Formatting,_doc.Page.MirrorMargins)).ToArray(),PxPerPoint);

    private string ParagraphPatternBackground(ParagraphShading shading) =>
        shading.Background?.ColorHex ?? _doc.Page.BackgroundColorHex ?? "#FFFFFF";
    private static string ParagraphPatternForeground(ParagraphShading shading) => shading.Foreground?.ColorHex ?? "#000000";

    private void DrawBodyParagraphDecorations(DrawingContext context)
    {
        var patternBrushes=new Dictionary<(string Token,string Foreground,string Background),IBrush>();
        foreach (var item in _paragraphDecorations)
        {
            if (item.Formatting.Shading is not { IsNil: false } shading) continue;
            if (shading.PatternToken is null or "clear")
            {
                if (shading.Background?.ColorHex is { } fill) context.FillRectangle(BrushFor(fill),item.Rect);
            }
            else if (shading.PatternToken == "solid")
                context.FillRectangle(BrushFor(ParagraphPatternForeground(shading)),item.Rect);
            else
            {
                var key=(shading.PatternToken,ParagraphPatternForeground(shading),ParagraphPatternBackground(shading));
                if (!patternBrushes.TryGetValue(key,out var brush))
                    patternBrushes[key]=brush=BuildAvaloniaPatternBrush(ShapeFill.Patterned(key.Item1,key.Item2,key.Item3),
                        WordShadingPatternFillPlanner.Plan(key.Item1));
                context.FillRectangle(brush,item.Rect);
            }
        }
        foreach (var group in BodyParagraphDecorationGroups())
        {
            var page=group.Fragments[0].PageIndex;
            using var clip=_viewMode==DocumentViewMode.PrintLayout && page>=0
                ? context.PushClip(new Rect(_pageLeft,_surfacePlan.PageTopDip(page),_pageWidth,_pageHeightPx)) : (IDisposable?)null;
            foreach (var stroke in group.Strokes)
            {
                var edge=ParagraphStrokePlan(stroke);
                DashStyle? dash=edge.IsDashed ? new DashStyle([4,3],0) : edge.IsDotted ? new DashStyle([1,2],0) : null;
                var pen=new Pen(BrushFor(edge.ColorHex),edge.WidthDip,dash);
                foreach (var segment in ParagraphStrokeSegments(stroke,edge))
                    context.DrawLine(pen,new Point(segment.X1Dip,segment.Y1Dip),new Point(segment.X2Dip,segment.Y2Dip));
            }
        }
    }

    private TableCellBorderEdgeVisualPlan ParagraphStrokePlan(ParagraphDecorationStroke stroke)
    {
        var edge=stroke.EdgeName switch { "bottom"=>TableCellBorderVisualEdge.Bottom,
            "right"=>TableCellBorderVisualEdge.Right, "left" or "bar"=>TableCellBorderVisualEdge.Left,
            _=>TableCellBorderVisualEdge.Top };
        var width=(stroke.Source.WidthPt ?? (stroke.EdgeName == "bar" ? 0 : 0.5))*PxPerPoint;
        return new(edge,double.IsFinite(width) && width>=0,BorderLineStyles.FromToken(stroke.Source.StyleToken),
            stroke.Source.Color?.ColorHex ?? "#000000",width,null);
    }

    private static IReadOnlyList<TableCellBorderVisualSegment> ParagraphStrokeSegments(
        ParagraphDecorationStroke stroke,TableCellBorderEdgeVisualPlan edge) =>
        TableCellBorderVisualPlanner.BuildStrokeSegments(edge,Math.Min(stroke.X1,stroke.X2),Math.Min(stroke.Y1,stroke.Y2),
            Math.Max(stroke.X1,stroke.X2),Math.Max(stroke.Y1,stroke.Y2),0);

    private IReadOnlyDictionary<int,IReadOnlyList<PdfDrawOp>> BuildBodyParagraphDecorationPdfOps(double pageHeightPt)
    {
        var pages=new Dictionary<int,List<PdfDrawOp>>();
        List<PdfDrawOp> Page(int index)
        {
            if (!pages.TryGetValue(index,out var ops)) pages[index]=ops=[];
            return ops;
        }
        foreach (var item in _paragraphDecorations)
        {
            var index=PageIndexFromPageSpaceY(item.Rect.Top+0.01);
            if (index<0 || item.Formatting.Shading is not { IsNil: false } shading) continue;
            var top=_surfacePlan.PageTopDip(index);
            var rect=item.Rect.Intersect(new Rect(_pageLeft,top,_pageWidth,_pageHeightPx));
            if (rect.Width<=0 || rect.Height<=0) continue;
            var x=(rect.Left-_pageLeft)/PxPerPoint;var y=pageHeightPt-(rect.Bottom-top)/PxPerPoint;
            var width=rect.Width/PxPerPoint;var height=rect.Height/PxPerPoint;var ops=Page(index);
            if (shading.PatternToken is null or "clear")
            {
                if (shading.Background?.ColorHex is { } fill) ops.Add(new PdfFillRect(x,y,width,height,ParseColor(fill)));
            }
            else if (shading.PatternToken == "solid")
                ops.Add(new PdfFillRect(x,y,width,height,ParseColor(ParagraphPatternForeground(shading))));
            else ops.Add(new PdfFillRectPattern(x,y,width,height,new PdfPatternFill(PdfPatternKind.Dot,
                ParseColor(ParagraphPatternForeground(shading)),ParseColor(ParagraphPatternBackground(shading)),1/PxPerPoint)
                { WordPatternToken=shading.PatternToken }));
        }
        foreach (var group in BodyParagraphDecorationGroups())
        {
            var index=group.Fragments[0].PageIndex;
            if (index<0) continue;
            var top=_surfacePlan.PageTopDip(index);var ops=Page(index);
            foreach (var stroke in group.Strokes)
            {
                var edge=ParagraphStrokePlan(stroke);if (!edge.IsVisible) continue;
                var contours=ParagraphStrokeSegments(stroke,edge).Select(segment=>new PdfPathContour(
                    new PdfPathPoint((segment.X1Dip-_pageLeft)/PxPerPoint,pageHeightPt-(segment.Y1Dip-top)/PxPerPoint),
                    [PdfPathSegment.LineTo(new PdfPathPoint((segment.X2Dip-_pageLeft)/PxPerPoint,
                        pageHeightPt-(segment.Y2Dip-top)/PxPerPoint))],false)).ToArray();
                var width=edge.WidthDip/PxPerPoint;
                var dash=edge.IsDashed ? new PdfDashPattern([4*width,3*width]) : edge.IsDotted ? new PdfDashPattern([width,2*width]) : null;
                ops.Add(new PdfPath(contours,null,ParseColor(edge.ColorHex),width,dash));
            }
        }
        return pages.ToDictionary(pair=>pair.Key,pair=>(IReadOnlyList<PdfDrawOp>)pair.Value);
    }
}
