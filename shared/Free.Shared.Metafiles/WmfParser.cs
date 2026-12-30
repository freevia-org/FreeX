using System.Buffers.Binary;
using System.Text;

namespace Free.Shared.Metafiles;

/// <summary>Reads the supported GDI subset of a Windows metafile into a neutral display list.
/// Unsupported drawing operations fail the entire parse, so callers can retain the original
/// image or display a placeholder instead of presenting a misleading partial rendering.</summary>
public static class WmfParser
{
    private const uint PlaceableKey = 0x9AC6CDD7;
    private const int MaxBytes = 32 * 1024 * 1024;
    private const int MaxRecords = 100_000;
    private const int MaxPoints = 1_000_000;
    private const int MaxPixels = 16 * 1024 * 1024;

    public static bool IsWmf(ReadOnlySpan<byte> data)
    {
        if (data.Length < 18) return false;
        var start = U32(data, 0) == PlaceableKey ? 22 : 0;
        return data.Length >= start + 18 && U16(data, start) is 1 or 2
            && U16(data, start + 2) == 9 && U16(data, start + 4) is 0x100 or 0x300;
    }

    public static MetafileDrawing? TryParse(byte[]? data)
    {
        if (data is null || data.Length > MaxBytes || !IsWmf(data)) return null;
        try { return new Player(data).Play(); }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException
            or OverflowException or InvalidOperationException or NotSupportedException)
        { return null; }
    }

    private static ushort U16(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt16LittleEndian(b[i..]);
    private static short I16(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadInt16LittleEndian(b[i..]);
    private static uint U32(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b[i..]);
    private static MetafileColor Color(ReadOnlySpan<byte> b, int i) => new(b[i], b[i + 1], b[i + 2]);

    private sealed record Pen(MetafileColor? Color, double Width);
    private sealed record Brush(MetafileColor? Color);
    private sealed record Font(short Height, short Escapement, ushort Weight, bool Italic, bool Underline,
        byte Charset, string Face);

    private sealed class State
    {
        public double Wx, Wy, Ww, Wh, Vx, Vy, Vw, Vh;
        public int MapMode = 1;
        public bool EvenOdd = true, Opaque = true;
        public ushort TextAlign;
        public MetafileColor TextColor = new(0, 0, 0), Background = new(255, 255, 255);
        public Pen Pen = new(new MetafileColor(0, 0, 0), 0);
        public Brush Brush = new(new MetafileColor(255, 255, 255));
        public Font Font = new(-12, 0, 400, false, false, 0, "Arial");
        public double X, Y;
        public State Clone() => (State)MemberwiseClone();
    }

    private sealed class Player(byte[] data)
    {
        private readonly List<MetafileCommand> commands = [];
        private readonly Stack<State> saved = new();
        private object?[] objects = [];
        private State dc = new();
        private MetafileRect bounds;
        private double unitsPerInch = 1440;
        private int points;
        private long bitmapPixels;

        public MetafileDrawing? Play()
        {
            ReadOnlySpan<byte> b = data;
            var header = 0;
            if (U32(b, 0) == PlaceableKey)
            {
                if (b.Length < 40) return null;
                ushort checksum = 0;
                for (var i = 0; i < 20; i += 2) checksum ^= U16(b, i);
                if (checksum != U16(b, 20)) return null;
                var left = I16(b, 6); var top = I16(b, 8);
                var right = I16(b, 10); var bottom = I16(b, 12);
                unitsPerInch = U16(b, 14);
                if (right <= left || bottom <= top || unitsPerInch <= 0) return null;
                bounds = new(left, top, right - left, bottom - top);
                dc.Wx = dc.Vx = left; dc.Wy = dc.Vy = top;
                dc.Ww = dc.Vw = right - left; dc.Wh = dc.Vh = bottom - top;
                header = 22;
            }
            var declaredBytes = checked((long)U32(b, header + 6) * 2);
            if (declaredBytes < 18 || declaredBytes > b.Length - header) return null;
            var end = header + (int)declaredBytes;
            var count = U16(b, header + 10);
            if (count > 16384) return null;
            objects = new object?[count];
            var offset = header + 18;
            var records = 0;
            var eof = false;
            while (offset + 6 <= end && records++ < MaxRecords)
            {
                var size = checked((long)U32(b, offset) * 2);
                if (size < 6 || size > end - offset) return null;
                var r = b.Slice(offset + 6, (int)size - 6);
                var function = U16(b, offset + 4);
                if (function == 0) { eof = size == 6 && offset + size == end; break; }
                if (!Record(function, r)) return null;
                offset += (int)size;
            }
            if (!eof || bounds.Width <= 0 || bounds.Height <= 0) return null;
            return new(bounds, commands);
        }

        private (double X, double Y) Scale()
        {
            if (dc.MapMode is 7 or 8)
            {
                if (dc.Ww == 0 || dc.Wh == 0 || dc.Vw == 0 || dc.Vh == 0)
                    throw new InvalidOperationException();
                var x = dc.Vw / dc.Ww; var y = dc.Vh / dc.Wh;
                if (dc.MapMode == 7)
                {
                    var m = Math.Min(Math.Abs(x), Math.Abs(y));
                    x = Math.CopySign(m, x); y = Math.CopySign(m, y);
                }
                return (x, y);
            }
            return dc.MapMode switch
            {
                1 => (1, 1),
                2 => (unitsPerInch / 254, -unitsPerInch / 254),
                3 => (unitsPerInch / 2540, -unitsPerInch / 2540),
                4 => (unitsPerInch / 100, -unitsPerInch / 100),
                5 => (unitsPerInch / 1000, -unitsPerInch / 1000),
                6 => (unitsPerInch / 1440, -unitsPerInch / 1440),
                _ => throw new NotSupportedException()
            };
        }

        private MetafilePoint Point(double x, double y)
        {
            var (sx, sy) = Scale();
            var vx = dc.Vx;
            var vy = dc.Vy;
            var p = new MetafilePoint(vx + (x - dc.Wx) * sx, vy + (y - dc.Wy) * sy);
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || Math.Abs(p.X) > 1e9 || Math.Abs(p.Y) > 1e9)
                throw new InvalidOperationException();
            return p;
        }

        private void Path(IReadOnlyList<MetafileFigure> figures, bool fill, bool stroke = true)
        {
            var (sx, sy) = Scale();
            var width = dc.Pen.Width == 0 ? 1 : Math.Abs(dc.Pen.Width) * (Math.Abs(sx) + Math.Abs(sy)) / 2;
            if (fill && dc.Brush.Color is not null || stroke && dc.Pen.Color is not null)
                commands.Add(new MetafilePathCommand(figures, fill ? dc.Brush.Color : null,
                    stroke ? dc.Pen.Color : null, width, dc.EvenOdd));
        }

        private void AddObject(object value)
        {
            var index = Array.FindIndex(objects, x => x is null);
            if (index < 0) throw new InvalidOperationException();
            objects[index] = value;
        }

        private void Select(ushort id)
        {
            object? obj = (id & 0x8000) == 0
                ? id < objects.Length ? objects[id] : null
                : (id & 0x7fff) switch
                {
                    0 => new Brush(new(255, 255, 255)), 1 => new Brush(new(192, 192, 192)),
                    2 => new Brush(new(128, 128, 128)), 3 => new Brush(new(64, 64, 64)),
                    4 => new Brush(new(0, 0, 0)), 5 => new Brush(null),
                    6 => new Pen(new(255, 255, 255), 0), 7 => new Pen(new(0, 0, 0), 0),
                    8 => new Pen(null, 0), _ => null
                };
            switch (obj)
            {
                case Pen pen: dc.Pen = pen; break;
                case Brush brush: dc.Brush = brush; break;
                case Font font: dc.Font = font; break;
                default: throw new InvalidOperationException();
            }
        }

        private static bool IsSelected(State state, object item) =>
            ReferenceEquals(state.Pen, item) || ReferenceEquals(state.Brush, item) || ReferenceEquals(state.Font, item);

        private bool Record(ushort function, ReadOnlySpan<byte> r)
        {
            switch (function)
            {
                case 0x001E: // SAVEDC
                    if (r.Length != 0 || saved.Count >= 256) return false;
                    saved.Push(dc.Clone()); return true;
                case 0x0127: // RESTOREDC
                {
                    if (r.Length != 2) return false;
                    var level = I16(r, 0);
                    var pop = level < 0 ? -(int)level : saved.Count - level + 1;
                    if (pop <= 0 || pop > saved.Count) return false;
                    while (pop-- > 0) dc = saved.Pop();
                    return true;
                }
                case 0x0103: // SETMAPMODE
                    if (r.Length != 2 || U16(r, 0) is < 1 or > 8) return false;
                    dc.MapMode = U16(r, 0); return true;
                case 0x020B: // SETWINDOWORG
                    if (r.Length != 4) return false;
                    dc.Wy = I16(r, 0); dc.Wx = I16(r, 2); return true;
                case 0x020C: // SETWINDOWEXT
                    if (r.Length != 4) return false;
                    dc.Wh = I16(r, 0); dc.Ww = I16(r, 2);
                    if (dc.Wh == 0 || dc.Ww == 0) return false;
                    if (bounds.Width == 0 && dc.Ww > 0 && dc.Wh > 0)
                    {
                        bounds = new(dc.Wx, dc.Wy, dc.Ww, dc.Wh);
                        dc.Vx = dc.Wx; dc.Vy = dc.Wy; dc.Vw = dc.Ww; dc.Vh = dc.Wh;
                    }
                    return true;
                case 0x020D: // SETVIEWPORTORG
                    if (r.Length != 4) return false;
                    dc.Vy = I16(r, 0); dc.Vx = I16(r, 2); return true;
                case 0x020E: // SETVIEWPORTEXT
                    if (r.Length != 4) return false;
                    dc.Vh = I16(r, 0); dc.Vw = I16(r, 2);
                    return dc.Vh != 0 && dc.Vw != 0;
                case 0x0102: // SETBKMODE
                    if (r.Length != 2 || U16(r, 0) is not (1 or 2)) return false;
                    dc.Opaque = U16(r, 0) == 2; return true;
                case 0x0106: // SETPOLYFILLMODE
                    if (r.Length != 2 || U16(r, 0) is not (1 or 2)) return false;
                    dc.EvenOdd = U16(r, 0) == 1; return true;
                case 0x012E: // SETTEXTALIGN: update-current-position and RTL need shaping support.
                    if (r.Length != 2 || (U16(r, 0) & ~0x1E) != 0
                        || (U16(r, 0) & 6) == 4 || (U16(r, 0) & 24) == 16) return false;
                    dc.TextAlign = U16(r, 0); return true;
                case 0x0209: // SETTEXTCOLOR
                    if (r.Length != 4) return false;
                    dc.TextColor = Color(r, 0); return true;
                case 0x0201: // SETBKCOLOR
                    if (r.Length != 4) return false;
                    dc.Background = Color(r, 0); return true;
                case 0x0104: // SETROP2, R2_COPYPEN only
                    return r.Length == 2 && U16(r, 0) == 13;
                case 0x0107: // SETSTRETCHBLTMODE, color-preserving modes
                    return r.Length == 2 && U16(r, 0) is 3 or 4;
                case 0x0108: // SETTEXTCHAREXTRA
                    return r.Length == 2 && I16(r, 0) == 0;
                case 0x020A: // SETTEXTJUSTIFICATION
                    return r.Length == 4 && I16(r, 0) == 0 && I16(r, 2) == 0;
                case 0x02FA: // CREATEPENINDIRECT
                {
                    if (r.Length != 10) return false;
                    var style = U16(r, 0);
                    if (style is not (0 or 5)) return false;
                    AddObject(new Pen(style == 5 ? null : Color(r, 6), I16(r, 2))); return true;
                }
                case 0x02FC: // CREATEBRUSHINDIRECT
                {
                    if (r.Length != 8) return false;
                    var style = U16(r, 0);
                    if (style is not (0 or 1)) return false;
                    AddObject(new Brush(style == 1 ? null : Color(r, 2))); return true;
                }
                case 0x02FB: // CREATEFONTINDIRECT, 16-bit LOGFONT
                {
                    if (r.Length != 50 || I16(r, 0) == 0 || I16(r, 2) != 0 || r[12] != 0 || I16(r, 4) != I16(r, 6)) return false;
                    var faceBytes = r.Slice(18, 32);
                    var terminator = faceBytes.IndexOf((byte)0);
                    if (terminator >= 0) faceBytes = faceBytes[..terminator];
                    var charset = r[13];
                    var face = DecodeText(faceBytes, charset);
                    if (face is null) return false;
                    AddObject(new Font(I16(r, 0), I16(r, 4), U16(r, 8), r[10] != 0,
                        r[11] != 0, charset, string.IsNullOrWhiteSpace(face) ? "Arial" : face));
                    return true;
                }
                case 0x012D: // SELECTOBJECT
                    if (r.Length != 2) return false;
                    Select(U16(r, 0)); return true;
                case 0x01F0: // DELETEOBJECT
                {
                    if (r.Length != 2) return false;
                    var id = U16(r, 0);
                    if (id >= objects.Length || objects[id] is not { } item || IsSelected(dc, item)
                        || saved.Any(state => IsSelected(state, item))) return false;
                    objects[id] = null; return true;
                }
                case 0x0214: // MOVETO
                    if (r.Length != 4) return false;
                    dc.Y = I16(r, 0); dc.X = I16(r, 2); return true;
                case 0x0213: // LINETO
                {
                    if (r.Length != 4) return false;
                    var y = I16(r, 0); var x = I16(r, 2);
                    Path([new([Point(dc.X, dc.Y), Point(x, y)], false)], false);
                    dc.X = x; dc.Y = y; return true;
                }
                case 0x041B: // RECTANGLE
                case 0x0418: // ELLIPSE
                {
                    if (r.Length != 8) return false;
                    double bottom = I16(r, 0), right = I16(r, 2), top = I16(r, 4), left = I16(r, 6);
                    if (right <= left || bottom <= top) return true;
                    if (function == 0x041B)
                        Path([new([Point(left, top), Point(right, top), Point(right, bottom), Point(left, bottom)], true)], true);
                    else
                    {
                        if (points > MaxPoints - 64) return false;
                        points += 64;
                        var ellipse = new MetafilePoint[64];
                        for (var i = 0; i < ellipse.Length; i++)
                        {
                            var angle = i * Math.Tau / ellipse.Length;
                            ellipse[i] = Point((left + right) / 2 + (right - left) / 2 * Math.Cos(angle),
                                (top + bottom) / 2 + (bottom - top) / 2 * Math.Sin(angle));
                        }
                        Path([new(ellipse, true)], true);
                    }
                    return true;
                }
                case 0x061C: // ROUNDRECT
                {
                    if (r.Length != 12) return false;
                    double ry = Math.Abs((int)I16(r, 0)) / 2.0, rx = Math.Abs((int)I16(r, 2)) / 2.0;
                    double bottom = I16(r, 4), right = I16(r, 6), top = I16(r, 8), left = I16(r, 10);
                    if (right <= left || bottom <= top) return true;
                    rx = Math.Min(rx, (right - left) / 2); ry = Math.Min(ry, (bottom - top) / 2);
                    if (rx == 0 || ry == 0)
                    {
                        Path([new([Point(left, top), Point(right, top), Point(right, bottom), Point(left, bottom)], true)], true);
                        return true;
                    }
                    const int steps = 16;
                    if (points > MaxPoints - 4 * (steps + 1)) return false;
                    points += 4 * (steps + 1);
                    var vertices = new List<MetafilePoint>(4 * (steps + 1));
                    var centers = new[] { (right - rx, top + ry), (right - rx, bottom - ry),
                        (left + rx, bottom - ry), (left + rx, top + ry) };
                    for (var corner = 0; corner < 4; corner++)
                    for (var step = 0; step <= steps; step++)
                    {
                        var angle = -Math.PI / 2 + corner * Math.PI / 2 + step * Math.PI / (2 * steps);
                        vertices.Add(Point(centers[corner].Item1 + rx * Math.Cos(angle),
                            centers[corner].Item2 + ry * Math.Sin(angle)));
                    }
                    Path([new(vertices, true)], true); return true;
                }
                case 0x0817: // ARC
                case 0x081A: // PIE
                case 0x0830: // CHORD
                {
                    if (r.Length != 16) return false;
                    double ey = I16(r, 0), ex = I16(r, 2), sy = I16(r, 4), sx = I16(r, 6);
                    double bottom = I16(r, 8), right = I16(r, 10), top = I16(r, 12), left = I16(r, 14);
                    if (right <= left || bottom <= top) return true;
                    var cx = (left + right) / 2; var cy = (top + bottom) / 2;
                    var rx = (right - left) / 2; var ry = (bottom - top) / 2;
                    if (sx == cx && sy == cy || ex == cx && ey == cy) return false;
                    var start = Math.Atan2((cy - sy) / ry, (sx - cx) / rx);
                    var end = Math.Atan2((cy - ey) / ry, (ex - cx) / rx);
                    var sweep = end - start;
                    if (sweep <= 0) sweep += Math.Tau;
                    var steps = Math.Max(1, (int)Math.Ceiling(sweep * 64 / Math.Tau));
                    if (points > MaxPoints - steps - 2) return false;
                    points += steps + 2;
                    var vertices = new List<MetafilePoint>(steps + 2);
                    for (var i = 0; i <= steps; i++)
                    {
                        var angle = start + sweep * i / steps;
                        vertices.Add(Point(cx + rx * Math.Cos(angle), cy - ry * Math.Sin(angle)));
                    }
                    if (function == 0x081A) vertices.Add(Point(cx, cy));
                    var closed = function != 0x0817;
                    Path([new(vertices, closed)], closed); return true;
                }
                case 0x0324: // POLYGON
                case 0x0325: // POLYLINE
                {
                    if (r.Length < 2) return false;
                    var n = U16(r, 0);
                    if (n < 2 || r.Length != 2 + n * 4 || !ReadPoints(r, 2, n, out var vertices)) return false;
                    var closed = function == 0x0324;
                    Path([new(vertices, closed)], closed); return true;
                }
                case 0x0538: // POLYPOLYGON
                {
                    if (r.Length < 2) return false;
                    var n = U16(r, 0);
                    if (n == 0 || r.Length < 2 + n * 2) return false;
                    var figures = new List<MetafileFigure>(n);
                    var pos = 2 + n * 2;
                    for (var i = 0; i < n; i++)
                    {
                        var count = U16(r, 2 + i * 2);
                        if (count < 2 || count * 4 > r.Length - pos || !ReadPoints(r, pos, count, out var vertices))
                            return false;
                        figures.Add(new(vertices, true)); pos += count * 4;
                    }
                    if (pos != r.Length) return false;
                    Path(figures, true); return true;
                }
                case 0x0521: return TextOut(r, extended: false);
                case 0x0A32: return TextOut(r, extended: true);
                case 0x0F43: return StretchDib(r);
                default: return false;
            }
        }

        private bool ReadPoints(ReadOnlySpan<byte> r, int offset, int count, out MetafilePoint[] result)
        {
            result = [];
            if (count > MaxPoints - points) return false;
            points += count;
            result = new MetafilePoint[count];
            for (var i = 0; i < count; i++)
                result[i] = Point(I16(r, offset + i * 4), I16(r, offset + i * 4 + 2));
            return true;
        }

        private static string? DecodeText(ReadOnlySpan<byte> bytes, byte charset)
        {
            var codePage = charset switch
            {
                0 or 1 => 1252, 161 => 1253, 162 => 1254, 163 => 1258,
                177 => 1255, 178 => 1256, 186 => 1257, 204 => 1251, 238 => 1250,
                128 => 932, 129 => 949, 134 => 936, 136 => 950, 222 => 874,
                _ => 0
            };
            if (codePage == 0) return null;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes);
        }

        private bool TextOut(ReadOnlySpan<byte> r, bool extended)
        {
            int x, y, count, start;
            ushort options = 0;
            if (extended)
            {
                if (r.Length < 8) return false;
                y = I16(r, 0); x = I16(r, 2); count = U16(r, 4); options = U16(r, 6);
                if ((options & ~2) != 0) return false; // ETO_OPAQUE, no clipping or glyph-index runs
                start = (options & 2) != 0 ? 16 : 8;
            }
            else
            {
                if (r.Length < 6) return false;
                count = U16(r, 0); start = 2;
                var position = start + ((count + 1) & ~1);
                if (position + 4 != r.Length) return false;
                y = I16(r, position); x = I16(r, position + 2);
            }
            var end = start + ((count + 1) & ~1);
            if (end > r.Length) return false;
            var text = DecodeText(r.Slice(start, count), dc.Font.Charset);
            if (text is null) return false;
            double advance = 0;
            if (extended && end != r.Length)
            {
                // WMF stores one 16-bit advance per encoded byte.
                if (r.Length - end != count * 2) return false;
                for (var i = 0; i < count; i++) advance += I16(r, end + i * 2);
            }
            if ((options & 2) != 0)
            {
                var a = Point(I16(r, 8), I16(r, 10)); var b = Point(I16(r, 12), I16(r, 14));
                commands.Add(new MetafilePathCommand([new([a, new(b.X, a.Y), b, new(a.X, b.Y)], true)],
                    dc.Background, null, 0, true));
            }
            if (text.Length == 0) return true;
            // Implicit opaque text backgrounds depend on native font metrics, which the
            // neutral display list cannot represent. Explicit ETO_OPAQUE supplies the rectangle.
            if (dc.Opaque && (options & 2) == 0) return false;
            var (sx, sy) = Scale();
            if (sx <= 0 || sy <= 0) return false;
            var p = Point(x, y);
            var anchor = (dc.TextAlign & 6) switch
            {
                2 => MetafileTextAnchor.Right, 6 => MetafileTextAnchor.Center, _ => MetafileTextAnchor.Left
            };
            var baseline = (dc.TextAlign & 24) switch
            {
                8 => MetafileTextBaseline.Bottom, 24 => MetafileTextBaseline.Baseline, _ => MetafileTextBaseline.Top
            };
            commands.Add(new MetafileTextCommand(text, p.X, p.Y, Math.Max(1, Math.Abs((double)dc.Font.Height) * sy),
                dc.Font.Face, dc.Font.Weight == 0 ? 400 : dc.Font.Weight, dc.Font.Italic, dc.Font.Underline,
                dc.TextColor, anchor, baseline, dc.Font.Escapement / 10.0, Math.Max(0, advance * sx)));
            return true;
        }

        private bool StretchDib(ReadOnlySpan<byte> r)
        {
            // Only a full-source SRCCOPY DIB is representable by the neutral image command.
            // Cropping, palette-index usage, and raster operations need a compositing surface.
            if (r.Length < 34 || U32(r, 0) != 0x00CC0020 || U16(r, 4) != 0)
                return false;
            var sh = I16(r, 6); var sw = I16(r, 8);
            var sy = I16(r, 10); var sx = I16(r, 12);
            var dh = I16(r, 14); var dw = I16(r, 16);
            var dy = I16(r, 18); var dx = I16(r, 20);
            if (sh <= 0 || sw <= 0 || sx != 0 || sy != 0 || dh <= 0 || dw <= 0)
                return false;
            var dib = r[22..];
            var headerSize = U32(dib, 0);
            if (headerSize is not (12 or 40 or 52 or 56 or 108 or 124) || headerSize > dib.Length)
                return false;
            int width, height, depth, paletteCount, paletteSize, extraMasks = 0;
            uint compression = 0;
            if (headerSize == 12)
            {
                width = U16(dib, 4); height = U16(dib, 6); depth = U16(dib, 10);
                if (U16(dib, 8) != 1) return false;
                paletteCount = depth <= 8 && depth > 0 ? 1 << depth : 0;
                paletteSize = 3;
            }
            else
            {
                width = unchecked((int)U32(dib, 4)); height = unchecked((int)U32(dib, 8));
                depth = U16(dib, 14); compression = U32(dib, 16);
                if (U16(dib, 12) != 1 || compression is not (0 or 3 or 6)) return false;
                if (compression is 3 or 6 && headerSize == 40) extraMasks = compression == 6 ? 16 : 12;
                var used = U32(dib, 32);
                if (used > 256 || depth <= 8 && used > (1u << depth)) return false;
                paletteCount = used != 0 ? (int)used : depth <= 8 && depth > 0 ? 1 << depth : 0;
                paletteSize = 4;
            }
            if (compression is 3 or 6 && depth is not (16 or 32)) return false;
            if (depth is not (1 or 4 or 8 or 16 or 24 or 32) || width != sw
                || height == int.MinValue || Math.Abs(height) != sh)
                return false;
            var pixelCount = (long)sw * sh;
            if (pixelCount > MaxPixels - bitmapPixels) return false;
            var bitsOffset = checked((int)headerSize + extraMasks + paletteCount * paletteSize);
            var stride = checked(((width * depth + 31) / 32) * 4);
            var bitsLength = checked((long)stride * sh);
            if (bitsOffset > dib.Length || bitsLength > dib.Length - bitsOffset) return false;
            if (!DibDecoder.TryDecode(dib[..bitsOffset], dib.Slice(bitsOffset, (int)bitsLength),
                    MaxPixels, out var w, out var h, out var pixels, out var encoded)
                || w != sw || h != sh)
                return false;
            var a = Point(dx, dy); var b = Point(dx + (double)dw, dy + (double)dh);
            if (b.X <= a.X || b.Y <= a.Y) return false;
            bitmapPixels += pixelCount;
            commands.Add(new MetafileImageCommand(new(a.X, a.Y, b.X - a.X, b.Y - a.Y), w, h, pixels, encoded));
            return true;
        }
    }
}
