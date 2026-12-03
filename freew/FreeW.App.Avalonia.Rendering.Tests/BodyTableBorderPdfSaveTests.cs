using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableBorderPdfSaveTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    // Public-save transport controls with reference-specific Word pattern ratios (not universal metrics).
    // Distinct colors isolate the authored edge from table chrome, text and the page outline.
    [Theory]
    [InlineData(BorderLineStyle.Dashed, "#008800", 1)]
    [InlineData(BorderLineStyle.Dotted, "#800080", 1)]
    [InlineData(BorderLineStyle.Single, "#1269B0", 1)]
    [InlineData(BorderLineStyle.Double, "#A04316", 2)]
    public Task PublicSavePreservesThePaintedBodyCellBorderPattern(
        BorderLineStyle style, string hex, int strokeCount) => Session.Dispatch(() =>
    {
        var borders = new CellBorders
        {
            Top = new CellBorderEdge(style, hex, 1.5),
            NoLeft = true, NoRight = true, NoBottom = true,
        };
        var fixture = Create(borders);
        var ink = Color.Parse(hex);
        using var view = Paint.Layout(fixture.Document);
        var painted = PaintedEdges(view, ink);
        painted.Should().HaveCount(strokeCount);
        painted.Should().OnlyContain(edge => edge.Bounds.Width > 0 && edge.Bounds.Height == 0);
        foreach (var edge in painted)
        {
            edge.DashOffset.Should().Be(0, "this fixture starts its authored top edge with no dash phase shift");
            edge.Cap.Should().Be(PenLineCap.Flat, "the fixture retains its original flat-ended pen");
            if (style is BorderLineStyle.Dashed or BorderLineStyle.Dotted)
                edge.Dashes.Should().NotBeEmpty("the native body cell must actually paint the authored patterned pen");
            else
                edge.Dashes.Should().BeEmpty();
        }

        using var bytes = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(bytes.ToArray());
        pdf.NumberOfPages.Should().Be(1);
        ObserveSavedInk(style, view, fixture.Document, bytes.ToArray(), pdf.GetPage(1), ink, painted);
        var paper = Paint.Capture(context => view.Render(context)).Paper
            ?? throw new InvalidOperationException("The actual native paper origin was not recorded.");
        var expected = painted.SelectMany(edge => ExpandInk(
            (edge.Bounds.Left - paper.Left) / DipPerPoint,
            (edge.Bounds.Right - paper.Left) / DipPerPoint,
            fixture.Document.Page.HeightPt - (edge.Bounds.Y - paper.Top) / DipPerPoint,
            edge.WidthDip / DipPerPoint,
            edge.Dashes.Select(value => value * edge.WidthDip / DipPerPoint).ToArray(), edge.DashOffset)).ToArray();
        var actual = SavedInk(pdf.GetPage(1), ink);
        AssertInk(actual, expected);
        if (style is BorderLineStyle.Dashed or BorderLineStyle.Dotted)
        {
            // Reference-specific ratios, not a universal Word width scale or cap inference.
            // These follow transport checks, so the original solid PDF remains a genuine RED.
            var wordRatios = style == BorderLineStyle.Dashed ? new[] { 3d, 1d } : new[] { 1d, 1d };
            foreach (var edge in painted)
                edge.Dashes.Should().Equal(wordRatios);
            var ordered = actual.OrderBy(interval => interval.Left).ToArray();
            ordered[0].Left.Should().BeApproximately((painted[0].Bounds.Left - paper.Left) / DipPerPoint, 0.02,
                "the visible first dash must begin at the source edge, preserving phase zero");
            foreach (var interval in ordered)
                ((interval.Right - interval.Left) / interval.Thickness).Should().BeApproximately(wordRatios[0], 0.02);
            for (var index = 1; index < ordered.Length; index++)
            {
                var gap = ordered[index].Left - ordered[index - 1].Right;
                gap.Should().BeGreaterThan(0, "real positive gaps cannot be hidden by coordinate tolerance");
                (gap / ordered[index].Thickness).Should().BeApproximately(wordRatios[1], 0.02);
            }
            var sourceRight = (painted[0].Bounds.Right - paper.Left) / DipPerPoint;
            ((sourceRight - ordered[^1].Right) / ordered[^1].Thickness).Should().BeApproximately(1, 0.02,
                "the fixed 180pt source edge ends with the measured full trailing gap");
        }
        if (style == BorderLineStyle.Double)
        {
            var nativeY = painted.Select(edge => edge.Bounds.Y).Order().ToArray();
            var savedY = actual.Select(interval => interval.Y).Order().ToArray();
            savedY.Should().HaveCount(2);
            (savedY[1] - savedY[0]).Should().BeApproximately((nativeY[1] - nativeY[0]) / DipPerPoint, 0.02);
        }
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    [Fact]
    public Task PublicSaveClipsAMergedBodyCellEdgeToEachOwningMediaBox() => Session.Dispatch(() =>
    {
        const string hex = "#1269B0";
        var borders = new CellBorders
        {
            Left = new CellBorderEdge(BorderLineStyle.Single, hex, 1.5),
            NoTop = true, NoBottom = true, NoRight = true,
        };
        var fixture = Create(borders, mergedRows: 4);
        fixture.Document.Page.WidthPt = 260;
        fixture.Document.Page.HeightPt = 180;
        fixture.Document.Page.MarginTopPt = fixture.Document.Page.MarginBottomPt = 18;
        fixture.Document.Page.MarginLeftPt = fixture.Document.Page.MarginRightPt = 18;
        using var view = Paint.Layout(fixture.Document);
        view.PageCount.Should().BeGreaterThan(1);
        var painted = PaintedEdges(view, Color.Parse(hex));
        painted.Should().ContainSingle().Which.Bounds.Height.Should()
            .BeGreaterThan(fixture.Document.Page.HeightPt * DipPerPoint,
                "the merged source edge must really span a page boundary before checking clipping");

        using var bytes = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(bytes.ToArray());
        pdf.NumberOfPages.Should().BeGreaterThan(1);
        var pagesWithInk = 0;
        foreach (var page in pdf.GetPages())
        {
            var paths = page.ExperimentalAccess.Paths
                .Where(path => path.IsStroked && IsInk(path.StrokeColor, Color.Parse(hex))).ToArray();
            if (paths.Length > 0) pagesWithInk++;
            foreach (var path in paths)
            {
                path.IsFilled.Should().BeFalse();
                (path.LineDashPattern?.Array.Count ?? 0).Should().Be(0);
                foreach (var line in path.SelectMany(subpath => subpath.Commands).OfType<PdfSubpath.Line>())
                {
                    line.From.X.Should().BeApproximately(line.To.X, 0.001,
                        "clipping a vertical authored edge must not invent horizontal colored caps");
                    foreach (var point in new[] { line.From, line.To })
                    {
                        point.X.Should().BeInRange(-0.02, (double)page.Width + 0.02);
                        point.Y.Should().BeInRange(-0.02, (double)page.Height + 0.02);
                    }
                }
            }
        }
        pagesWithInk.Should().BeGreaterThan(1, "the long authored edge must be retained on more than one page");
        AssertUnchanged(fixture);
    }, CancellationToken.None);

    private static void ObserveSavedInk(BorderLineStyle style, DocumentView view, TextDocument document,
        byte[] bytes, Page page, Color ink, PaintedEdge[] painted)
    {
        if (Environment.GetEnvironmentVariable("FREEX_BODY_BORDER_EVIDENCE") is not { Length: > 0 } directory)
            return;
        File.WriteAllBytes(Path.Combine(directory, style + ".pdf"), bytes);
        // Reuse the existing production drawing recorder for the paper origin, not a second layout.
        var paper = Paint.Capture(context => view.Render(context)).Paper;
        var paths = page.ExperimentalAccess.Paths
            .Where(path => IsInk(path.StrokeColor, ink) || IsInk(path.FillColor, ink))
            .Select(path => new
            {
                path.IsFilled, path.IsStroked, width = (double)path.LineWidth,
                dash = path.LineDashPattern?.Array, phase = path.LineDashPattern?.Phase,
                subpaths = path.Select(subpath => subpath.Commands.Select(command =>
                    command is PdfSubpath.Line line
                        ? (object)new { kind = "Line", from = new[] { line.From.X, line.From.Y }, to = new[] { line.To.X, line.To.Y } }
                        : new { kind = command.GetType().Name }).ToArray()).ToArray(),
            }).ToArray();
        var observation = new
        {
            style, paper = paper is { } rect ? new { rect.X, rect.Y, rect.Width, rect.Height } : null,
            pageHeightPt = document.Page.HeightPt,
            painted = painted.Select(edge => new
            {
                edge.Bounds.X, edge.Bounds.Y, edge.Bounds.Width, edge.Bounds.Height,
                edge.WidthDip, edge.Dashes, edge.DashOffset, cap = edge.Cap.ToString(),
            }).ToArray(),
            paths,
        };
        File.WriteAllText(Path.Combine(directory, style + "-ink.json"),
            JsonSerializer.Serialize(observation, new JsonSerializerOptions { WriteIndented = true }));
    }

    private sealed record Fixture(TextDocument Document, Table Table, TableCell Cell,
        Paragraph Paragraph, Run Run, RunFormatting Formatting, CellBorders Borders, int Rows);

    private static Fixture Create(CellBorders borders, int mergedRows = 1)
    {
        // Reuse the normal sanitized, embedded-font body-table fixture; no external DOCX or font discovery.
        var (document, sourceParagraph) = Paint.Document("Body border");
        var formatting = sourceParagraph.Runs.Single().Formatting;
        var table = Table.Create(mergedRows, 1);
        table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 180;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(180);
        table.Formatting = table.Formatting with { Borders = false };
        var cell = table.Rows[0].Cells[0];
        var paragraph = cell.Paragraphs.Single();
        paragraph.Runs.Clear();
        var run = new Run("Body border", formatting); paragraph.Runs.Add(run);
        cell.Borders = borders;
        if (mergedRows > 1)
        {
            cell.VerticalMerge = VerticalMergeState.Restart;
            for (var row = 0; row < table.Rows.Count; row++)
            {
                table.Rows[row].HeightPt = 70;
                table.Rows[row].HeightRule = TableRowHeightRule.Exact;
                if (row > 0) table.Rows[row].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            }
        }
        document.Blocks[0] = table;
        return new(document, table, cell, paragraph, run, formatting, borders, mergedRows);
    }

    private sealed record PaintedEdge(Rect Bounds, double WidthDip, double[] Dashes, double DashOffset, PenLineCap Cap);

    private static PaintedEdge[] PaintedEdges(DocumentView view, Color ink)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var result = new List<PaintedEdge>();
        Visit(drawing, Matrix.Identity);
        return result.ToArray();

        void Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
            {
                if (child is DrawingGroup nested) Visit(nested, transform);
                else if (child is GeometryDrawing { Geometry: { } geometry, Brush: null,
                    Pen: { Brush: ISolidColorBrush brush } pen } && brush.Color == ink)
                {
                    transform.M11.Should().Be(1); transform.M22.Should().Be(1);
                    transform.M12.Should().Be(0); transform.M21.Should().Be(0);
                    result.Add(new(geometry.Bounds.TransformToAABB(transform), pen.Thickness,
                        pen.DashStyle?.Dashes?.ToArray() ?? [], pen.DashStyle?.Offset ?? 0, pen.LineCap));
                }
            }
        }
    }

    private sealed record InkInterval(double Left, double Right, double Y, double Thickness);

    private static InkInterval[] ExpandInk(double left, double right, double y, double width, double[] dashes, double phase)
    {
        double.IsFinite(left + right + y + width).Should().BeTrue();
        right.Should().BeGreaterThan(left); width.Should().BeGreaterThan(0);
        if (dashes.Length == 0) return [new(left, right, y, width)];
        dashes.Should().HaveCount(2);
        dashes.Should().OnlyContain(value => double.IsFinite(value) && value > 0);
        phase.Should().Be(0, "this bounded source edge starts at phase zero");
        var intervals = new List<InkInterval>();
        for (var cursor = left; cursor < right; cursor += dashes[0] + dashes[1])
        {
            intervals.Count.Should().BeLessThan(10000);
            intervals.Add(new(cursor, Math.Min(right, cursor + dashes[0]), y, width));
        }
        return intervals.ToArray();
    }

    private static InkInterval[] SavedInk(Page page, Color ink)
    {
        var intervals = new List<InkInterval>();
        foreach (var path in page.ExperimentalAccess.Paths)
        {
            if (path.IsStroked && IsInk(path.StrokeColor, ink))
            {
                path.IsFilled.Should().BeFalse();
                path.LineCapStyle.Should().Be(LineCapStyle.Butt);
                var dashes = path.LineDashPattern?.Array.Select(value => (double)value).ToArray() ?? [];
                foreach (var subpath in path)
                {
                    subpath.Commands.Should().OnlyContain(command => command.GetType() == typeof(PdfSubpath.Move) || command.GetType() == typeof(PdfSubpath.Line));
                    var lines = subpath.Commands.OfType<PdfSubpath.Line>().ToArray();
                    lines.Should().ContainSingle();
                    var line = lines[0];
                    line.From.Y.Should().BeApproximately(line.To.Y, 0.001);
                    intervals.AddRange(ExpandInk(line.From.X, line.To.X, line.From.Y, (double)path.LineWidth,
                        dashes, path.LineDashPattern?.Phase ?? 0));
                }
            }
            else if (path.IsFilled && IsInk(path.FillColor, ink))
            {
                // Skia's PDF backend outlines dash effects as filled rectangles. Accept exactly
                // those geometric ink bands, not arbitrary filled paths or bounding-box guesses.
                path.IsStroked.Should().BeFalse();
                foreach (var subpath in path)
                {
                    subpath.Commands.Should().OnlyContain(command => command.GetType() == typeof(PdfSubpath.Move) || command.GetType() == typeof(PdfSubpath.Line) || command.GetType() == typeof(PdfSubpath.Close));
                    subpath.Commands.OfType<PdfSubpath.Move>().Should().ContainSingle();
                    var lines = subpath.Commands.OfType<PdfSubpath.Line>().ToArray();
                    lines.Length.Should().BeInRange(3, 4);
                    lines.Should().OnlyContain(line => line.From.X == line.To.X || line.From.Y == line.To.Y);
                    var points = lines.SelectMany(line => new[] { (X: line.From.X, Y: line.From.Y), (X: line.To.X, Y: line.To.Y) })
                        .Distinct().ToArray();
                    points.Should().HaveCount(4);
                    var left = points.Min(point => point.X); var right = points.Max(point => point.X);
                    var bottom = points.Min(point => point.Y); var top = points.Max(point => point.Y);
                    right.Should().BeGreaterThan(left); top.Should().BeGreaterThan(bottom);
                    points.ToHashSet().SetEquals([(left, bottom), (right, bottom), (right, top), (left, top)])
                        .Should().BeTrue("the filled subpath must be an axis-aligned rectangle");
                    intervals.Add(new(left, right, (bottom + top) / 2, top - bottom));
                }
            }
        }
        return intervals.ToArray();
    }

    private static void AssertInk(InkInterval[] actual, InkInterval[] expected)
    {
        expected.Should().NotBeEmpty();
        actual = actual.OrderBy(interval => interval.Y).ThenBy(interval => interval.Left).ToArray();
        expected = expected.OrderBy(interval => interval.Y).ThenBy(interval => interval.Left).ToArray();
        actual.Should().HaveCount(expected.Length, "all and only the native pen's visible ink intervals must survive public save");
        foreach (var (saved, native) in actual.Zip(expected))
        {
            saved.Left.Should().BeApproximately(native.Left, 0.02);
            saved.Right.Should().BeApproximately(native.Right, 0.02);
            saved.Y.Should().BeApproximately(native.Y, 0.02);
            saved.Thickness.Should().BeApproximately(native.Thickness, 0.02);
        }
    }

    private static bool IsInk(IColor? value, Color expected)
    {
        if (value is null) return false;
        var (r, g, b) = value.ToRGBValues();
        return Math.Abs((double)r - expected.R / 255d) < 0.0001
            && Math.Abs((double)g - expected.G / 255d) < 0.0001
            && Math.Abs((double)b - expected.B / 255d) < 0.0001;
    }

    private static void AssertUnchanged(Fixture fixture)
    {
        fixture.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(fixture.Table);
        fixture.Table.Rows.Should().HaveCount(fixture.Rows);
        fixture.Table.Rows[0].Cells[0].Should().BeSameAs(fixture.Cell);
        fixture.Cell.Borders.Should().BeSameAs(fixture.Borders);
        fixture.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Paragraph);
        fixture.Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Run);
        fixture.Run.Formatting.Should().BeSameAs(fixture.Formatting);
        fixture.Paragraph.PlainText.Should().Be("Body border");
        fixture.Table.ColumnWidthsPt.Should().Equal(180d);
        if (fixture.Rows > 1)
        {
            fixture.Cell.VerticalMerge.Should().Be(VerticalMergeState.Restart);
            fixture.Table.Rows.Skip(1).Should().OnlyContain(row => row.Cells[0].VerticalMerge == VerticalMergeState.Continue);
            fixture.Table.Rows.Should().OnlyContain(row => row.HeightPt == 70 && row.HeightRule == TableRowHeightRule.Exact);
        }
    }
}
