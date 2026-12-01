namespace Free.Shared.Drawing;

/// <summary>Visual families used to approximate DrawingML preset pattern fills.</summary>
public enum DrawingMlPatternFillFamily
{
    Horizontal,
    Vertical,
    DownDiagonal,
    UpDiagonal,
    Cross,
    Dot,
    Brick,
    DiagonalCross,
}

/// <summary>Identifies which of the two DrawingML pattern colors paints a primitive.</summary>
public enum DrawingMlPatternFillColorRole
{
    Foreground,
    Background,
}

public readonly record struct DrawingMlPatternFillPoint(double X, double Y);

public abstract record DrawingMlPatternFillPrimitive(DrawingMlPatternFillColorRole ColorRole);

public sealed record DrawingMlPatternFillRectangle(
    double X,
    double Y,
    double Width,
    double Height,
    DrawingMlPatternFillColorRole ColorRole)
    : DrawingMlPatternFillPrimitive(ColorRole);

public sealed record DrawingMlPatternFillLine(
    DrawingMlPatternFillPoint Start,
    DrawingMlPatternFillPoint End,
    double StrokeWidth,
    DrawingMlPatternFillColorRole ColorRole)
    : DrawingMlPatternFillPrimitive(ColorRole);

public sealed record DrawingMlPatternFillEllipse(
    double CenterX,
    double CenterY,
    double RadiusX,
    double RadiusY,
    DrawingMlPatternFillColorRole ColorRole)
    : DrawingMlPatternFillPrimitive(ColorRole);

/// <summary>A framework-neutral tile recipe in screen coordinates (origin at top-left).</summary>
public sealed record DrawingMlPatternFillRecipe(
    DrawingMlPatternFillFamily Family,
    double TileWidth,
    double TileHeight,
    IReadOnlyList<DrawingMlPatternFillPrimitive> Primitives);

/// <summary>
/// Owns DrawingML preset-family bucketing and the shared tile geometry consumed by live and PDF renderers.
/// Unknown presets deliberately use the long-standing diagonal-cross fallback.
/// </summary>
public static class DrawingMlPatternFillPlanner
{
    private const int PercentTileSize = 20;
    private static readonly int[] s_percentColumnCodes = [0, 10, 5, 15, 2, 12, 7, 17, 4, 14, 9, 19, 1, 11, 6, 16, 3, 13, 8, 18];
    private static readonly int[,] s_percentRanks20x20 = CreatePercentRanks20x20();

    private static readonly IReadOnlyDictionary<DrawingMlPatternFillFamily, DrawingMlPatternFillRecipe> s_recipes =
        new Dictionary<DrawingMlPatternFillFamily, DrawingMlPatternFillRecipe>
        {
            [DrawingMlPatternFillFamily.Horizontal] = Recipe(
                DrawingMlPatternFillFamily.Horizontal,
                Line(0, 4, 8, 4)),
            [DrawingMlPatternFillFamily.Vertical] = Recipe(
                DrawingMlPatternFillFamily.Vertical,
                Line(4, 0, 4, 8)),
            [DrawingMlPatternFillFamily.DownDiagonal] = Recipe(
                DrawingMlPatternFillFamily.DownDiagonal,
                Line(0, 0, 8, 8)),
            [DrawingMlPatternFillFamily.UpDiagonal] = Recipe(
                DrawingMlPatternFillFamily.UpDiagonal,
                Line(0, 8, 8, 0)),
            [DrawingMlPatternFillFamily.Cross] = Recipe(
                DrawingMlPatternFillFamily.Cross,
                Line(0, 4, 8, 4),
                Line(4, 0, 4, 8)),
            [DrawingMlPatternFillFamily.Dot] = Recipe(
                DrawingMlPatternFillFamily.Dot,
                new DrawingMlPatternFillEllipse(4, 4, 1, 1, DrawingMlPatternFillColorRole.Foreground)),
            [DrawingMlPatternFillFamily.Brick] = Recipe(
                DrawingMlPatternFillFamily.Brick,
                12,
                8,
                Line(0, 0, 12, 0, 0.5),
                Line(6, 4, 12, 4, 0.5),
                Line(0, 4, 3, 4, 0.5),
                Line(6, 0, 6, 4, 0.5),
                Line(0, 4, 0, 8, 0.5),
                Line(12, 4, 12, 8, 0.5)),
            [DrawingMlPatternFillFamily.DiagonalCross] = Recipe(
                DrawingMlPatternFillFamily.DiagonalCross,
                Line(0, 0, 8, 8),
                Line(8, 0, 0, 8)),
        };

