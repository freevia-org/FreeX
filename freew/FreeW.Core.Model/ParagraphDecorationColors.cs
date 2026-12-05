using System.Globalization;

namespace FreeW.Core.Model;

/// <summary>One authored Word paragraph colour, either literal or theme-linked. Projection never changes its source.</summary>
public sealed record WordParagraphColor
{
    [System.Text.Json.Serialization.JsonConstructor]
    public WordParagraphColor(string? literalToken = null, WordThemeColor? theme = null)
    {
        if (literalToken is not null && theme is not null)
            throw new ArgumentException("A paragraph colour has exactly one authored source.");
        LiteralToken = literalToken; Theme = theme;
    }
    public string? LiteralToken { get; }
    public WordThemeColor? Theme { get; }
    private string? _resolved;
    private bool _projected;
    public string? ColorHex => _projected ? _resolved : Hex(Theme?.ValueToken ?? LiteralToken);

    public static WordParagraphColor Literal(string token) => new(token.TrimStart('#'));
    public static WordParagraphColor FromTheme(WordThemeColor reference) => new(theme: reference);

    internal WordParagraphColor Project(ThemeColorScheme scheme)
    {
        // A literal has no palette-derived state. Keep its authored identity and equality unchanged.
        if (Theme is null) return this;
        var rgb = Theme is { } source ? ThemeHex(scheme, source.ThemeToken) : null;
        var value = Hex(Theme?.ValueToken ?? LiteralToken);
        if (rgb is not null && Theme is { } theme)
        {
            var active = theme.TintHex ?? theme.ShadeHex;
            if (active is null) value = Hex(rgb);
            else if (active.Length == 2 && byte.TryParse(active, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var amount))
                value = TextEffectColor.ResolveWordLuminance(rgb, amount / 255.0,
                    theme.TintHex is not null ? 1 - amount / 255.0 : 0);
            else value = Hex(theme.ValueToken);
        }
        return this with { _resolved = value, _projected = true };
    }

    private static string? Hex(string? token)
    {
        var value = token?.TrimStart('#');
        return value is { Length: 6 } && value.All(Uri.IsHexDigit) ? "#" + value.ToUpperInvariant() : null;
    }

    private static string? ThemeHex(ThemeColorScheme scheme, string token) => token switch
    {
        "dark1" or "dk1" or "text1" or "tx1" => scheme.Dark1,
        "light1" or "lt1" or "background1" or "bg1" => scheme.Light1,
        "dark2" or "dk2" or "text2" or "tx2" => scheme.Dark2,
        "light2" or "lt2" or "background2" or "bg2" => scheme.Light2,
        "accent1" => scheme.Accent1, "accent2" => scheme.Accent2, "accent3" => scheme.Accent3,
        "accent4" => scheme.Accent4, "accent5" => scheme.Accent5, "accent6" => scheme.Accent6,
        "hyperlink" or "hlink" => scheme.Hyperlink, "followedHyperlink" or "folHlink" => scheme.FollowedHyperlink,
        _ => null,
    };
}

/// <summary>Native shading presence, pattern and its independent foreground/background channels.</summary>
public sealed record ParagraphShading
{
    public string? PatternToken { get; init; } = "clear";
    public WordParagraphColor? Foreground { get; init; }
    public WordParagraphColor? Background { get; init; }
    /// <summary>Immutable native payload for extensions and attributes outside the model.</summary>
    public string? SourceXml { get; init; }
    public bool IsNil => PatternToken == "nil";
    public static ParagraphShading Nil => new() { PatternToken = "nil" };
    internal ParagraphShading Project(ThemeColorScheme scheme) => this with
    { Foreground = Foreground?.Project(scheme), Background = Background?.Project(scheme) };
}

/// <summary>A single named native edge. Null edge means inherit; nil/none means explicitly off.</summary>
public sealed record ParagraphBorderStroke
{
    public string? StyleToken { get; init; } = "single";
    public double? WidthPt { get; init; }
    public double? SpacePt { get; init; }
    public bool? Shadow { get; init; }
    public bool? Frame { get; init; }
    public WordParagraphColor? Color { get; init; }
    public string? SourceXml { get; init; }
    public bool IsVisible => StyleToken is not ("nil" or "none");
    public static ParagraphBorderStroke Nil => new() { StyleToken = "nil" };
}

public sealed record ParagraphBorderEdges(
    ParagraphBorderStroke? Top = null, ParagraphBorderStroke? Left = null,
    ParagraphBorderStroke? Bottom = null, ParagraphBorderStroke? Right = null,
    ParagraphBorderStroke? Between = null, ParagraphBorderStroke? Bar = null)
{
    public IEnumerable<ParagraphBorderStroke> Values => new[] { Top, Left, Bottom, Right, Between, Bar }.OfType<ParagraphBorderStroke>();
    internal ParagraphBorderEdges Map(Func<ParagraphBorderStroke, ParagraphBorderStroke> map) => new(
        Top is null ? null : map(Top), Left is null ? null : map(Left), Bottom is null ? null : map(Bottom),
        Right is null ? null : map(Right), Between is null ? null : map(Between), Bar is null ? null : map(Bar));
}

