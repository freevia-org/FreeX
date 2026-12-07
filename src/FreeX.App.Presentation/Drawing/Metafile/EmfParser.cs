using System.Buffers.Binary;
using System.Text;

namespace FreeX.App.Presentation.Drawing.Metafile;

/// <summary>
/// Decodes the GDI records of an Enhanced Metafile (EMF) into a host-neutral
/// <see cref="MetafileDrawing"/>. Office stores the cached preview of an embedded OLE object as an
/// EMF (often "EMF+ dual", which also carries these GDI records), so this covers what such previews
/// use: shapes, paths, pens/brushes, text, world/window/viewport transforms and DIB bitmaps
/// (including the mask + color pairs that icons are drawn with). Clip regions, raster ops other than
/// copy/mask, and EMF+-only records are ignored. Parsing never throws: a malformed or unsupported
/// stream yields <see langword="null"/> or a partial drawing.
/// </summary>
public static class EmfParser
{
    private const uint EmfSignature = 0x464D4520; // " EMF"
    private const int MaxRecords = 500_000;
    private const int MaxBitmapPixels = 64 * 1024 * 1024;
    private const int CurveSegments = 12;
    private const int EllipseSegments = 64;

    /// <summary>True when <paramref name="data"/> starts with an EMF header record.</summary>
    public static bool IsEmf(ReadOnlySpan<byte> data) =>
        data.Length >= 88 &&
        BinaryPrimitives.ReadUInt32LittleEndian(data) == 1 &&
        BinaryPrimitives.ReadUInt32LittleEndian(data[40..]) == EmfSignature;