    public static DrawingMlPatternFillRecipe Plan(string? preset)
    {
        if (TryReadPercent(preset, out var percent))
            return PercentCoverage(percent);

        return preset switch
        {
        "narHorz" => NarrowLine(DrawingMlPatternFillFamily.Horizontal, horizontal: true),
        "narVert" => NarrowLine(DrawingMlPatternFillFamily.Vertical, horizontal: false),
        "dashHorz" => DashedLines(DrawingMlPatternFillFamily.Horizontal, horizontal: true),
        "dashVert" => DashedLines(DrawingMlPatternFillFamily.Vertical, horizontal: false),
        "wdDnDiag" => Recipe(DrawingMlPatternFillFamily.DownDiagonal, Line(0, 0, 8, 8, 2)),
        "wdUpDiag" => Recipe(DrawingMlPatternFillFamily.UpDiagonal, Line(0, 8, 8, 0, 2)),
        "smCheck" => Checkerboard(4),
        "lgCheck" => Checkerboard(8),
        "smGrid" => Grid(4),
        "lgGrid" => Grid(8),
        "dotGrid" => DottedGrid(),
        "openDmnd" => Diamond(DrawingMlPatternFillFamily.Cross, dotted: false),
        "solidDmnd" => SolidDiamond(),
        "dotDmnd" => Diamond(DrawingMlPatternFillFamily.Dot, dotted: true),
        "smConfetti" => Confetti(8, dense: false),
        "lgConfetti" => Confetti(12, dense: true),
        "medGray" => Checkerboard(4),
        "plaid" or "weave" => Plaid(),
        "zigZag" => ZigZag(),
        "wave" => Wave(),
        "diagBrick" or "shingle" => Recipe(DrawingMlPatternFillFamily.Brick,
            Line(0, 0, 8, 8, 0.75), Line(0, 4, 8, 0, 0.75)),
        "trellis" => Recipe(DrawingMlPatternFillFamily.DiagonalCross,
            Line(0, 0, 8, 8, 0.75), Line(8, 0, 0, 8, 0.75),
            Line(0, 0, 8, 0, 0.5), Line(0, 8, 8, 8, 0.5)),
        "sphere" => Spheres(),
        "divot" => Divots(),
            _ => RecipeFor(Classify(preset)),
        };
    }

    public static DrawingMlPatternFillRecipe RecipeFor(DrawingMlPatternFillFamily family) => s_recipes[family];

    public static DrawingMlPatternFillFamily Classify(string? preset) => preset switch
    {
        "horz" or "ltHorz" or "medGray" or "dkHorz" or "pct5" or "pct10" or "pct20"
            => DrawingMlPatternFillFamily.Horizontal,
        "vert" or "ltVert" or "dkVert" or "pct25" or "pct30"
            => DrawingMlPatternFillFamily.Vertical,
        "diagStripe" or "ltDnDiag" or "dkDnDiag" or "dnDiag" or "pct50"
            => DrawingMlPatternFillFamily.DownDiagonal,
        "ltUpDiag" or "dkUpDiag" or "upDiag" or "pct60" or "pct70"
            => DrawingMlPatternFillFamily.UpDiagonal,
        "cross" or "ltGrid" or "dkGrid" or "pct75" or "pct80"
            => DrawingMlPatternFillFamily.Cross,
        "dotGrid" or "dotDmnd" or "smGrid" or "pct90"
            => DrawingMlPatternFillFamily.Dot,
        "horzBrick" or "divot" or "weave"
            => DrawingMlPatternFillFamily.Brick,
        _ => DrawingMlPatternFillFamily.DiagonalCross,
    };

    private static DrawingMlPatternFillRecipe Recipe(
        DrawingMlPatternFillFamily family,
        params DrawingMlPatternFillPrimitive[] foregroundPrimitives) =>
        Recipe(family, 8, 8, foregroundPrimitives);

    private static DrawingMlPatternFillRecipe Recipe(
        DrawingMlPatternFillFamily family,
        double width,
        double height,
        params DrawingMlPatternFillPrimitive[] foregroundPrimitives) =>
        new(
            family,
            width,
            height,
            [
                new DrawingMlPatternFillRectangle(
                    0,
                    0,
                    width,
                    height,
                    DrawingMlPatternFillColorRole.Background),
                .. foregroundPrimitives,
            ]);