/// <summary>Per-edge paragraph borders, with legacy whole-box authoring adapters.</summary>
public sealed record ParagraphBorder
{
    public ParagraphBorder(string ColorHex = "#000000", double WidthPt = 0.5, bool BottomOnly = false)
    {
        var stroke = new ParagraphBorderStroke { Color = WordParagraphColor.Literal(ColorHex), WidthPt = WidthPt, SpacePt = 0 };
        Edges = new(BottomOnly ? ParagraphBorderStroke.Nil : stroke, BottomOnly ? ParagraphBorderStroke.Nil : stroke,
            stroke, BottomOnly ? ParagraphBorderStroke.Nil : stroke, ParagraphBorderStroke.Nil, ParagraphBorderStroke.Nil);
    }

    [System.Text.Json.Serialization.JsonPropertyOrder(100)]
    public ParagraphBorderEdges Edges { get; init; }
    public string? SourceXml { get; init; }
    public bool HasVisibleEdges => Edges.Values.Any(edge => edge.IsVisible);
    private ParagraphBorderStroke? First => Edges.Values.FirstOrDefault(edge => edge.IsVisible);
    public string ColorHex
    {
        get => First?.Color?.ColorHex ?? "#000000";
        init => Edges = Edges.Map(edge => edge.IsVisible ? edge with { Color = WordParagraphColor.Literal(value) } : edge);
    }
    public double WidthPt
    {
        get => First?.WidthPt ?? 0.5;
        init => Edges = Edges.Map(edge => edge.IsVisible ? edge with { WidthPt = value } : edge);
    }
    public BorderLineStyle LineStyle
    {
        get => BorderLineStyles.FromToken(First?.StyleToken);
        init => Edges = Edges.Map(edge => edge.IsVisible ? edge with { StyleToken = BorderLineStyles.ToToken(value) } : edge);
    }
    private ParagraphBorderStroke Enabled(ParagraphBorderStroke? edge) => edge is { IsVisible: true } ? edge
        : (First ?? new ParagraphBorderStroke { WidthPt = 0.5, SpacePt = 0, Color = WordParagraphColor.Literal("000000") });
    public bool Top { get => Edges.Top?.IsVisible == true; init => Edges = Edges with { Top = value ? Enabled(Edges.Top) : ParagraphBorderStroke.Nil }; }
    public bool Left { get => Edges.Left?.IsVisible == true; init => Edges = Edges with { Left = value ? Enabled(Edges.Left) : ParagraphBorderStroke.Nil }; }
    public bool Bottom { get => Edges.Bottom?.IsVisible == true; init => Edges = Edges with { Bottom = value ? Enabled(Edges.Bottom) : ParagraphBorderStroke.Nil }; }
    public bool Right { get => Edges.Right?.IsVisible == true; init => Edges = Edges with { Right = value ? Enabled(Edges.Right) : ParagraphBorderStroke.Nil }; }
    public bool BottomOnly
    {
        get => Bottom && !Top && !Left && !Right && Edges.Between?.IsVisible != true && Edges.Bar?.IsVisible != true;
        init
        {
            if (value) Edges = Edges with { Top = ParagraphBorderStroke.Nil, Left = ParagraphBorderStroke.Nil,
                Bottom = Enabled(Edges.Bottom), Right = ParagraphBorderStroke.Nil,
                Between = ParagraphBorderStroke.Nil, Bar = ParagraphBorderStroke.Nil };
            else Edges = Edges with { Top = Enabled(Edges.Top), Left = Enabled(Edges.Left), Right = Enabled(Edges.Right) };
        }
    }
    public void Deconstruct(out string ColorHex, out double WidthPt, out bool BottomOnly) =>
        (ColorHex, WidthPt, BottomOnly) = (this.ColorHex, this.WidthPt, this.BottomOnly);

    public static ParagraphBorder FromNative(ParagraphBorderEdges edges, string? sourceXml = null) =>
        new() { Edges = edges, SourceXml = sourceXml };
    public static ParagraphBorder Cleared => FromNative(new(ParagraphBorderStroke.Nil, ParagraphBorderStroke.Nil,
        ParagraphBorderStroke.Nil, ParagraphBorderStroke.Nil, ParagraphBorderStroke.Nil, ParagraphBorderStroke.Nil));

    public static ParagraphBorder? Overlay(ParagraphBorder? inherited, ParagraphBorder? direct)
    {
        if (inherited is null) return direct;
        if (direct is null) return inherited;
        var a = inherited.Edges; var b = direct.Edges;
        return direct with { Edges = new(b.Top ?? a.Top, b.Left ?? a.Left, b.Bottom ?? a.Bottom,
            b.Right ?? a.Right, b.Between ?? a.Between, b.Bar ?? a.Bar) };
    }
    internal ParagraphBorder Project(ThemeColorScheme scheme) => this with
    { Edges = Edges.Map(edge => edge with { Color = edge.Color?.Project(scheme) }) };
}