    public static MetafileDrawing? TryParse(byte[]? data)
    {
        if (data is null || !IsEmf(data))
            return null;
        try
        {
            return new Player(data).Play();
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    private enum ObjKind { Pen, Brush, Font }

    private sealed record GdiObject(ObjKind Kind, MetafileColor? Color, double Width, bool Cosmetic, FontSpec? Font);

    private sealed record FontSpec(double Height, double EscapementDegrees, int Weight, bool Italic, bool Underline, string Face);

    private struct Matrix(double m11, double m12, double m21, double m22, double dx, double dy)
    {
        public double M11 = m11, M12 = m12, M21 = m21, M22 = m22, Dx = dx, Dy = dy;
        public static Matrix Identity => new(1, 0, 0, 1, 0, 0);

        public readonly (double X, double Y) Apply(double x, double y) =>
            (x * M11 + y * M21 + Dx, x * M12 + y * M22 + Dy);

        // Returns a * b (apply a first, then b).
        public static Matrix Multiply(Matrix a, Matrix b) => new(
            a.M11 * b.M11 + a.M12 * b.M21,
            a.M11 * b.M12 + a.M12 * b.M22,
            a.M21 * b.M11 + a.M22 * b.M21,
            a.M21 * b.M12 + a.M22 * b.M22,
            a.Dx * b.M11 + a.Dy * b.M21 + b.Dx,
            a.Dx * b.M12 + a.Dy * b.M22 + b.Dy);
    }

    private sealed class DcState
    {
        public Matrix World = Matrix.Identity;
        public int MapMode = 1; // MM_TEXT
        public double WindowOrgX, WindowOrgY, WindowExtX = 1, WindowExtY = 1;
        public double ViewportOrgX, ViewportOrgY, ViewportExtX = 1, ViewportExtY = 1;
        public GdiObject Pen = StockPen(new MetafileColor(0, 0, 0));
        public GdiObject Brush = StockBrush(new MetafileColor(255, 255, 255));
        public GdiObject? Font;
        public MetafileColor TextColor = new(0, 0, 0);
        public MetafileColor BackColor = new(255, 255, 255);
        public bool OpaqueBackground = true;
        public bool EvenOdd = true; // ALTERNATE is the GDI default
        public uint TextAlign;
        public double CurX, CurY;

        public DcState Clone() => (DcState)MemberwiseClone();
    }

    private static GdiObject StockPen(MetafileColor? color) => new(ObjKind.Pen, color, 0, true, null);

    private static GdiObject StockBrush(MetafileColor? color) => new(ObjKind.Brush, color, 0, false, null);

    private sealed class Player(byte[] data)
    {
        private readonly List<MetafileCommand> _commands = [];
        private readonly Dictionary<uint, GdiObject> _objects = [];
        private readonly Stack<DcState> _saved = new();
        private DcState _dc = new();
        private double _deviceScaleX = 1, _deviceScaleY = 1; // device pixels per 0.01 mm, for metric map modes

        // Path bracket state.
        private bool _inPath;
        private List<MetafileFigure> _pathFigures = [];
        private List<MetafilePoint>? _currentFigure;

        // A pending SRCAND mask blit, waiting for the color blit of an icon.
        private (MetafileRect Dest, int W, int H, byte[] Pixels)? _pendingMask;

        public MetafileDrawing? Play()
        {
            var span = data.AsSpan();
            var headerSize = (int)U32(span, 4);
            var bounds = ReadRect(span, 8);
            var frame = ReadRect(span, 24);
            var deviceW = I32(span, 72);
            var deviceH = I32(span, 76);
            var mmW = I32(span, 80);
            var mmH = I32(span, 84);
            if (deviceW > 0 && mmW > 0)
                _deviceScaleX = deviceW / (mmW * 100.0);
            if (deviceH > 0 && mmH > 0)
                _deviceScaleY = deviceH / (mmH * 100.0);

            // Excel maps the picture frame (rclFrame, in 0.01 mm) onto the object rectangle.
            var drawBounds = frame.Width > 0 && frame.Height > 0
                ? new MetafileRect(
                    frame.X * _deviceScaleX,
                    frame.Y * _deviceScaleY,
                    (frame.Width + 1) * _deviceScaleX,
                    (frame.Height + 1) * _deviceScaleY)
                : new MetafileRect(bounds.X, bounds.Y, bounds.Width + 1, bounds.Height + 1);
            if (drawBounds.Width <= 0 || drawBounds.Height <= 0)
                return null;

            var offset = Math.Max(headerSize, 88);
            var records = 0;
            while (offset + 8 <= data.Length && records++ < MaxRecords)
            {
                var type = U32(span, offset);
                var size = (int)U32(span, offset + 4);
                if (size < 8 || size % 4 != 0 || offset + size > data.Length)
                    break;
                if (type == 14) // EMR_EOF
                    break;
                PlayRecord(type, span.Slice(offset, size));
                offset += size;
            }

            FlushPendingMask();
            return new MetafileDrawing(drawBounds, _commands);
        }

        private void PlayRecord(uint type, ReadOnlySpan<byte> r)
        {
            switch (type)
            {
                case 2: AddPoly(r, 24, bezier: true, closed: false, to: false, wide: true); break;      // POLYBEZIER
                case 3: AddPoly(r, 24, bezier: false, closed: true, to: false, wide: true); break;      // POLYGON
                case 4: AddPoly(r, 24, bezier: false, closed: false, to: false, wide: true); break;     // POLYLINE
                case 5: AddPoly(r, 24, bezier: true, closed: false, to: true, wide: true); break;       // POLYBEZIERTO
                case 6: AddPoly(r, 24, bezier: false, closed: false, to: true, wide: true); break;      // POLYLINETO
                case 7: AddPolyPoly(r, closed: false, wide: true); break;                                 // POLYPOLYLINE
                case 8: AddPolyPoly(r, closed: true, wide: true); break;                                  // POLYPOLYGON
                case 85: AddPoly(r, 24, bezier: true, closed: false, to: false, wide: false); break;    // POLYBEZIER16
                case 86: AddPoly(r, 24, bezier: false, closed: true, to: false, wide: false); break;    // POLYGON16
                case 87: AddPoly(r, 24, bezier: false, closed: false, to: false, wide: false); break;   // POLYLINE16
                case 88: AddPoly(r, 24, bezier: true, closed: false, to: true, wide: false); break;     // POLYBEZIERTO16
                case 89: AddPoly(r, 24, bezier: false, closed: false, to: true, wide: false); break;    // POLYLINETO16
                case 90: AddPolyPoly(r, closed: false, wide: false); break;                               // POLYPOLYLINE16
                case 91: AddPolyPoly(r, closed: true, wide: false); break;                                // POLYPOLYGON16
                case 9: _dc.WindowExtX = I32(r, 8); _dc.WindowExtY = I32(r, 12); FixIsotropic(); break;
                case 10: _dc.WindowOrgX = I32(r, 8); _dc.WindowOrgY = I32(r, 12); break;
                case 11: _dc.ViewportExtX = I32(r, 8); _dc.ViewportExtY = I32(r, 12); FixIsotropic(); break;
                case 12: _dc.ViewportOrgX = I32(r, 8); _dc.ViewportOrgY = I32(r, 12); break;
                case 17: _dc.MapMode = I32(r, 8); break;
                case 18: _dc.OpaqueBackground = I32(r, 8) == 2; break;
                case 19: _dc.EvenOdd = I32(r, 8) != 2; break;
                case 22: _dc.TextAlign = U32(r, 8); break;
                case 24: _dc.TextColor = ReadColor(r, 8); break;
                case 25: _dc.BackColor = ReadColor(r, 8); break;
                case 27: // MOVETOEX
                    _dc.CurX = I32(r, 8);
                    _dc.CurY = I32(r, 12);
                    if (_inPath)
                        StartFigure();
                    break;
                case 33: _saved.Push(_dc.Clone()); break;
                case 34: RestoreDc(I32(r, 8)); break;
                case 35: _dc.World = ReadMatrix(r, 8); break;
                case 36: ModifyWorld(r); break;
                case 37: SelectObject(U32(r, 8)); break;
                case 38: // CREATEPEN
                {
                    var style = U32(r, 12) & 0xF;
                    var width = I32(r, 16);
                    _objects[U32(r, 8)] = new GdiObject(ObjKind.Pen, style == 5 ? null : ReadColor(r, 24), width, width <= 0, null);
                    break;
                }
                case 95: // EXTCREATEPEN
                {
                    var style = U32(r, 28);
                    var width = U32(r, 32);
                    var brushStyle = U32(r, 36);
                    var geometric = (style & 0x00010000) != 0;
                    var color = (style & 0xF) == 5 || brushStyle == 1 ? (MetafileColor?)null : ReadColor(r, 40);
                    _objects[U32(r, 8)] = new GdiObject(ObjKind.Pen, color, width, !geometric || width == 0, null);
                    break;
                }
                case 39: // CREATEBRUSHINDIRECT
                {
                    var style = U32(r, 12);
                    _objects[U32(r, 8)] = StockBrush(style == 1 ? null : ReadColor(r, 16));
                    break;
                }
                case 93: // CREATEMONOBRUSH
                case 94: // CREATEDIBPATTERNBRUSHPT: approximate the pattern with a mid gray.
                    _objects[U32(r, 8)] = StockBrush(new MetafileColor(192, 192, 192));
                    break;
                case 82: CreateFont(r); break;
                case 40: _objects.Remove(U32(r, 8)); break;
                case 42: AddEllipse(ReadRect(r, 8)); break;
                case 43: AddRectangle(ReadRect(r, 8)); break;
                case 44: AddRoundRect(ReadRect(r, 8), I32(r, 24), I32(r, 28)); break;
                case 54: // LINETO
                {
                    var x = I32(r, 8);
                    var y = I32(r, 12);
                    if (_inPath)
                    {
                        EnsureFigure();
                        _currentFigure!.Add(ToDevice(x, y));
                    }
                    else
                    {
                        Emit([new MetafileFigure([ToDevice(_dc.CurX, _dc.CurY), ToDevice(x, y)], false)], fill: false, stroke: true);
                    }

                    _dc.CurX = x;
                    _dc.CurY = y;
                    break;
                }
                case 59: _inPath = true; _pathFigures = []; _currentFigure = null; break;     // BEGINPATH
                case 60: _inPath = false; CloseOpenFigure(false); break;                         // ENDPATH
                case 61: CloseOpenFigure(true); break;                                           // CLOSEFIGURE
                case 62: EmitPath(fill: true, stroke: false); break;                             // FILLPATH
                case 63: EmitPath(fill: true, stroke: true); break;                              // STROKEANDFILLPATH
                case 64: EmitPath(fill: false, stroke: true); break;                             // STROKEPATH
                case 68: _pathFigures = []; _currentFigure = null; _inPath = false; break;       // ABORTPATH
                case 67: _pathFigures = []; _currentFigure = null; break;                        // SELECTCLIPPATH consumes the path
                case 76: BitBlt(r, stretch: false); break;
                case 77: BitBlt(r, stretch: true); break;
                case 80: SetDiBitsToDevice(r); break;
                case 81: StretchDiBits(r); break;
                case 114: AlphaBlend(r); break;
                case 83: ExtTextOut(r, wide: false); break;
                case 84: ExtTextOut(r, wide: true); break;
            }
        }

        // ---- transforms ----

        private void FixIsotropic()
        {
            if (_dc.MapMode != 7) // MM_ISOTROPIC keeps x and y scales equal
                return;
            if (_dc.WindowExtX == 0 || _dc.WindowExtY == 0)
                return;
            var sx = Math.Abs(_dc.ViewportExtX / _dc.WindowExtX);
            var sy = Math.Abs(_dc.ViewportExtY / _dc.WindowExtY);
            if (sx < sy)
                _dc.ViewportExtY = Math.Sign(_dc.ViewportExtY) * Math.Abs(_dc.WindowExtY) * sx;
            else if (sy < sx)
                _dc.ViewportExtX = Math.Sign(_dc.ViewportExtX) * Math.Abs(_dc.WindowExtX) * sy;
        }

        private (double Sx, double Sy) PageScale()
        {
            switch (_dc.MapMode)
            {
                case 7:
                case 8:
                    return (
                        _dc.WindowExtX == 0 ? 1 : _dc.ViewportExtX / _dc.WindowExtX,
                        _dc.WindowExtY == 0 ? 1 : _dc.ViewportExtY / _dc.WindowExtY);
                case 2: return (10 * _deviceScaleX, -10 * _deviceScaleY);      // MM_LOMETRIC (0.1 mm)
                case 3: return (_deviceScaleX, -_deviceScaleY);                // MM_HIMETRIC (0.01 mm)
                case 4: return (25.4 * _deviceScaleX, -25.4 * _deviceScaleY);  // MM_LOENGLISH (0.01 in)
                case 5: return (2.54 * _deviceScaleX, -2.54 * _deviceScaleY);  // MM_HIENGLISH (0.001 in)
                case 6: return (2540.0 / 1440 * _deviceScaleX, -2540.0 / 1440 * _deviceScaleY); // MM_TWIPS
                default: return (1, 1);
            }
        }

        private MetafilePoint ToDevice(double x, double y)
        {
            var (wx, wy) = _dc.World.Apply(x, y);
            var (sx, sy) = PageScale();
            return new MetafilePoint(
                (wx - _dc.WindowOrgX) * sx + _dc.ViewportOrgX,
                (wy - _dc.WindowOrgY) * sy + _dc.ViewportOrgY);
        }

        private double ScaleLength(double length)
        {
            var (sx, sy) = PageScale();
            var w = _dc.World;
            var worldScale = Math.Sqrt(Math.Abs(w.M11 * w.M22 - w.M12 * w.M21));
            return Math.Abs(length) * worldScale * Math.Sqrt(Math.Abs(sx * sy));
        }

        private double ScaleY(double length)
        {
            var (_, sy) = PageScale();
            var w = _dc.World;
            return Math.Abs(length) * Math.Sqrt(w.M21 * w.M21 + w.M22 * w.M22) * Math.Abs(sy);
        }

        private void ModifyWorld(ReadOnlySpan<byte> r)
        {
            var m = ReadMatrix(r, 8);
            switch (U32(r, 32))
            {
                case 1: _dc.World = Matrix.Identity; break;
                case 2: _dc.World = Matrix.Multiply(m, _dc.World); break; // MWT_LEFTMULTIPLY
                case 3: _dc.World = Matrix.Multiply(_dc.World, m); break; // MWT_RIGHTMULTIPLY
                case 4: _dc.World = m; break;
            }
        }

        private void RestoreDc(int relative)
        {
            var count = relative < 0 ? -relative : _saved.Count - relative + 1;
            DcState? state = null;
            for (var i = 0; i < count && _saved.Count > 0; i++)
                state = _saved.Pop();
            if (state is not null)
                _dc = state;
        }

        // ---- objects ----

        private void SelectObject(uint handle)
        {
            if ((handle & 0x80000000) != 0)
            {
                switch (handle & 0x7FFFFFFF)
                {
                    case 0: _dc.Brush = StockBrush(new MetafileColor(255, 255, 255)); break;
                    case 1: _dc.Brush = StockBrush(new MetafileColor(192, 192, 192)); break;
                    case 2: _dc.Brush = StockBrush(new MetafileColor(128, 128, 128)); break;
                    case 3: _dc.Brush = StockBrush(new MetafileColor(64, 64, 64)); break;
                    case 4: _dc.Brush = StockBrush(new MetafileColor(0, 0, 0)); break;
                    case 5: _dc.Brush = StockBrush(null); break;
                    case 6: _dc.Pen = StockPen(new MetafileColor(255, 255, 255)); break;
                    case 7: _dc.Pen = StockPen(new MetafileColor(0, 0, 0)); break;
                    case 8: _dc.Pen = StockPen(null); break;
                    case 10: case 11: case 12: case 13: case 14: case 16: case 17:
                        _dc.Font = null;
                        break;
                    case 18: _dc.Brush = StockBrush(new MetafileColor(255, 255, 255)); break;
                    case 19: _dc.Pen = StockPen(new MetafileColor(0, 0, 0)); break;
                }

                return;
            }

            if (!_objects.TryGetValue(handle, out var obj))
                return;
            switch (obj.Kind)
            {
                case ObjKind.Pen: _dc.Pen = obj; break;
                case ObjKind.Brush: _dc.Brush = obj; break;
                case ObjKind.Font: _dc.Font = obj; break;
            }
        }

        private void CreateFont(ReadOnlySpan<byte> r)
        {
            if (r.Length < 12 + 92)
                return;
            var lf = r[12..];
            var faceBytes = lf.Slice(28, 64);
            var face = Encoding.Unicode.GetString(faceBytes);
            var nul = face.IndexOf('\0', StringComparison.Ordinal);
            if (nul >= 0)
                face = face[..nul];
            var spec = new FontSpec(
                I32(lf, 0),
                I32(lf, 8) / 10.0,
                I32(lf, 16),
                lf[20] != 0,
                lf[21] != 0,
                string.IsNullOrWhiteSpace(face) ? "Arial" : face);
            _objects[U32(r, 8)] = new GdiObject(ObjKind.Font, null, 0, false, spec);
        }

        // ---- geometry ----

        private MetafilePoint ReadPoint(ReadOnlySpan<byte> r, int offset, bool wide) => wide
            ? ToDevice(I32(r, offset), I32(r, offset + 4))
            : ToDevice(BinaryPrimitives.ReadInt16LittleEndian(r[offset..]), BinaryPrimitives.ReadInt16LittleEndian(r[(offset + 2)..]));

        private (double X, double Y) ReadLogical(ReadOnlySpan<byte> r, int offset, bool wide) => wide
            ? (I32(r, offset), I32(r, offset + 4))
            : (BinaryPrimitives.ReadInt16LittleEndian(r[offset..]), BinaryPrimitives.ReadInt16LittleEndian(r[(offset + 2)..]));

        private void AddPoly(ReadOnlySpan<byte> r, int pointsOffset, bool bezier, bool closed, bool to, bool wide)
        {
            var count = (int)U32(r, 24);
            var size = wide ? 8 : 4;
            pointsOffset = 28;
            if (count <= 0 || pointsOffset + (long)count * size > r.Length)
                return;

            var points = new List<MetafilePoint>(count + 1);
            var logical = new List<(double X, double Y)>(count + 1);
            if (to)
                logical.Add((_dc.CurX, _dc.CurY));
            for (var i = 0; i < count; i++)
                logical.Add(ReadLogical(r, pointsOffset + i * size, wide));

            if (bezier)
                FlattenBezier(logical, points);
            else
                foreach (var (x, y) in logical)
                    points.Add(ToDevice(x, y));

            if (to)
            {
                var last = logical[^1];
                _dc.CurX = last.X;
                _dc.CurY = last.Y;
            }

            if (_inPath)
            {
                if (to)
                {
                    EnsureFigure();
                    _currentFigure!.AddRange(points.Skip(1));
                }
                else
                {
                    CloseOpenFigure(false);
                    _pathFigures.Add(new MetafileFigure(points, closed));
                }

                return;
            }

            Emit([new MetafileFigure(points, closed)], fill: closed, stroke: true);
        }

        private void AddPolyPoly(ReadOnlySpan<byte> r, bool closed, bool wide)
        {
            var polyCount = (int)U32(r, 24);
            var total = (int)U32(r, 28);
            var size = wide ? 8 : 4;
            var countsOffset = 32;
            var pointsOffset = countsOffset + polyCount * 4;
            if (polyCount <= 0 || total <= 0 || pointsOffset + (long)total * size > r.Length)
                return;

            var figures = new List<MetafileFigure>(polyCount);
            var index = 0;
            for (var p = 0; p < polyCount; p++)
            {
                var n = (int)U32(r, countsOffset + p * 4);
                if (n < 0 || index + n > total)
                    return;
                var pts = new List<MetafilePoint>(n);
                for (var i = 0; i < n; i++)
                    pts.Add(ReadPoint(r, pointsOffset + (index + i) * size, wide));
                index += n;
                figures.Add(new MetafileFigure(pts, closed));
            }

            if (_inPath)
            {
                CloseOpenFigure(false);
                _pathFigures.AddRange(figures);
                return;
            }

            Emit(figures, fill: closed, stroke: true);
        }

        private void FlattenBezier(List<(double X, double Y)> logical, List<MetafilePoint> output)
        {
            output.Add(ToDevice(logical[0].X, logical[0].Y));
            for (var i = 1; i + 2 < logical.Count; i += 3)
            {
                var p0 = logical[i - 1];
                var p1 = logical[i];
                var p2 = logical[i + 1];
                var p3 = logical[i + 2];
                for (var s = 1; s <= CurveSegments; s++)
                {
                    var t = s / (double)CurveSegments;
                    var u = 1 - t;
                    var x = u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X;
                    var y = u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y;
                    output.Add(ToDevice(x, y));
                }
            }
        }

        private void AddRectangle(MetafileRect rect)
        {
            var pts = new List<MetafilePoint>
            {
                ToDevice(rect.X, rect.Y),
                ToDevice(rect.Right, rect.Y),
                ToDevice(rect.Right, rect.Bottom),
                ToDevice(rect.X, rect.Bottom),
            };
            AddShape(pts);
        }

        private void AddEllipse(MetafileRect rect)
        {
            var cx = rect.X + rect.Width / 2;
            var cy = rect.Y + rect.Height / 2;
            var pts = new List<MetafilePoint>(EllipseSegments);
            for (var i = 0; i < EllipseSegments; i++)
            {
                var a = 2 * Math.PI * i / EllipseSegments;
                pts.Add(ToDevice(cx + Math.Cos(a) * rect.Width / 2, cy + Math.Sin(a) * rect.Height / 2));
            }

            AddShape(pts);
        }

        private void AddRoundRect(MetafileRect rect, double cornerW, double cornerH)
        {
            var rx = Math.Min(Math.Abs(cornerW) / 2, rect.Width / 2);
            var ry = Math.Min(Math.Abs(cornerH) / 2, rect.Height / 2);
            var pts = new List<MetafilePoint>();
            void Corner(double cx, double cy, double startAngle)
            {
                for (var i = 0; i <= 8; i++)
                {
                    var a = startAngle + Math.PI / 2 * i / 8;
                    pts.Add(ToDevice(cx + Math.Cos(a) * rx, cy + Math.Sin(a) * ry));
                }
            }

            Corner(rect.Right - rx, rect.Y + ry, -Math.PI / 2);
            Corner(rect.Right - rx, rect.Bottom - ry, 0);
            Corner(rect.X + rx, rect.Bottom - ry, Math.PI / 2);
            Corner(rect.X + rx, rect.Y + ry, Math.PI);
            AddShape(pts);
        }

        private void AddShape(List<MetafilePoint> points)
        {
            if (_inPath)
            {
                CloseOpenFigure(false);
                _pathFigures.Add(new MetafileFigure(points, true));
                return;
            }

            Emit([new MetafileFigure(points, true)], fill: true, stroke: true);
        }

        private void StartFigure()
        {
            CloseOpenFigure(false);
            _currentFigure = [ToDevice(_dc.CurX, _dc.CurY)];
        }

        private void EnsureFigure()
        {
            if (_currentFigure is null)
                _currentFigure = [ToDevice(_dc.CurX, _dc.CurY)];
        }

        private void CloseOpenFigure(bool closed)
        {
            if (_currentFigure is { Count: > 1 })
                _pathFigures.Add(new MetafileFigure(_currentFigure, closed));
            _currentFigure = null;
            if (closed)
                _currentFigure = null;
        }

        private void EmitPath(bool fill, bool stroke)
        {
            CloseOpenFigure(false);
            _inPath = false;
            if (_pathFigures.Count > 0)
                Emit(_pathFigures, fill, stroke);
            _pathFigures = [];
        }

        private void Emit(IReadOnlyList<MetafileFigure> figures, bool fill, bool stroke)
        {
            FlushPendingMask();
            var fillColor = fill ? _dc.Brush.Color : null;
            var strokeColor = stroke ? _dc.Pen.Color : null;
            if (fillColor is null && strokeColor is null)
                return;
            var width = _dc.Pen.Cosmetic ? 1 : Math.Max(1, ScaleLength(_dc.Pen.Width));
            _commands.Add(new MetafilePathCommand(figures, fillColor, strokeColor, width, _dc.EvenOdd));
        }

        // ---- text ----

        private void ExtTextOut(ReadOnlySpan<byte> r, bool wide)
        {
            FlushPendingMask();
            if (r.Length < 76)
                return;
            var refX = I32(r, 36);
            var refY = I32(r, 40);
            var chars = (int)U32(r, 44);
            var offString = (int)U32(r, 48);
            var options = U32(r, 52);
            var clip = ReadRect(r, 56);
            var offDx = (int)U32(r, 72);

            // ETO_OPAQUE paints the clip rectangle with the background color first.
            if ((options & 0x2) != 0 && clip.Width > 0 && clip.Height > 0)
            {
                var opaque = new List<MetafilePoint>
                {
                    ToDevice(clip.X, clip.Y), ToDevice(clip.Right, clip.Y),
                    ToDevice(clip.Right, clip.Bottom), ToDevice(clip.X, clip.Bottom),
                };
                _commands.Add(new MetafilePathCommand([new MetafileFigure(opaque, true)], _dc.BackColor, null, 0, false));
            }

            if (chars <= 0)
                return;
            var byteCount = wide ? chars * 2 : chars;
            if (offString < 0 || offString + byteCount > r.Length)
                return;
            var text = wide
                ? Encoding.Unicode.GetString(r.Slice(offString, byteCount))
                : Encoding.Latin1.GetString(r.Slice(offString, byteCount));
            // ETO_GLYPH_INDEX text holds glyph ids, not characters; there is no way to map them back.
            if ((options & 0x10) != 0 || string.IsNullOrWhiteSpace(text))
                return;

            double advance = 0;
            if (offDx > 0 && offDx + chars * 4L <= r.Length)
            {
                // ETO_PDY stores (dx, dy) pairs.
                var step = (options & 0x2000) != 0 ? 8 : 4;
                if (offDx + (long)chars * step <= r.Length)
                {
                    for (var i = 0; i < chars; i++)
                        advance += I32(r, offDx + i * step);
                }
            }

            var font = _dc.Font?.Font ?? new FontSpec(-12, 0, 400, false, false, "Arial");
            var height = font.Height < 0 ? -font.Height : font.Height * 0.82;
            if (height == 0)
                height = 12;

            var align = _dc.TextAlign;
            double x = refX, y = refY;
            if ((align & 1) != 0) // TA_UPDATECP
            {
                x = _dc.CurX;
                y = _dc.CurY;
            }

            var origin = ToDevice(x, y);
            var anchor = (align & 6) switch
            {
                6 => MetafileTextAnchor.Center,
                2 => MetafileTextAnchor.Right,
                _ => MetafileTextAnchor.Left,
            };
            var baseline = (align & 24) switch
            {
                24 => MetafileTextBaseline.Baseline,
                8 => MetafileTextBaseline.Bottom,
                _ => MetafileTextBaseline.Top,
            };

            // A flipped y axis (negative page or world scale) leaves glyphs upright in GDI, but the
            // escapement is measured counter-clockwise in device space.
            _commands.Add(new MetafileTextCommand(
                text,
                origin.X,
                origin.Y,
                ScaleY(height),
                font.Face,
                font.Weight <= 0 ? 400 : font.Weight,
                font.Italic,
                font.Underline,
                _dc.TextColor,
                anchor,
                baseline,
                -font.EscapementDegrees,
                ScaleLength(advance)));

            if ((align & 1) != 0 && advance > 0)
                _dc.CurX += advance;
        }

        // ---- bitmaps ----

        private void StretchDiBits(ReadOnlySpan<byte> r)
        {
            if (r.Length < 80)
                return;
            var dest = DeviceRect(I32(r, 24), I32(r, 28), I32(r, 72), I32(r, 76));
            Blit(r, dest, (int)U32(r, 48), (int)U32(r, 52), (int)U32(r, 56), (int)U32(r, 60), U32(r, 68));
        }

        private void SetDiBitsToDevice(ReadOnlySpan<byte> r)
        {
            if (r.Length < 76)
                return;
            var dest = DeviceRect(I32(r, 24), I32(r, 28), I32(r, 40), I32(r, 44));
            Blit(r, dest, (int)U32(r, 48), (int)U32(r, 52), (int)U32(r, 56), (int)U32(r, 60), 0x00CC0020);
        }

        private void BitBlt(ReadOnlySpan<byte> r, bool stretch)
        {
            if (r.Length < 100)
                return;
            var rop = U32(r, 40);
            var dest = DeviceRect(I32(r, 24), I32(r, 28), I32(r, 32), I32(r, 36));
            var offBmi = (int)U32(r, 84);
            var cbBmi = (int)U32(r, 88);
            if (cbBmi == 0)
            {
                // A pattern blit fills the destination with the current brush (PATCOPY and friends).
                if (rop is 0x00F00021 or 0x005A0049 && _dc.Brush.Color is { } fill)
                    AddFilledRect(dest, fill);
                else if (rop == 0x00000042)
                    AddFilledRect(dest, new MetafileColor(0, 0, 0));
                else if (rop == 0x00FF0062)
                    AddFilledRect(dest, new MetafileColor(255, 255, 255));
                return;
            }

            Blit(r, dest, offBmi, cbBmi, (int)U32(r, 92), (int)U32(r, 96), rop);
            _ = stretch;
        }

        private void AlphaBlend(ReadOnlySpan<byte> r)
        {
            if (r.Length < 108)
                return;
            var dest = DeviceRect(I32(r, 24), I32(r, 28), I32(r, 32), I32(r, 36));
            var blend = U32(r, 40);
            var constantAlpha = (blend >> 16) & 0xFF;
            var perPixelAlpha = (blend >> 24) == 1;
            if (!TryDecodeDib(r, (int)U32(r, 84), (int)U32(r, 88), (int)U32(r, 92), (int)U32(r, 96), out var w, out var h, out var pixels, out var encoded))
                return;
            if (pixels is not null)
            {
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    var a = perPixelAlpha ? pixels[i + 3] : (byte)255;
                    if (perPixelAlpha && a > 0 && a < 255)
                    {
                        // AlphaBlend sources are premultiplied; hosts expect straight alpha.
                        pixels[i] = (byte)Math.Min(255, pixels[i] * 255 / a);
                        pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] * 255 / a);
                        pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] * 255 / a);
                    }

                    pixels[i + 3] = (byte)(a * constantAlpha / 255);
                }
            }

            FlushPendingMask();
            _commands.Add(new MetafileImageCommand(dest, w, h, pixels, encoded));
        }

        private void Blit(ReadOnlySpan<byte> r, MetafileRect dest, int offBmi, int cbBmi, int offBits, int cbBits, uint rop)
        {
            if (!TryDecodeDib(r, offBmi, cbBmi, offBits, cbBits, out var w, out var h, out var pixels, out var encoded))
                return;

            if (pixels is not null && rop == 0x008800C6) // SRCAND: likely an icon mask
            {
                FlushPendingMask();
                _pendingMask = (dest, w, h, pixels);
                return;
            }

            if (pixels is not null && rop is 0x00660046 or 0x00EE0086 && _pendingMask is { } mask &&
                mask.W == w && mask.H == h && SameRect(mask.Dest, dest))
            {
                // Mask (white = transparent) followed by the XOR/OR color image: compose one bitmap.
                for (var i = 0; i < pixels.Length; i += 4)
                    pixels[i + 3] = mask.Pixels[i] > 127 ? (byte)0 : (byte)255;
                _pendingMask = null;
                _commands.Add(new MetafileImageCommand(dest, w, h, pixels, null));
                return;
            }

            FlushPendingMask();
            _commands.Add(new MetafileImageCommand(dest, w, h, pixels, encoded));
        }

        private void FlushPendingMask()
        {
            if (_pendingMask is not { } mask)
                return;
            _pendingMask = null;
            // A lone SRCAND darkens only where the mask is black.
            var pixels = mask.Pixels;
            for (var i = 0; i < pixels.Length; i += 4)
                pixels[i + 3] = pixels[i] > 127 ? (byte)0 : (byte)255;
            _commands.Add(new MetafileImageCommand(mask.Dest, mask.W, mask.H, pixels, null));
        }

        private static bool SameRect(MetafileRect a, MetafileRect b) =>
            Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) < 0.5 &&
            Math.Abs(a.Width - b.Width) < 0.5 && Math.Abs(a.Height - b.Height) < 0.5;

        private void AddFilledRect(MetafileRect dest, MetafileColor color)
        {
            FlushPendingMask();
            var pts = new List<MetafilePoint>
            {
                new(dest.X, dest.Y), new(dest.Right, dest.Y), new(dest.Right, dest.Bottom), new(dest.X, dest.Bottom),
            };
            _commands.Add(new MetafilePathCommand([new MetafileFigure(pts, true)], color, null, 0, false));
        }

        private MetafileRect DeviceRect(double x, double y, double w, double h)
        {
            var a = ToDevice(x, y);
            var b = ToDevice(x + w, y + h);
            return new MetafileRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        }

        private bool TryDecodeDib(
            ReadOnlySpan<byte> r,
            int offBmi,
            int cbBmi,
            int offBits,
            int cbBits,
            out int width,
            out int height,
            out byte[]? pixels,
            out byte[]? encoded)
        {
            width = height = 0;
            pixels = encoded = null;
            if (offBmi <= 0 || cbBmi < 12 || offBmi + cbBmi > r.Length || offBits <= 0 || cbBits <= 0 || offBits + cbBits > r.Length)
                return false;
            return DibDecoder.TryDecode(r.Slice(offBmi, cbBmi), r.Slice(offBits, cbBits), MaxBitmapPixels, out width, out height, out pixels, out encoded);
        }

        // ---- primitives ----

        private static uint U32(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(s[offset..]);

        private static int I32(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadInt32LittleEndian(s[offset..]);

        private static MetafileColor ReadColor(ReadOnlySpan<byte> s, int offset) => new(s[offset], s[offset + 1], s[offset + 2]);

        private static MetafileRect ReadRect(ReadOnlySpan<byte> s, int offset)
        {
            var left = I32(s, offset);
            var top = I32(s, offset + 4);
            var right = I32(s, offset + 8);
            var bottom = I32(s, offset + 12);
            return new MetafileRect(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));
        }

        private static Matrix ReadMatrix(ReadOnlySpan<byte> s, int offset) => new(
            BinaryPrimitives.ReadSingleLittleEndian(s[offset..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[(offset + 4)..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[(offset + 8)..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[(offset + 12)..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[(offset + 16)..]),
            BinaryPrimitives.ReadSingleLittleEndian(s[(offset + 20)..]));
    }
}
