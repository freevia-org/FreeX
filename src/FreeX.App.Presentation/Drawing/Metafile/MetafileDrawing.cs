namespace FreeX.App.Presentation.Drawing.Metafile;

/// <summary>An sRGB color with straight (not premultiplied) alpha.</summary>
public readonly record struct MetafileColor(byte R, byte G, byte B, byte A = 255);

/// <summary>A point in the metafile's device space.</summary>
public readonly record struct MetafilePoint(double X, double Y);

/// <summary>An axis-aligned rectangle in the metafile's device space.</summary>
public readonly record struct MetafileRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>Horizontal placement of a text run relative to its reference point.</summary>
public enum MetafileTextAnchor
{
    Left,
    Center,
    Right,
}

/// <summary>Vertical placement of a text run relative to its reference point.</summary>
public enum MetafileTextBaseline
{
    Top,
    Baseline,
    Bottom,
}

/// <summary>
/// A host-neutral display list decoded from a Windows metafile (EMF). Every coordinate is already in
/// the metafile's device space; <see cref="Bounds"/> is the area that maps onto the destination
/// rectangle when the picture is drawn (Excel stretches an OLE preview to fill its object frame).
/// Hosts replay <see cref="Commands"/> in order with their own drawing APIs.
/// </summary>
public sealed record MetafileDrawing(MetafileRect Bounds, IReadOnlyList<MetafileCommand> Commands);

/// <summary>One drawing operation in a <see cref="MetafileDrawing"/>.</summary>
public abstract record MetafileCommand;

/// <summary>One open or closed sub-path made of straight segments (curves are already flattened).</summary>
public sealed record MetafileFigure(IReadOnlyList<MetafilePoint> Points, bool IsClosed);

/// <summary>Fills and/or strokes a set of figures. A null fill or stroke means "don't paint it".</summary>
public sealed record MetafilePathCommand(
    IReadOnlyList<MetafileFigure> Figures,
    MetafileColor? Fill,
    MetafileColor? Stroke,
    double StrokeWidth,
    bool EvenOddFill) : MetafileCommand;

/// <summary>Draws a run of text with its reference point at (<see cref="X"/>, <see cref="Y"/>).</summary>
/// <param name="AdvanceWidth">The width the metafile reserved for the run (sum of its character
/// advances), or 0 when unknown. Hosts may stretch the run horizontally to match it, because the
/// substituted font rarely has exactly the recorded metrics.</param>
public sealed record MetafileTextCommand(
    string Text,
    double X,
    double Y,
    double EmHeight,
    string FontFamily,
    int FontWeight,
    bool Italic,
    bool Underline,
    MetafileColor Color,
    MetafileTextAnchor Anchor,
    MetafileTextBaseline Baseline,
    double AngleDegrees,
    double AdvanceWidth) : MetafileCommand;

/// <summary>Draws a decoded bitmap stretched into <see cref="Destination"/>.</summary>
/// <param name="Pixels">Top-down 32-bit pixels in B, G, R, A byte order with straight alpha, or null
/// when <see cref="EncodedImage"/> holds a JPEG/PNG stream instead.</param>
public sealed record MetafileImageCommand(
    MetafileRect Destination,
    int PixelWidth,
    int PixelHeight,
    byte[]? Pixels,
    byte[]? EncodedImage) : MetafileCommand;
