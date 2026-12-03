using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Tokens;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableSharedBorderWinnerTests
{
    private const double DipPerPoint = 4d / 3;
    private const int PixelsPerDip = 3;
    private static readonly Color Marker = Color.Parse("#1269B0");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    // Office's tcBorders implementation note assigns dotted/dashed fixed weight 1,
    // while single sz4 has weight 4. This is the measured Word R1C1/R1C2 pair,
    // not a general rule for spacing, nil, spans, compatibility flags or ties:
    // https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/7c791c5d-44c3-4fe8-abdd-8f136761bb93
    [Theory]
    [InlineData(BorderLineStyle.Dashed, "#008800")]
    [InlineData(BorderLineStyle.Dotted, "#800080")]
    public Task LiveSharedEdgeUsesThinSingleInsteadOfWiderFixedWeightPattern(
        BorderLineStyle competitor, string hex) => Session.Dispatch(() =>
    {
        var fixture = Create(competitor, hex);
        using var view = Paint.Layout(fixture.Document);
        var frame = FrameFor(view);
        var png = LivePixels(view);
        Observe("live-" + competitor, fixture, frame, png, null, null);
        using var image = SKBitmap.Decode(png);
        AssertLiveWinner(image, frame, Colors.Black, 0.5);
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    // Separate from the painter assertion so a live RED cannot prevent public Save
    // from exercising the same authored shared-edge contract independently.
    [Theory]
    [InlineData(BorderLineStyle.Dashed, "#008800")]
    [InlineData(BorderLineStyle.Dotted, "#800080")]
    public Task PublicSaveSharedEdgeUsesThinSingleInsteadOfWiderFixedWeightPattern(
        BorderLineStyle competitor, string hex) => Session.Dispatch(() =>
    {
        var fixture = Create(competitor, hex);
        using var view = Paint.Layout(fixture.Document);
        var frame = FrameFor(view);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        Observe("saved-" + competitor, fixture, frame, null, output.ToArray(), null);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var bands = SavedBands(pdf);
        Observe("saved-" + competitor, fixture, frame, null, output.ToArray(), bands);
        AssertSavedWinner(bands, fixture.Document, frame, Colors.Black, 0.5);
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    [Fact]
    public Task WiderSingleWinsWithoutAlwaysPreferringTheEarlierCell() => Session.Dispatch(() =>
    {
        // Both styles are single: sz12 weight12 wins over sz4 weight4. The
        // right-hand green edge must stay 1.5pt, not be suppressed with the patterns.
        var fixture = Create(BorderLineStyle.Single, "#008800");
        using var view = Paint.Layout(fixture.Document);
        var frame = FrameFor(view);
        var png = LivePixels(view);
        using var image = SKBitmap.Decode(png);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        Observe("wider-single", fixture, frame, png, output.ToArray(), null);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var bands = SavedBands(pdf);
        Observe("wider-single", fixture, frame, png, output.ToArray(), bands);
        AssertLiveWinner(image, frame, Color.Parse("#008800"), 1.5);
        AssertSavedWinner(bands, fixture.Document, frame, Color.Parse("#008800"), 1.5);
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    [Theory]
    [InlineData(BorderLineStyle.Dashed, "#008800")]
    [InlineData(BorderLineStyle.Dotted, "#800080")]
    public Task UncontestedOuterPatternRetainsRealVisibleInkAndGaps(
        BorderLineStyle pattern, string hex) => Session.Dispatch(() =>
    {
        var fixture = Create(pattern, hex);
        using var view = Paint.Layout(fixture.Document);
        var frame = FrameFor(view);
        var png = LivePixels(view);
        using var image = SKBitmap.Decode(png);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        Observe("outer-" + pattern, fixture, frame, png, output.ToArray(), null);
        using var pdf = PdfDocument.Open(output.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        var bands = SavedBands(pdf);
        Observe("outer-" + pattern, fixture, frame, png, output.ToArray(), bands);
        var ink = Color.Parse(hex);
        var inkSamples = 0;
        var gapSamples = 0;
        for (var alongPt = 20d; alongPt < 40; alongPt += 0.25)
        {
            // The PNG oracle samples a pixel, not the requested continuous point. Compare
            // PDF ink at that exact pixel center; a dash endpoint may lie between them.
            var requested = new Point(frame.LeftDip, frame.TopDip + alongPt * DipPerPoint);
            var sampled = new Point((Math.Floor(requested.X * PixelsPerDip) + 0.5) / PixelsPerDip,
                (Math.Floor(requested.Y * PixelsPerDip) + 0.5) / PixelsPerDip);
            var actual = Pixel(image, sampled);
            var point = PdfPoint(fixture.Document, frame, sampled.X, sampled.Y);
            // Compare only full-coverage native pixel interiors, not anti-alias boundary colors.
            if (Near(actual, ink))
            {
                VisibleAt(bands, point).Should().Be(ink, "the uncontested painted dash ink must survive Save");
                inkSamples++;
            }
            else if (Near(actual, Colors.White))
            {
                VisibleAt(bands, point).Should().Be(Colors.White, "a real painted gap must not become solid PDF ink");
                gapSamples++;
            }
        }
        inkSamples.Should().BeGreaterThan(10, "the outer patterned border must really be visible");
        gapSamples.Should().BeGreaterThan(3, "the fixture must expose real positive gaps, not just a dash operator");
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Table Table, TableCell[] Cells,
        CellBorders[] Borders, Paragraph[] Paragraphs, Run[] Runs, RunFormatting[] Formatting);
    private sealed record Frame(double LeftDip, double RightDip, double TopDip, Rect Paper)
    {
        public double SharedDip => (LeftDip + RightDip) / 2;
    }
    private sealed record Band(Rect Bounds, Color Ink);

    private static Fixture Create(BorderLineStyle competitor, string hex)
    {
        var (document, source) = Paint.Document("left");
        var formatting = source.Runs.Single().Formatting;
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 180;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([90, 90]);
        table.CellSpacingPt = 0;
        table.Formatting = new TableFormatting { Borders = false };
        table.Rows[0].HeightPt = 48;
        table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        var cells = table.Rows[0].Cells.ToArray();
        var border = new CellBorderEdge(competitor, hex, 1.5);
        cells[0].Borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Single, "#1269B0", 0.5),
            Left = border, Right = new CellBorderEdge(BorderLineStyle.Single, "#000000", 0.5), NoBottom = true,
        };
        cells[1].Borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Single, "#1269B0", 0.5),
            Left = border, NoRight = true, NoBottom = true,
        };
        var paragraphs = cells.Select(cell => cell.Paragraphs.Single()).ToArray();
        for (var index = 0; index < paragraphs.Length; index++)
        {
            paragraphs[index].Runs.Clear();
            paragraphs[index].Runs.Add(new Run(index == 0 ? "left" : "right", formatting));
        }
        document.Blocks[0] = table;
        return new(document, table, cells, cells.Select(cell => cell.Borders!).ToArray(), paragraphs,
            paragraphs.Select(paragraph => paragraph.Runs.Single()).ToArray(),
            paragraphs.Select(paragraph => paragraph.Runs.Single().Formatting).ToArray());
    }

    private static Frame FrameFor(DocumentView view)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var markers = new List<Rect>();
        Visit(drawing, Matrix.Identity);
        markers.Should().NotBeEmpty("actual blue top edges locate the fixed two-cell table independently of its shared winner");
        var left = markers.Min(rect => rect.Left); var right = markers.Max(rect => rect.Right);
        var top = markers[0].Y;
        markers.Should().OnlyContain(rect => rect.Height == 0 && Math.Abs(rect.Y - top) < 0.001);
        ((right - left) / DipPerPoint).Should().BeApproximately(180, 0.001);
        var paper = Paint.Capture(context => view.Render(context)).Paper
            ?? throw new InvalidOperationException("Actual paper origin was not recorded.");
        return new(left, right, top, paper);

        void Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested) Visit(nested, transform);
                else if (child is GeometryDrawing { Geometry: { } geometry, Brush: null,
                    Pen: { Brush: ISolidColorBrush brush } } && brush.Color == Marker)
                {
                    transform.M11.Should().Be(1); transform.M22.Should().Be(1);
                    transform.M12.Should().Be(0); transform.M21.Should().Be(0);
                    markers.Add(geometry.Bounds.TransformToAABB(transform));
                }
        }
    }

    private static byte[] LivePixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816 * PixelsPerDip, 1200 * PixelsPerDip), new Vector(288, 288));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var stream = new MemoryStream(); bitmap.Save(stream); return stream.ToArray();
    }
    private static Color Pixel(SKBitmap image, Point dip)
    {
        var x = (int)Math.Floor(dip.X * PixelsPerDip);
        var y = (int)Math.Floor(dip.Y * PixelsPerDip);
        x.Should().BeInRange(0, image.Width - 1); y.Should().BeInRange(0, image.Height - 1);
        var value = image.GetPixel(x, y); value.Alpha.Should().Be(255);
        return Color.FromRgb(value.Red, value.Green, value.Blue);
    }
    private static bool Near(Color actual, Color expected) => Math.Abs(actual.R - expected.R) <= 8
        && Math.Abs(actual.G - expected.G) <= 8 && Math.Abs(actual.B - expected.B) <= 8;

    private static void AssertLiveWinner(SKBitmap image, Frame frame, Color winner, double widthPt)
    {
        for (var alongPt = 20d; alongPt < 40; alongPt += 0.25)
            for (var crossPt = -1.5; crossPt <= 1.5; crossPt += 0.25)
            {
                // Exclude only the subpixel boundary zone. Every interior and exterior
                // sample still sees the final composited image, including later opaque overdraw.
                if (Math.Abs(Math.Abs(crossPt) - widthPt / 2) < 0.16) continue;
                var expected = Math.Abs(crossPt) < widthPt / 2 ? winner : Colors.White;
                var actual = Pixel(image, new Point(frame.SharedDip + crossPt * DipPerPoint,
                    frame.TopDip + alongPt * DipPerPoint));
                Near(actual, expected).Should().BeTrue(
                    "the visible shared strip at cross {0}pt / along {1}pt must be {2}, not {3}", crossPt, alongPt, expected, actual);
            }
    }

    private static Point PdfPoint(TextDocument document, Frame frame, double xDip, double yDip) =>
        new((xDip - frame.Paper.Left) / DipPerPoint, document.Page.HeightPt - (yDip - frame.Paper.Top) / DipPerPoint);

    private static void AssertSavedWinner(Band[] bands, TextDocument document, Frame frame, Color winner, double widthPt)
    {
        var center = PdfPoint(document, frame, frame.SharedDip, frame.TopDip + 30 * DipPerPoint);
        var roi = new Rect(center.X - 1.5, center.Y - 10, 3, 20);
        var relevant = bands.Where(band => band.Bounds.Intersects(roi)).ToArray();
        relevant.Should().NotBeEmpty();
        var xs = Cuts(roi.Left, roi.Right, relevant.SelectMany(band => new[] { band.Bounds.Left, band.Bounds.Right }));
        var ys = Cuts(roi.Top, roi.Bottom, relevant.SelectMany(band => new[] { band.Bounds.Top, band.Bounds.Bottom }));
        // Partition at actual ink boundaries and resolve the last opaque covering band.
        // This checks the visible region, not S counts, path grouping or raw overdraw.
        for (var row = 1; row < ys.Length; row++)
        {
            var y = (ys[row - 1] + ys[row]) / 2;
            VisibleAt(bands, new Point(center.X, y)).Should().Be(winner, "every shared-edge interval needs continuous winning ink");
            for (var column = 1; column < xs.Length; column++)
            {
                var x = (xs[column - 1] + xs[column]) / 2;
                if (Math.Abs(Math.Abs(x - center.X) - widthPt / 2) < 0.02) continue;
                var expected = Math.Abs(x - center.X) < widthPt / 2 ? winner : Colors.White;
                VisibleAt(bands, new Point(x, y)).Should().Be(expected,
                    "only the Office winner's {0}pt band may be visibly painted at {1},{2}", widthPt, x, y);
            }
        }
    }
    private static double[] Cuts(double min, double max, IEnumerable<double> values) =>
        values.Where(value => value > min && value < max).Append(min).Append(max).Distinct().Order().ToArray();
    private static Color VisibleAt(Band[] bands, Point point) =>
        bands.LastOrDefault(band => band.Bounds.Contains(point))?.Ink ?? Colors.White;

    // Narrow generated-PDF ink reader: opaque axis-aligned flat strokes/rectangles,
    // with pattern gaps expanded before compositing. Unexpected geometry/state is
    // an inspector failure, never silently treated as a successful border result.
    private static Band[] SavedBands(PdfDocument document)
    {
        var page = document.GetPage(1);
        AssertOpaqueStates(document, page);
        var bands = new List<Band>();
        foreach (var path in page.ExperimentalAccess.Paths)
            foreach (var subpath in path)
            {
                subpath.Commands.Should().OnlyContain(command => command.GetType() == typeof(PdfSubpath.Move)
                    || command.GetType() == typeof(PdfSubpath.Line) || command.GetType() == typeof(PdfSubpath.Close));
                var lines = subpath.Commands.OfType<PdfSubpath.Line>().ToArray();
                lines.Should().OnlyContain(line => double.IsFinite(line.From.X) && double.IsFinite(line.From.Y)
                    && double.IsFinite(line.To.X) && double.IsFinite(line.To.Y));
                if (path.IsFilled)
                {
                    var points = lines.SelectMany(line => new[] { (line.From.X, line.From.Y), (line.To.X, line.To.Y) }).Distinct().ToArray();
                    points.Should().HaveCount(4);
                    var left = points.Min(point => point.X); var right = points.Max(point => point.X);
                    var bottom = points.Min(point => point.Y); var top = points.Max(point => point.Y);
                    points.ToHashSet().SetEquals([(left, bottom), (right, bottom), (right, top), (left, top)])
                        .Should().BeTrue("the bounded generated fill must be a rectangle");
                    bands.Add(new(new Rect(left, bottom, right - left, top - bottom), PdfColor(path.FillColor)));
                }
                if (!path.IsStroked) continue;
                path.LineCapStyle.Should().Be(LineCapStyle.Butt);
                subpath.Commands.Should().NotContain(command => command.GetType() == typeof(PdfSubpath.Close),
                    "this generated stroke oracle supports open edge segments, not implicitly closed stroke geometry");
                var width = (double)path.LineWidth;
                width.Should().BeGreaterThan(0); double.IsFinite(width).Should().BeTrue();
                var dash = path.LineDashPattern?.Array.Select(value => (double)value).ToArray() ?? [];
                (path.LineDashPattern?.Phase ?? 0).Should().Be(0);
                foreach (var line in lines)
                {
                    var vertical = Math.Abs(line.From.X - line.To.X) < 0.000001;
                    var horizontal = Math.Abs(line.From.Y - line.To.Y) < 0.000001;
                    (vertical || horizontal).Should().BeTrue();
                    var start = vertical ? line.From.Y : line.From.X;
                    var end = vertical ? line.To.Y : line.To.X;
                    var direction = end >= start ? 1d : -1d;
                    var length = Math.Abs(end - start);
                    if (dash.Length > 0) { dash.Should().HaveCount(2); dash.Should().OnlyContain(value => double.IsFinite(value) && value > 0); }
                    var step = dash.Length == 0 ? length + 1 : dash[0] + dash[1];
                    for (var offset = 0d; offset < length; offset += step)
                    {
                        var inkLength = dash.Length == 0 ? length : Math.Min(dash[0], length - offset);
                        var a = start + direction * offset; var b = a + direction * inkLength;
                        var bounds = vertical ? new Rect(line.From.X - width / 2, Math.Min(a, b), width, Math.Abs(a - b))
                            : new Rect(Math.Min(a, b), line.From.Y - width / 2, Math.Abs(a - b), width);
                        bands.Count.Should().BeLessThan(10000, "the bounded fixture must not create an unbounded dash expansion");
                        bands.Add(new(bounds, PdfColor(path.StrokeColor)));
                    }
                }
            }
        bands.Should().NotBeEmpty();
        return bands.ToArray();
    }
    private static Color PdfColor(IColor? color)
    {
        color.Should().NotBeNull();
        var (r, g, b) = color!.ToRGBValues();
        return Color.FromRgb((byte)Math.Round((double)r * 255), (byte)Math.Round((double)g * 255), (byte)Math.Round((double)b * 255));
    }
    private static void AssertOpaqueStates(PdfDocument document, Page page)
    {
        var resources = Dictionary(document, Entry(page.Dictionary, "Resources"));
        foreach (var operation in page.Operations)
        {
            operation.Operator.Should().NotBe("Do", "this bounded fixture has no form/image paint to silently omit");
            if (operation is not SetGraphicsStateParametersFromDictionary stateOperation) continue;
            var state = Dictionary(document, Entry(Dictionary(document, Entry(resources, "ExtGState")), stateOperation.Name.Data));
            foreach (var key in new[] { "ca", "CA" })
                if (state.TryGet(NameToken.Create(key), out IToken alpha))
                    ((NumericToken)Resolve(document, alpha)).Double.Should().Be(1);
            if (state.TryGet(NameToken.Create("BM"), out IToken blend))
                Resolve(document, blend).Should().BeOfType<NameToken>().Which.Data.Should().Be("Normal");
            if (state.TryGet(NameToken.Create("SMask"), out IToken mask))
                Resolve(document, mask).Should().BeOfType<NameToken>().Which.Data.Should().Be("None");
        }
    }
    private static IToken Entry(DictionaryToken dictionary, string name) =>
        dictionary.TryGet(NameToken.Create(name), out IToken token) ? token : throw new InvalidDataException("Missing " + name);
    private static DictionaryToken Dictionary(PdfDocument document, IToken token) =>
        Resolve(document, token) as DictionaryToken ?? throw new InvalidDataException("Expected generated dictionary.");
    private static IToken Resolve(PdfDocument document, IToken token)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            if (token is not IndirectReferenceToken reference) return token;
            token = document.Structure.GetObject(reference.Data).Data;
        }
        throw new InvalidDataException("Unbounded generated reference.");
    }

    private static void Observe(string name, Fixture fixture, Frame frame, byte[]? png, byte[]? pdf, Band[]? bands)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHARED_BORDER_EVIDENCE") is not { Length: > 0 } directory) return;
        if (png is not null) File.WriteAllBytes(Path.Combine(directory, name + ".png"), png);
        if (pdf is not null) File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(new
        {
            frame, explicitCellSpacingPt = fixture.Table.CellSpacingPt,
            authoredBorders = fixture.Borders, savedOrderedInkBands = bands,
            qualification = "Native samples are actual composited pixels; PDF verdict is ordered opaque rectangular ink, not stroke/path cardinality. No new Word export or universal conflict policy claimed.",
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private static void AssertUnchanged(Fixture fixture)
    {
        fixture.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(fixture.Table);
        fixture.Table.CellSpacingPt.Should().Be(0); fixture.Table.ColumnWidthsPt.Should().Equal(90d, 90d);
        fixture.Table.Rows.Should().ContainSingle();
        for (var index = 0; index < 2; index++)
        {
            fixture.Table.Rows[0].Cells[index].Should().BeSameAs(fixture.Cells[index]);
            fixture.Cells[index].Borders.Should().BeSameAs(fixture.Borders[index]);
            fixture.Cells[index].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Paragraphs[index]);
            fixture.Paragraphs[index].Runs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Runs[index]);
            fixture.Runs[index].Formatting.Should().BeSameAs(fixture.Formatting[index]);
            fixture.Runs[index].Text.Should().Be(index == 0 ? "left" : "right");
        }
    }
}
