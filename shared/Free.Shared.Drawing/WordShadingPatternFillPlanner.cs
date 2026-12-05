namespace Free.Shared.Drawing;

/// <summary>Word shading masks using the existing neutral two-colour tile primitives.</summary>
public static class WordShadingPatternFillPlanner
{
    // Ordered dispersed grain provides actual foreground area. Its phase/frequency is not a Word bitmap claim.
    private static readonly int[,] Bayer = {
        {0,48,12,60,3,51,15,63}, {32,16,44,28,35,19,47,31},
        {8,56,4,52,11,59,7,55}, {40,24,36,20,43,27,39,23},
        {2,50,14,62,1,49,13,61}, {34,18,46,30,33,17,45,29},
        {10,58,6,54,9,57,5,53}, {42,26,38,22,41,25,37,21}
    };

    public static double? Percentage(string? token) => token switch
    {
        "pct12" => 12.5, "pct37" => 37.5, "pct62" => 62.5, "pct87" => 87.5,
        "pct5" => 5, "pct10" => 10, "pct15" => 15, "pct20" => 20, "pct25" => 25,
        "pct30" => 30, "pct35" => 35, "pct40" => 40, "pct45" => 45, "pct50" => 50,
        "pct55" => 55, "pct60" => 60, "pct65" => 65, "pct70" => 70, "pct75" => 75,
        "pct80" => 80, "pct85" => 85, "pct90" => 90, "pct95" => 95, _ => null,
    };

    public static DrawingMlPatternFillRecipe Plan(string? token)
    {
        var primitives = new List<DrawingMlPatternFillPrimitive>
        { new DrawingMlPatternFillRectangle(0,0,8,8,DrawingMlPatternFillColorRole.Background) };
        if (Percentage(token) is { } percentage)
        {
            var pixels = (int)Math.Round(percentage * 64 / 100);
            for (var y=0;y<8;y++)
                for (var x=0;x<8;)
                {
                    if (Bayer[y,x]>=pixels) { x++; continue; }
                    var first=x;
                    while (x<8 && Bayer[y,x]<pixels) x++;
                    primitives.Add(new DrawingMlPatternFillRectangle(first,y,x-first,1,DrawingMlPatternFillColorRole.Foreground));
                }
        }
        else if (token == "solid")
            primitives.Add(new DrawingMlPatternFillRectangle(0,0,8,8,DrawingMlPatternFillColorRole.Foreground));
        else if (token is not (null or "clear" or "nil"))
        {
            var thin=token.StartsWith("thin",StringComparison.Ordinal); var width=thin ? 1d : 2d;
            void Line(double x1,double y1,double x2,double y2) => primitives.Add(new DrawingMlPatternFillLine(
                new(x1,y1),new(x2,y2),width,DrawingMlPatternFillColorRole.Foreground));
            switch (token)
            {
                case "horzStripe": case "thinHorzStripe": Line(0,4,8,4); break;
                case "vertStripe": case "thinVertStripe": Line(4,0,4,8); break;
                // Word's reverse/fore diagonal is a backslash in this top-down tile space.
                // Its ordinary/back diagonal is a slash (MS-DOC Ipat 0x10/0x11/0x16/0x17).
                case "reverseDiagStripe": case "thinReverseDiagStripe": Line(0,0,8,8); break;
                case "diagStripe": case "thinDiagStripe": Line(0,8,8,0); break;
                case "horzCross": case "thinHorzCross": Line(0,4,8,4); Line(4,0,4,8); break;
                case "diagCross": case "thinDiagCross": Line(0,0,8,8); Line(0,8,8,0); break;
            }
        }
        return new(DrawingMlPatternFillFamily.Dot,8,8,primitives.AsReadOnly());
    }
}
