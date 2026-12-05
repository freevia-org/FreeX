using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>One captured paragraph fragment, after pagination and physical column placement.</summary>
public sealed record ParagraphDecorationFragment(
    object StoryOwner, Paragraph Source, int StoryOrdinal, int PageIndex, int ColumnIndex, int FragmentLane,
    double X, double Y, double Width, double Height, ParagraphFormatting Formatting,
    bool MirrorMargins = false)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

public sealed record ParagraphDecorationStroke(
    string EdgeName, ParagraphBorderStroke Source, double X1, double Y1, double X2, double Y2);

/// <summary>Captured groups contain only paint geometry; they cannot republish model formatting.</summary>
public sealed record ParagraphDecorationGroup(
    IReadOnlyList<ParagraphDecorationFragment> Fragments,
    IReadOnlyList<ParagraphDecorationStroke> Strokes);

public sealed record ParagraphDecorationStrokePaintPlan(
    ParagraphDecorationStroke Source, TableCellBorderEdgeVisualPlan Edge,
    IReadOnlyList<TableCellBorderVisualSegment> Segments);

public readonly record struct ParagraphDecorationInkBounds(double X,double Y,double Width,double Height)
{
    public double Bottom => Y+Height;
}

public static class ParagraphDecorationVisualPlanner
{
    public static bool HasInk(ParagraphFormatting formatting) => formatting.Border is not null
        || formatting.Shading is { IsNil: false } shade
            && (shade.Background?.ColorHex is not null || shade.PatternToken is not (null or "clear"));