    private static DrawingMlPatternFillRecipe NarrowLine(DrawingMlPatternFillFamily family, bool horizontal) =>
        Recipe(family, 4, 4, horizontal ? Line(0, 2, 4, 2, 0.5) : Line(2, 0, 2, 4, 0.5));

    private static DrawingMlPatternFillRecipe DashedLines(DrawingMlPatternFillFamily family, bool horizontal)
    {
        var segments = new List<DrawingMlPatternFillPrimitive>();
        for (var start = 0; start < 8; start += 4)
            segments.Add(horizontal ? Line(start, 4, start + 2, 4) : Line(4, start, 4, start + 2));
        return Recipe(family, segments.ToArray());
    }

    private static DrawingMlPatternFillRecipe Checkerboard(int tileSize)
    {
        var half = tileSize / 2d;
        return Recipe(DrawingMlPatternFillFamily.Dot, tileSize, tileSize,
            new DrawingMlPatternFillRectangle(0, 0, half, half, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillRectangle(half, half, half, half, DrawingMlPatternFillColorRole.Foreground));
    }

    private static DrawingMlPatternFillRecipe Grid(int tileSize)
    {
        var middle = tileSize / 2d;
        return Recipe(DrawingMlPatternFillFamily.Cross, tileSize, tileSize,
            Line(0, middle, tileSize, middle, 0.5),
            Line(middle, 0, middle, tileSize, 0.5));
    }

    private static DrawingMlPatternFillRecipe PercentCoverage(int percent)
    {
        // DrawingML pct5..pct90 values are multiples of 5, so a 20x20 tile represents each
        // requested foreground coverage exactly (each percentage point is four pixels). The rank
        // ordering distributes coverage through the tile; Office's precise dot geometry still
        // requires a rendered-reference comparison.
        var foregroundPixelCount = percent * (PercentTileSize * PercentTileSize / 100);
        var primitives = new List<DrawingMlPatternFillPrimitive>(PercentTileSize * PercentTileSize + 1)
        {
            new DrawingMlPatternFillRectangle(0, 0, PercentTileSize, PercentTileSize, DrawingMlPatternFillColorRole.Background),
        };
        for (var y = 0; y < PercentTileSize; y++)
        for (var x = 0; x < PercentTileSize; x++)
        {
            if (s_percentRanks20x20[y, x] >= foregroundPixelCount)
                continue;
            primitives.Add(new DrawingMlPatternFillRectangle(x, y, 1, 1, DrawingMlPatternFillColorRole.Foreground));
        }

        return new DrawingMlPatternFillRecipe(
            DrawingMlPatternFillFamily.Dot,
            PercentTileSize,
            PercentTileSize,
            Array.AsReadOnly(primitives.ToArray()));
    }

    private static int[,] CreatePercentRanks20x20()
    {
        var ranks = new int[PercentTileSize, PercentTileSize];
        for (var y = 0; y < PercentTileSize; y++)
        for (var x = 0; x < PercentTileSize; x++)
        {
            // Each 20-rank band is a permutation matrix: it adds one pixel in every row and column.
            // The column-code permutation avoids a scan-order fill while preserving exact coverage
            // at every supported 5% increment.
            var band = (y + s_percentColumnCodes[x]) % PercentTileSize;
            ranks[y, x] = band * PercentTileSize + y;
        }

        return ranks;
    }

    private static bool TryReadPercent(string? preset, out int percent)
    {
        percent = preset switch
        {
            "pct5" => 5,
            "pct10" => 10,
            "pct20" => 20,
            "pct25" => 25,
            "pct30" => 30,
            "pct40" => 40,
            "pct50" => 50,
            "pct60" => 60,
            "pct70" => 70,
            "pct75" => 75,
            "pct80" => 80,
            "pct90" => 90,
            _ => 0,
        };
        return percent != 0;
    }

    private static DrawingMlPatternFillRecipe DottedGrid() =>
        Recipe(DrawingMlPatternFillFamily.Dot, 8, 8,
            new DrawingMlPatternFillEllipse(2, 2, 0.5, 0.5, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(6, 2, 0.5, 0.5, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(2, 6, 0.5, 0.5, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(6, 6, 0.5, 0.5, DrawingMlPatternFillColorRole.Foreground));

    private static DrawingMlPatternFillRecipe Diamond(DrawingMlPatternFillFamily family, bool dotted)
    {
        if (dotted)
            return Recipe(family, 8, 8,
                new DrawingMlPatternFillEllipse(4, 0, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground),
                new DrawingMlPatternFillEllipse(2, 2, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground),
                new DrawingMlPatternFillEllipse(6, 2, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground),
                new DrawingMlPatternFillEllipse(4, 4, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground),
                new DrawingMlPatternFillEllipse(2, 6, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground),
                new DrawingMlPatternFillEllipse(6, 6, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground));

        return Recipe(family, 8, 8,
            Line(4, 0, 8, 4), Line(8, 4, 4, 8), Line(4, 8, 0, 4), Line(0, 4, 4, 0));
    }

    private static DrawingMlPatternFillRecipe SolidDiamond()
    {
        var primitives = new List<DrawingMlPatternFillPrimitive>(8);
        for (var row = 0; row < 8; row++)
        {
            var width = row < 4 ? (row * 2) + 1 : ((7 - row) * 2) + 1;
            primitives.Add(new DrawingMlPatternFillRectangle(
                (8 - width) / 2d,
                row,
                width,
                1,
                DrawingMlPatternFillColorRole.Foreground));
        }

        return Recipe(DrawingMlPatternFillFamily.Dot, 8, 8, primitives.ToArray());
    }

    private static DrawingMlPatternFillRecipe Confetti(int tileSize, bool dense)
    {
        var points = dense
            ? new[] { (1.0, 2.0), (5.0, 1.0), (9.0, 4.0), (3.0, 8.0), (8.0, 10.0) }
            : new[] { (1.0, 1.0), (5.0, 3.0), (2.0, 6.0), (6.0, 7.0) };
        var primitives = points.Select((point, index) => index % 2 == 0
            ? (DrawingMlPatternFillPrimitive)new DrawingMlPatternFillRectangle(point.Item1, point.Item2, 1, 1, DrawingMlPatternFillColorRole.Foreground)
            : new DrawingMlPatternFillEllipse(point.Item1 + 0.5, point.Item2 + 0.5, 0.6, 0.6, DrawingMlPatternFillColorRole.Foreground)).ToArray();
        return Recipe(DrawingMlPatternFillFamily.Dot, tileSize, tileSize, primitives);
    }

    private static DrawingMlPatternFillRecipe Plaid() =>
        Recipe(DrawingMlPatternFillFamily.Cross, 8, 8,
            Line(0, 1, 8, 1, 1.5), Line(0, 5, 8, 5, 0.75),
            Line(1, 0, 1, 8, 1.5), Line(5, 0, 5, 8, 0.75));

    private static DrawingMlPatternFillRecipe ZigZag() =>
        Recipe(DrawingMlPatternFillFamily.UpDiagonal, 8, 4,
            Line(0, 0, 2, 4), Line(2, 4, 4, 0), Line(4, 0, 6, 4), Line(6, 4, 8, 0));

    private static DrawingMlPatternFillRecipe Wave() =>
        Recipe(DrawingMlPatternFillFamily.Horizontal, 8, 4,
            Line(0, 2, 2, 0), Line(2, 0, 4, 2), Line(4, 2, 6, 4), Line(6, 4, 8, 2));

    private static DrawingMlPatternFillRecipe Spheres() =>
        Recipe(DrawingMlPatternFillFamily.Dot, 8, 8,
            new DrawingMlPatternFillEllipse(2, 2, 1.4, 1.4, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(6, 2, 1.4, 1.4, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(2, 6, 1.4, 1.4, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(6, 6, 1.4, 1.4, DrawingMlPatternFillColorRole.Foreground));

    private static DrawingMlPatternFillRecipe Divots() =>
        Recipe(DrawingMlPatternFillFamily.Dot, 8, 8,
            new DrawingMlPatternFillEllipse(2, 2, 1.3, 0.7, DrawingMlPatternFillColorRole.Foreground),
            new DrawingMlPatternFillEllipse(6, 6, 1.3, 0.7, DrawingMlPatternFillColorRole.Foreground));

    private static DrawingMlPatternFillLine Line(
        double startX,
        double startY,
        double endX,
        double endY,
        double strokeWidth = 1) =>
        new(
            new DrawingMlPatternFillPoint(startX, startY),
            new DrawingMlPatternFillPoint(endX, endY),
            strokeWidth,
            DrawingMlPatternFillColorRole.Foreground);
}
