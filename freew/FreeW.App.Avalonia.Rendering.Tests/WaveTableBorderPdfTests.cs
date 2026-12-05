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
using UglyToad.PdfPig.Filters;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Tokens;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class WaveTableBorderPdfTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly Color Ink = Color.Parse("#804000");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("top", .75)]
    [InlineData("bottom", .75)]
    [InlineData("left", .75)]
    [InlineData("right", .75)]
    [InlineData("top", 1.5)]
    [InlineData("bottom", 1.5)]
    [InlineData("left", 1.5)]
    [InlineData("right", 1.5)]
    public Task PublicPdfRetainsThePaintedWaveGeometryWidthAndAlpha(string side, double widthPt) =>
        Session.Dispatch(() =>
        {
            var document = Create(side, widthPt); var before = Snapshot(document);
            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.LoadDocument(document); view.Measure(new Size(900, 1200)); view.Arrange(new Rect(0, 0, 900, 1200));
            var native = Capture(view);
            native.Strokes.Should().NotBeEmpty();
            native.Strokes.Should().Contain(segment => Math.Abs(segment.A.X - segment.B.X) > .001
                && Math.Abs(segment.A.Y - segment.B.Y) > .001,
                "the actually painted source border must oscillate, independently of any PDF adapter");
            native.Strokes.Should().OnlyContain(segment => segment.Width > 0 && segment.Alpha > 0 && segment.Alpha < 1);
            byte[] nativePng;
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 1200), new Vector(96, 96)))
            {
                using (var context = bitmap.CreateDrawingContext()) view.Render(context);
                using var png = new MemoryStream(); bitmap.Save(png); nativePng = png.ToArray(); using var pixels = SKBitmap.Decode(nativePng);
                Enumerable.Range(0, pixels.Height).Sum(y => Enumerable.Range(0, pixels.Width).Count(x =>
                {
                    var color = pixels.GetPixel(x, y); return color.Red > color.Green + 4 && color.Green > color.Blue + 4;
                })).Should().BeGreaterThan(10, "native wave geometry must produce real visible brown pixels");
            }
            Snapshot(document).Should().Be(before);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            if (Environment.GetEnvironmentVariable("FREEX_WAVE_BORDER_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                var name = side + "-" + widthPt.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), output.ToArray());
                File.WriteAllBytes(Path.Combine(directory, name + ".native.png"), nativePng);
                File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(new
                {
                    Side = side, AuthoredWidthPt = widthPt, Native = native,
                    SourceBeforeSHA256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(before))),
                    SourceAfterSHA256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Snapshot(document)))),
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            using var pdf = PdfDocument.Open(output.ToArray());
            pdf.NumberOfPages.Should().Be(1); pdf.GetPage(1).Text.Should().Contain("WAVE_CELL");
            var paths = pdf.GetPage(1).ExperimentalAccess.Paths.Where(path => path.IsStroked && SameInk(path.StrokeColor)).ToArray();
            var saved = paths.SelectMany(path => path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                .Select(line => new Stroke(new Point(line.From.X, line.From.Y), new Point(line.To.X, line.To.Y),
                    (double)path.LineWidth, 1))).ToArray();
            saved.Should().Contain(segment => Math.Abs(segment.A.X - segment.B.X) > .001
                && Math.Abs(segment.A.Y - segment.B.Y) > .001,
                "public PDF must contain the native oscillation, not a straight style fallback");
            var expected = native.Strokes.Select(segment => segment with
            {
                A = PdfPoint(segment.A), B = PdfPoint(segment.B), Width = segment.Width / DipPerPoint,
            }).OrderBy(Key).ToArray();
            saved = saved.OrderBy(Key).ToArray();
            saved.Should().HaveCount(expected.Length);
            for (var index = 0; index < expected.Length; index++)
            {
                var actual = Canonical(saved[index]); var painted = Canonical(expected[index]);
                actual.A.X.Should().BeApproximately(painted.A.X, .003); actual.A.Y.Should().BeApproximately(painted.A.Y, .003);
                actual.B.X.Should().BeApproximately(painted.B.X, .003); actual.B.Y.Should().BeApproximately(painted.B.Y, .003);
                actual.Width.Should().BeApproximately(painted.Width, .001);
            }
            var alpha = AppliedStrokeAlphas(pdf, pdf.GetPage(1));
            alpha.Should().HaveCount(saved.Length, "each actual brown stroke needs its own effective-opacity witness");
            alpha.Should().OnlyContain(value => Math.Abs(value - native.Strokes[0].Alpha) < .001,
                "every saved brown stroke must retain native alpha through its own Form/gs ancestry");
            Snapshot(document).Should().Be(before);
            Point PdfPoint(Point point) => new((point.X - native.Paper.X) / DipPerPoint,
                document.Page.HeightPt - (point.Y - native.Paper.Y) / DipPerPoint);
        }, CancellationToken.None);

    private static TextDocument Create(string side, double widthPt)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 180;
        table.ColumnWidthsPt.Add(180); table.Formatting = table.Formatting with { Borders = false };
        table.Rows[0].HeightPt = 48; table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        var cell = table.Rows[0].Cells[0]; var edge = new CellBorderEdge(BorderLineStyle.Wave, "#804000", widthPt);
        cell.Borders = side switch { "top" => new CellBorders { Top = edge }, "bottom" => new CellBorders { Bottom = edge },
            "left" => new CellBorders { Left = edge }, "right" => new CellBorders { Right = edge },
            _ => throw new ArgumentOutOfRangeException(nameof(side)) };
        cell.Paragraphs.Single().Runs.Add(new Run("WAVE_CELL", DocumentEmbeddedFontTests.Formatting()));
        document.Blocks.Add(table); return document;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { Blocks = document.Blocks.Cast<object>().ToArray(), document.Page, document.DefaultRun, document.DefaultParagraph });
    private sealed record Stroke(Point A, Point B, double Width, double Alpha);
    private sealed record Native(Stroke[] Strokes, Point Paper);
    private static Native Capture(DocumentView view)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        var strokes = new List<Stroke>(); var papers = new List<Rect>(); Visit(drawing, Matrix.Identity, 1);
        return new(strokes.ToArray(), papers.Where(rect => rect.Width > 800 && rect.Height > 1000).Distinct()
            .Should().ContainSingle().Which.Position);
        void Visit(DrawingGroup group, Matrix parent, double inheritedAlpha)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested) Visit(nested, transform, inheritedAlpha * group.Opacity);
                else if (child is GeometryDrawing { Geometry: LineGeometry line,
                    Pen: { Brush: ISolidColorBrush brush } pen } && brush.Color.R == Ink.R && brush.Color.G == Ink.G && brush.Color.B == Ink.B)
                    strokes.Add(new(line.StartPoint.Transform(transform), line.EndPoint.Transform(transform), pen.Thickness,
                        inheritedAlpha * group.Opacity * brush.Opacity * brush.Color.A / 255d));
                else if (child is GeometryDrawing { Brush: ISolidColorBrush fill, Geometry: { } geometry } && fill.Color == Colors.White)
                    papers.Add(geometry.Bounds.TransformToAABB(transform));
        }
    }
    private static Stroke Canonical(Stroke segment) => segment.A.X < segment.B.X
        || segment.A.X == segment.B.X && segment.A.Y <= segment.B.Y ? segment : segment with { A = segment.B, B = segment.A };
    private static (double, double, double, double) Key(Stroke segment)
    { var value = Canonical(segment); return (Math.Round(value.A.X, 3), Math.Round(value.A.Y, 3), Math.Round(value.B.X, 3), Math.Round(value.B.Y, 3)); }
    private static bool SameInk(IColor? color)
    {
        if (color is null) return false; var (r, g, b) = color.ToRGBValues();
        return Math.Abs((double)r - Ink.R / 255d) < .001 && Math.Abs((double)g - Ink.G / 255d) < .001 && Math.Abs((double)b - Ink.B / 255d) < .001;
    }
    private sealed record StrokeState(double StrokeAlpha, double FillAlpha, Color? StrokeInk);
    private static double[] AppliedStrokeAlphas(PdfDocument document, Page page)
    {
        var alphas = new List<double>();
        using var encodedPage = new MemoryStream();
        foreach (var operation in page.Operations) { operation.Write(encodedPage); encodedPage.WriteByte((byte)'\n'); }
        Visit(encodedPage.ToArray(), Dictionary(document, Entry(page.Dictionary, "Resources")), new(1, 1, null), 1, 0);
        return alphas.ToArray();

        void Visit(byte[] content, DictionaryToken resources, StrokeState state, double groupAlpha, int depth)
        {
            if (depth > 16) throw new InvalidDataException("Unbounded generated Form ancestry.");
            var stack = new Stack<StrokeState>(); var arguments = new List<IToken>();
            using var input = new ByteArrayInputBytes(content);
            using var scanner = new CoreTokenScanner(input, ScannerScope.None, null);
            while (scanner.MoveNext())
            {
                if (scanner.CurrentToken is not OperatorToken operation) { arguments.Add(scanner.CurrentToken); continue; }
                switch (operation.Data)
                {
                    case "q": stack.Push(state); break;
                    case "Q": state = stack.Pop(); break;
                    case "RG":
                        state = state with { StrokeInk = Color.FromRgb(Channel(0), Channel(1), Channel(2)) }; break;
                    case "G": state = state with { StrokeInk = Color.FromRgb(Channel(0), Channel(0), Channel(0)) }; break;
                    case "K": case "SC": case "SCN":
                        throw new InvalidDataException("Unsupported generated stroke color space.");
                    case "gs":
                    {
                        var name = ((NameToken)arguments.Single()).Data;
                        var value = Dictionary(document, Entry(Dictionary(document, Entry(resources, "ExtGState")), name));
                        state = state with { StrokeAlpha = Number(value, "CA", state.StrokeAlpha),
                            FillAlpha = Number(value, "ca", state.FillAlpha) };
                        // This bounded RGB fixture has no masks or blend effects. Never ignore
                        // one and falsely declare its visible stroke opacity equal to /CA.
                        if (value.TryGet(NameToken.Create("SMask"), out IToken mask))
                            Name(Resolve(document, mask)).Should().Be("None");
                        if (value.TryGet(NameToken.Create("BM"), out IToken blend))
                            Name(Resolve(document, blend)).Should().Be("Normal");
                        break;
                    }
                    case "Do":
                    {
                        var name = ((NameToken)arguments.Single()).Data;
                        var form = (StreamToken)Resolve(document, Entry(Dictionary(document, Entry(resources, "XObject")), name));
                        var dictionary = form.StreamDictionary;
                        Name(Resolve(document, Entry(dictionary, "Subtype"))).Should().Be("Form");
                        var child = state; var inherited = groupAlpha;
                        if (dictionary.TryGet(NameToken.Create("Group"), out IToken groupToken))
                        {
                            var group = Dictionary(document, groupToken);
                            Name(Resolve(document, Entry(group, "S"))).Should().Be("Transparency");
                            ((BooleanToken)Resolve(document, Entry(group, "I"))).Data.Should().BeTrue();
                            if (group.TryGet(NameToken.Create("K"), out IToken knockout))
                                ((BooleanToken)Resolve(document, knockout)).Data.Should().BeFalse();
                            // Isolated transparency Forms are composited using OUTER nonstroking
                            // ca. Their inner CA/ca start at 1; multiplying inherited CA again
                            // would double-apply opacity. Keep each brown stroke's own ancestry.
                            inherited *= state.FillAlpha;
                            child = state with { StrokeAlpha = 1, FillAlpha = 1 };
                        }
                        var childResources = dictionary.TryGet(NameToken.Create("Resources"), out IToken resourceToken)
                            ? Dictionary(document, resourceToken) : resources;
                        Visit(form.Decode(DefaultFilterProvider.Instance).ToArray(), childResources, child, inherited, depth + 1);
                        break;
                    }
                    case "S": case "s": case "B": case "B*": case "b": case "b*":
                        if (state.StrokeInk == Ink) alphas.Add(groupAlpha * state.StrokeAlpha);
                        break;
                    case "BI": throw new InvalidDataException("Unexpected generated inline image.");
                }
                arguments.Clear();
            }
            stack.Should().BeEmpty("generated opacity inspection must balance q/Q");
            byte Channel(int index) => (byte)Math.Round(((NumericToken)arguments[index]).Double * 255);
        }
        double Number(DictionaryToken dictionary, string key, double fallback)
        {
            var value = dictionary.TryGet(NameToken.Create(key), out IToken token)
                ? ((NumericToken)Resolve(document, token)).Double : fallback;
            double.IsFinite(value).Should().BeTrue(); value.Should().BeInRange(0, 1); return value;
        }
        static string Name(IToken token) => token is NameToken name ? name.Data
            : throw new InvalidDataException("Unexpected generated mask/blend/Form type.");
    }
    private static IToken Entry(DictionaryToken dictionary, string name) => dictionary.TryGet(NameToken.Create(name), out IToken value)
        ? value : throw new InvalidDataException("Missing generated PDF entry: " + name);
    private static DictionaryToken Dictionary(PdfDocument document, IToken token) => (DictionaryToken)Resolve(document, token);
    private static IToken Resolve(PdfDocument document, IToken token) => token is IndirectReferenceToken reference
        ? document.Structure.GetObject(reference.Data).Data : token;
}