    public static IReadOnlyList<ParagraphDecorationGroup> BuildGroups(
        IReadOnlyList<ParagraphDecorationFragment> fragments, double unitsPerPoint)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        if (!double.IsFinite(unitsPerPoint) || unitsPerPoint <= 0) throw new ArgumentOutOfRangeException(nameof(unitsPerPoint));
        var groups = new List<List<ParagraphDecorationFragment>>();
        var current = new Dictionary<object, Dictionary<(int Page, int Column, int Lane), List<ParagraphDecorationFragment>>>(ReferenceEqualityComparer.Instance);
        foreach (var fragment in fragments)
        {
            if (fragment.Width <= 0 || fragment.Height <= 0) continue;
            // Float split lanes, pages and columns are independent physical pieces of the same paragraph.
            if (!current.TryGetValue(fragment.StoryOwner, out var contexts))
                current[fragment.StoryOwner] = contexts = [];
            var key = (fragment.PageIndex, fragment.ColumnIndex, fragment.FragmentLane);
            if (contexts.TryGetValue(key, out var group) && CanFollow(group[^1], fragment)) group.Add(fragment);
            else { contexts[key] = [fragment]; groups.Add(contexts[key]); }
        }
        return groups.Select(group => new ParagraphDecorationGroup(group.AsReadOnly(), Strokes(group, unitsPerPoint))).ToArray();
    }

    /// <summary>The actual shared native/PDF stroke geometry, including double/wave extents.</summary>
    public static IReadOnlyList<ParagraphDecorationStrokePaintPlan> BuildStrokePlans(ParagraphDecorationGroup group,double unitsPerPoint)
    {
        ArgumentNullException.ThrowIfNull(group);
        if(!double.IsFinite(unitsPerPoint)||unitsPerPoint<=0)throw new ArgumentOutOfRangeException(nameof(unitsPerPoint));
        return group.Strokes.Select(stroke=>
        {
            var side=stroke.EdgeName switch
            {
                "bottom"=>TableCellBorderVisualEdge.Bottom,"right"=>TableCellBorderVisualEdge.Right,
                "bar" when group.Fragments[0].PageIndex%2==1=>TableCellBorderVisualEdge.Right,
                "left" or "bar"=>TableCellBorderVisualEdge.Left,_=>TableCellBorderVisualEdge.Top
            };
            var width=(stroke.Source.WidthPt??(stroke.EdgeName=="bar"?0:.5))*unitsPerPoint;
            var edge=new TableCellBorderEdgeVisualPlan(side,double.IsFinite(width)&&width>=0,
                BorderLineStyles.FromToken(stroke.Source.StyleToken),stroke.Source.Color?.ColorHex??"#000000",width,null);
            var segments=TableCellBorderVisualPlanner.BuildStrokeSegments(edge,Math.Min(stroke.X1,stroke.X2),Math.Min(stroke.Y1,stroke.Y2),
                Math.Max(stroke.X1,stroke.X2),Math.Max(stroke.Y1,stroke.Y2),0);
            return new ParagraphDecorationStrokePaintPlan(stroke,edge,segments);
        }).ToArray();
    }

    public static ParagraphDecorationInkBounds? InkBounds(ParagraphDecorationGroup group,double unitsPerPoint)
    {
        double left=double.PositiveInfinity,top=double.PositiveInfinity,right=double.NegativeInfinity,bottom=double.NegativeInfinity;
        void Include(double x1,double y1,double x2,double y2)
        {
            left=Math.Min(left,x1);top=Math.Min(top,y1);right=Math.Max(right,x2);bottom=Math.Max(bottom,y2);
        }
        foreach(var fragment in group.Fragments)
            if(fragment.Formatting.Shading is {IsNil:false} shade
                &&(shade.Background?.ColorHex is not null||shade.PatternToken is not(null or "clear")))
                Include(fragment.X,fragment.Y,fragment.Right,fragment.Bottom);
        foreach(var paint in BuildStrokePlans(group,unitsPerPoint))
        {
            // A zero-width native/PDF pen is a device hairline, not an absent border.
            var half=(paint.Edge.WidthDip>0?paint.Edge.WidthDip:1)/2;
            foreach(var segment in paint.Segments)
                Include(Math.Min(segment.X1Dip,segment.X2Dip)-half,Math.Min(segment.Y1Dip,segment.Y2Dip)-half,
                    Math.Max(segment.X1Dip,segment.X2Dip)+half,Math.Max(segment.Y1Dip,segment.Y2Dip)+half);
        }
        return double.IsPositiveInfinity(left)?null:new(left,top,right-left,bottom-top);
    }

    private static bool CanFollow(ParagraphDecorationFragment before, ParagraphDecorationFragment next)
    {
        if (!ReferenceEquals(before.StoryOwner, next.StoryOwner) || before.PageIndex != next.PageIndex
            || before.ColumnIndex != next.ColumnIndex || before.FragmentLane != next.FragmentLane
            || next.Y < before.Y || !SameBorders(before.Formatting.BorderDefinition, next.Formatting.BorderDefinition)) return false;
        if (ReferenceEquals(before.Source, next.Source)) return true;
        // Borders group adjoining paragraphs only; matching data cannot connect a foreign/replaced owner.
        return next.StoryOrdinal == before.StoryOrdinal + 1
            && Math.Abs(before.X - next.X) < 0.01 && Math.Abs(before.Right - next.Right) < 0.01;
    }

    private static bool SameBorders(ParagraphBorder? a, ParagraphBorder? b)
    {
        if (a is null || b is null) return a is null && b is null;
        bool Same(ParagraphBorderStroke? x, ParagraphBorderStroke? y) =>
            x is null || y is null ? x is null && y is null
            : x.StyleToken == y.StyleToken && x.WidthPt == y.WidthPt && x.SpacePt == y.SpacePt
                && x.Shadow == y.Shadow && x.Frame == y.Frame && x.Color?.Theme == y.Color?.Theme
                && x.Color?.LiteralToken == y.Color?.LiteralToken && x.Color?.ColorHex == y.Color?.ColorHex;
        var x = a.Edges; var y = b.Edges;
        return Same(x.Top,y.Top) && Same(x.Left,y.Left) && Same(x.Bottom,y.Bottom)
            && Same(x.Right,y.Right) && Same(x.Between,y.Between) && Same(x.Bar,y.Bar);
    }

    private static IReadOnlyList<ParagraphDecorationStroke> Strokes(List<ParagraphDecorationFragment> group, double scale)
    {
        var result = new List<ParagraphDecorationStroke>();
        if (group[0].Formatting.BorderDefinition is not { } border) return result;
        var edges = border.Edges;
        var left = group.Min(item => item.X); var right = group.Max(item => item.Right);
        var top = group.Min(item => item.Y); var bottom = group.Max(item => item.Bottom);
        void Add(string name, ParagraphBorderStroke? stroke, double x1, double y1, double x2, double y2)
        {
            if (stroke is { IsVisible: true }) result.Add(new(name,stroke,x1,y1,x2,y2));
        }
        double Space(ParagraphBorderStroke? edge) => (edge?.SpacePt ?? 0) * scale;
        Add("top",edges.Top,left,top-Space(edges.Top),right,top-Space(edges.Top));
        Add("bottom",edges.Bottom,left,bottom+Space(edges.Bottom),right,bottom+Space(edges.Bottom));
        Add("left",edges.Left,left-Space(edges.Left),top,left-Space(edges.Left),bottom);
        Add("right",edges.Right,right+Space(edges.Right),top,right+Space(edges.Right),bottom);
        for (var index=0;index+1<group.Count;index++)
        {
            var current=group[index]; var next=group[index+1];
            if (!ReferenceEquals(current.Source,next.Source))
                // The native between.space is ignored; the preceding paragraph owns its following spacing.
                Add("between",edges.Between,left,current.Bottom+current.Formatting.SpaceAfterPt*scale,right,
                    current.Bottom+current.Formatting.SpaceAfterPt*scale);
        }
        if (group[0].MirrorMargins)
        {
            var insideLeft=group[0].PageIndex%2==0;
            var x=insideLeft ? left-Space(edges.Bar) : right+Space(edges.Bar);
            Add("bar",edges.Bar,x,top,x,bottom);
        }
        return result.AsReadOnly();
    }
}
