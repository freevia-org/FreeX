using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FluentAssertions.Execution;
using Free.Shared.Pdf;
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
using Xunit.Abstractions;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using PdfLine = Free.Shared.Pdf.PdfLine;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ShapedBodyDecorationPdfSaveTests(ITestOutputHelper output)
{
    private const double DipPerPoint = 4d / 3;
    private const string SourceText = "a\u0301gyp";
    private static readonly Color Ink = Color.Parse("#B0289A");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    // These are the model's single-underline/single-strike booleans. Double, wavy, dotted,
    // words-only and independently colored Word underlines have no typed representation here.
    [Theory]
    [InlineData(true, false, 1d)]
    [InlineData(true, false, 2d)]
    [InlineData(false, true, 1d)]
    [InlineData(false, true, 2d)]
    [InlineData(false, false, 1d)]
    public Task PublicSaveKeepsThePaintedShapedDecorationSegments(bool underline, bool strike, double spacing) =>
        Session.Dispatch(() =>
        {
            var source = DocumentEmbeddedFontTests.Document();
            source.Blocks.Clear();
            source.Page.MarginTopPt = 36;
            var paragraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with
                {
                    SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                    SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    LineRule = LineSpacingRule.Multiple, LineSpacing = spacing, LineSpacingIsSet = true,
                },
            };
            paragraph.Runs.Add(new Run(SourceText, DocumentEmbeddedFontTests.Formatting() with
            {
                Underline = underline, Strikethrough = strike, ColorHex = "#B0289A", NoProof = true,
            }));
            source.Blocks.Add(paragraph);
            var document = DocumentEmbeddedFontTests.Reopen(source);
            var accepted = document.Blocks.OfType<Paragraph>().Should().ContainSingle().Which;
            var sourceRun = accepted.Runs.Should().ContainSingle().Which;
            var sourceFormatting = sourceRun.Formatting;
            var sourceParagraphFormatting = accepted.Formatting;
            var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
            sourceFormatting.Underline.Should().Be(underline);
            sourceFormatting.Strikethrough.Should().Be(strike);
            sourceParagraphFormatting.LineRule.Should().Be(LineSpacingRule.Multiple);
            sourceParagraphFormatting.LineSpacing.Should().Be(spacing);
            sourceParagraphFormatting.LineSpacingIsSet.Should().BeTrue();

            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.LoadDocument(document);
            view.Measure(new Size(816, 1200));
            view.Arrange(new Rect(0, 0, 816, 1200));
            var before = Record(view);
            var label = $"{(underline ? "underline" : strike ? "strike" : "none")}-multiple-{spacing:0}";
            SaveObservation(label + "-painted.json", new
            {
                before.Strokes, before.Problems,
                Text = before.Text.Select(run => new
                {
                    run.Text, run.Family, run.FontHash, run.EmSize,
                    Baseline = new { run.Baseline.X, run.Baseline.Y },
                    Transform = run.Transform.ToString(),
                    Glyphs = run.Glyphs.Select(glyph => new
                    {
                        glyph.GlyphIndex, glyph.GlyphCluster, glyph.GlyphAdvance,
                        Offset = new { glyph.GlyphOffset.X, glyph.GlyphOffset.Y },
                    }),
                }),
            });
            using var saved = new MemoryStream();
            var report = FreeWAvaloniaPdfExport.Save(view, saved);
            SaveBytes(label + ".pdf", saved.ToArray());
            using var pdf = PdfDocument.Open(saved.ToArray());
            var page = pdf.GetPage(1);
            SaveObservation(label + "-saved-paths.json", page.ExperimentalAccess.Paths
                .Where(path => IsInk(path.StrokeColor)).Select(path => new
                {
                    path.IsStroked, path.IsFilled, path.LineWidth,
                    Cap = path.LineCapStyle.ToString(), Dash = path.LineDashPattern?.Array,
                    Commands = path.SelectMany(subpath => subpath.Commands).Select(command => command is PdfSubpath.Line line
                        ? new { Kind = "Line", X1 = line.From.X, Y1 = line.From.Y, X2 = line.To.X, Y2 = line.To.Y }
                        : new { Kind = command.GetType().Name, X1 = 0d, Y1 = 0d, X2 = 0d, Y2 = 0d }),
                }));
            before.Problems.Should().BeEmpty("the fixture must record unscaled horizontal decoration strokes");
            report.Backend.Should().Be(PdfExportBackend.Skia);
            var paper = before.Paper.Should().ContainSingle(rectangle =>
                Math.Abs(rectangle.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rectangle.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;
            // One complete combining-bearing run proves this is the shaped painter, rather
            // than a scalar fixture that happens to concatenate to the same Unicode string.
            var painted = before.Text.Should().ContainSingle(run => run.Text == SourceText).Which;
            painted.FontHash.Should().Be(DocumentEmbeddedFontTests.Hash(sourceFont));
            painted.Glyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
            painted.Glyphs.Select(glyph => glyph.GlyphCluster).Should().NotContain(1,
                "the acute belongs to the first combining cluster, not a separate source character");

            pdf.NumberOfPages.Should().Be(1);
            ((double)page.Width).Should().BeApproximately(document.Page.WidthPt, 0.001);
            ((double)page.Height).Should().BeApproximately(document.Page.HeightPt, 0.001);
            SelectableText(page).Should().Be(SourceText);
            AssertSavedGlyphs(pdf, page, painted, sourceFont, paper.Position, document.Page.HeightPt);

            var firstGlyph = painted.Glyphs[0];
            var firstOffset = new Point(firstGlyph.GlyphOffset.X, firstGlyph.GlyphOffset.Y).Transform(painted.Transform)
                - new Point().Transform(painted.Transform);
            var savedBaseline = new Point(page.Letters[0].StartBaseLine.X - firstOffset.X / DipPerPoint,
                page.Letters[0].StartBaseLine.Y + firstOffset.Y / DipPerPoint);
            var liveBaseline = painted.Baseline.Transform(painted.Transform);
            var expected = before.Strokes.Select(line => new Stroke(
                (line.Left - liveBaseline.X) / DipPerPoint, (line.Right - liveBaseline.X) / DipPerPoint,
                (line.Y - liveBaseline.Y) / DipPerPoint, line.Thickness / DipPerPoint, line.Cap)).OrderBy(line => line.Left).ToArray();
            var actual = SavedStrokes(page).Select(line => line with
            {
                Left = line.Left - savedBaseline.X, Right = line.Right - savedBaseline.X,
                Y = savedBaseline.Y - line.Y,
            }).OrderBy(line => line.Left).ToArray();
            output.WriteLine($"underline={underline}; strike={strike}; spacing={spacing}; " +
                $"actual-family={painted.Family}; font-sha256={painted.FontHash}; glyphs={string.Join(',', painted.Glyphs.Select(glyph => glyph.GlyphIndex))}");
            output.WriteLine($"painted segments: {string.Join("; ", expected.Select(line => line.ToString()))}");
            output.WriteLine($"saved segments: {string.Join("; ", actual.Select(line => line.ToString()))}");

            // Freeze the source/glyph controls before checking the intended decoration policy.
            // The retained DrawingGroup can borrow layout glyphs, so Record copies its values.
            var after = Record(view);
            after.Problems.Should().BeEmpty();
            after.Strokes.Should().Equal(before.Strokes);
            var afterText = after.Text.Should().ContainSingle(run => run.Text == SourceText).Which;
            afterText.FontHash.Should().Be(painted.FontHash);
            afterText.Glyphs.Should().Equal(painted.Glyphs);
            afterText.Baseline.Should().Be(painted.Baseline);
            afterText.Transform.Should().Be(painted.Transform);
            afterText.EmSize.Should().Be(painted.EmSize);
            accepted.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
            sourceRun.Formatting.Should().BeSameAs(sourceFormatting);
            accepted.Formatting.Should().BeSameAs(sourceParagraphFormatting);
            accepted.PlainText.Should().Be(SourceText);
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(sourceFont);

            if (!underline && !strike)
            {
                expected.Should().BeEmpty();
                actual.Should().BeEmpty();
                return;
            }
            expected.Should().NotBeEmpty("an authored decoration must actually be painted in this fixture");
            using var assertions = new AssertionScope();
            actual.Should().HaveCount(expected.Length,
                "saved decoration segments must keep the actual painter's ink gaps, not join them into one line");
            foreach (var (paintedLine, savedLine) in expected.Zip(actual))
            {
                savedLine.Left.Should().BeApproximately(paintedLine.Left, 0.02);
                savedLine.Right.Should().BeApproximately(paintedLine.Right, 0.02);
                savedLine.Y.Should().BeApproximately(paintedLine.Y, 0.02,
                    "the decoration's distance from its own actual glyph baseline is independent of paragraph line advance");
                savedLine.Thickness.Should().BeApproximately(paintedLine.Thickness, 0.02);
                savedLine.Cap.Should().Be(paintedLine.Cap);
            }
        }, CancellationToken.None);

    [Fact]
    public Task MixedShapedRunsKeepTheirOwnGlyphThenDecorationPaintOrder() => Session.Dispatch(() =>
    {
        const string secondText = "A\u0301gyp";
        var secondInk = Color.Parse("#1670A0");
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with
        { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } };
        paragraph.Runs.Add(new Run(SourceText, DocumentEmbeddedFontTests.Formatting() with
        { Underline = true, ColorHex = "#B0289A", NoProof = true }));
        paragraph.Runs.Add(new Run(secondText, DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 24, Strikethrough = true, ColorHex = "#1670A0", NoProof = true }));
        document.Blocks.Add(paragraph);
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var sourceRuns = paragraph.Runs.ToArray();
        var sourceFormats = sourceRuns.Select(run => run.Formatting).ToArray();
        var first = Record(view);
        var second = Record(view, secondText, secondInk);
        first.Problems.Should().BeEmpty(); second.Problems.Should().BeEmpty();
        var a = first.Text.Should().ContainSingle().Which;
        var b = second.Text.Should().ContainSingle().Which;
        var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        a.FontHash.Should().Be(DocumentEmbeddedFontTests.Hash(sourceFont)); b.FontHash.Should().Be(a.FontHash);
        a.Glyphs.Concat(b.Glyphs).Should().OnlyContain(glyph => glyph.GlyphIndex != 0);

        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var paintedOrder = DrawOrder(drawing).ToArray();
        var content = view.BuildPdfContent();
        var savedOrder = content.Pages.Should().ContainSingle().Which.Ops.Select(operation => operation switch
        {
            PdfText text when text.Text == SourceText || text.Text == secondText => "text:" + text.Text,
            PdfLine line when line.Color == new PdfColor(Ink.R, Ink.G, Ink.B) => "line:first",
            PdfLine line when line.Color == new PdfColor(secondInk.R, secondInk.G, secondInk.B) => "line:second",
            _ => null,
        }).Where(operation => operation is not null).ToArray();
        // This order comes from the actual painter, not from assumptions about marker/body
        // baselines or a synthetic list with all text followed by all decorations.
        paintedOrder.Should().ContainInOrder("text:" + SourceText, "line:first", "text:" + secondText, "line:second");
        savedOrder.Should().Equal(paintedOrder);
        using var outputPdf = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, outputPdf).Backend.Should().Be(PdfExportBackend.Skia);
        SaveBytes("mixed-owner-order.pdf", outputPdf.ToArray());
        using var pdf = PdfDocument.Open(outputPdf.ToArray());
        var page = pdf.GetPage(1);
        SelectableText(page).Should().Be(SourceText + secondText);
        GeneratedPdfGlyphUse.Read(pdf, 1).Sum(run => run.EmbeddedProgramGids.Length)
            .Should().Be(a.Glyphs.Length + b.Glyphs.Length, "no owner may emit duplicate glyph text");
        AssertStrokes(first, Ink); AssertStrokes(second, secondInk);
        paragraph.Runs.Should().Equal(sourceRuns);
        for (var index = 0; index < sourceRuns.Length; index++) sourceRuns[index].Formatting.Should().BeSameAs(sourceFormats[index]);
        paragraph.PlainText.Should().Be(SourceText + secondText);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(sourceFont);

        void AssertStrokes(Recording recording, Color color)
        {
            var paper = recording.Paper.Should().ContainSingle(rect =>
                Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;
            var expected = recording.Strokes.OrderBy(line => line.Left).ToArray();
            var actual = SavedStrokes(page, color).OrderBy(line => line.Left).ToArray();
            actual.Should().HaveCount(expected.Length);
            foreach (var (paint, saved) in expected.Zip(actual))
            {
                saved.Left.Should().BeApproximately((paint.Left - paper.Left) / DipPerPoint, 0.02);
                saved.Right.Should().BeApproximately((paint.Right - paper.Left) / DipPerPoint, 0.02);
                saved.Y.Should().BeApproximately(document.Page.HeightPt - (paint.Y - paper.Top) / DipPerPoint, 0.02);
                saved.Thickness.Should().BeApproximately(paint.Thickness / DipPerPoint, 0.02);
                saved.Cap.Should().Be(paint.Cap);
            }
        }

        IEnumerable<string> DrawOrder(DrawingGroup group)
        {
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var item in DrawOrder(nested)) yield return item;
                else if (child is GlyphRunDrawing { GlyphRun: { } glyph }
                    && glyph.Characters.Span.ToString() is var text && (text == SourceText || text == secondText))
                    yield return "text:" + text;
                else if (child is GeometryDrawing { Brush: null, Pen.Brush: ISolidColorBrush brush })
                {
                    if (brush.Color == Ink) yield return "line:first";
                    else if (brush.Color == secondInk) yield return "line:second";
                }
        }
    }, CancellationToken.None);

    [Fact]
    public Task ZeroAdvanceStyledRunKeepsItsOwnerAndOmitsOnlyItsFlatNoOpStroke() => Session.Dispatch(() =>
    {
        const string visibleText = "a\u0301";
        const string zeroText = "\u200B";
        char.IsControl(zeroText[0]).Should().BeFalse();
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(visibleText, DocumentEmbeddedFontTests.Formatting() with { NoProof = true }));
        paragraph.Runs.Add(new Run(zeroText, DocumentEmbeddedFontTests.Formatting() with
        { Strikethrough = true, ColorHex = "#B0289A", NoProof = true }));
        document.Blocks.Add(paragraph);
        var sourceRuns = paragraph.Runs.ToArray();
        var sourceFormats = sourceRuns.Select(run => run.Formatting).ToArray();
        var fontBytes = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var before = Capture();
        var visible = before.Visible.Should().ContainSingle().Which;
        visible.GlyphInfos.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        DocumentEmbeddedFontTests.FontHash(visible.GlyphTypeface).Should().Be(DocumentEmbeddedFontTests.Hash(fontBytes));
        SaveObservation("zero-advance-painted.json", new
        {
            Glyphs = before.Glyphs.Select(glyph => new
            {
                Text = glyph.Characters.Span.ToString(), glyph.Metrics.Width,
                Family = glyph.GlyphTypeface.FamilyName,
                FontHash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface),
                Infos = glyph.GlyphInfos.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance }),
            }),
            Lines = before.Lines.Select(line => new
            { line.Bounds.X, line.Bounds.Y, line.Bounds.Width, line.Bounds.Height, line.Thickness, Cap = line.Cap.ToString() }),
        });
        var zero = before.Glyphs.Should().ContainSingle().Which;
        zero.GlyphInfos.Should().NotBeEmpty("this must observe a real retained zero-advance run, not infer one from Unicode");
        zero.Metrics.Width.Should().Be(0);
        zero.GlyphInfos.Should().OnlyContain(glyph => glyph.GlyphAdvance == 0);
        var noOp = before.Lines.Should().ContainSingle().Which;
        noOp.Bounds.Width.Should().Be(0); noOp.Bounds.Height.Should().Be(0);
        noOp.Thickness.Should().BeGreaterThan(0); noOp.Cap.Should().Be(PenLineCap.Flat);

        using var saved = new MemoryStream();
        FreeWAvaloniaPdfExportResult? report = null;
        var exception = Xunit.Record.Exception(() => { report = FreeWAvaloniaPdfExport.Save(view, saved); });
        SaveBytes("zero-advance.pdf", saved.ToArray());
        SaveObservation("zero-advance-save.json", new
        { Exception = exception?.ToString(), Bytes = saved.Length, RetainedGlyphReferenceUnchanged = Capture().Glyphs.Any(glyph => ReferenceEquals(glyph, zero)) });
        if (exception is not null) saved.Length.Should().Be(0, "an unsupported draw must fail before writing its target");
        exception.Should().BeNull("an observed zero-length flat-cap stroke is a no-op, while its glyph/text owner must remain");
        report!.Backend.Should().Be(PdfExportBackend.Skia);
        var contentText = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
        contentText.Should().ContainSingle(text => text.Text == zeroText);
        string.Concat(contentText.Select(text => text.Text)).Should().Be(visibleText + zeroText);
        using var pdf = PdfDocument.Open(saved.ToArray());
        SavedStrokes(pdf.GetPage(1)).Should().BeEmpty("the flat zero-length stroke paints nothing");
        SaveObservation("zero-advance-transport.json", new
        {
            // Extraction of a zero-width format character is a separate transport/parser
            // question; Letters omission alone is not evidence that the owner was dropped.
            SelectableText = SelectableText(pdf.GetPage(1)),
            Physical = GeneratedPdfGlyphUse.Read(pdf, 1).Select(run => new
            {
                run.Font.BaseFont, run.Cids, run.EmbeddedProgramGids,
                ToUnicodeSHA256 = run.Font.ToUnicodeCMap is { } cmap ? DocumentEmbeddedFontTests.Hash(cmap) : null,
            }),
        });
        Capture().Glyphs.Should().ContainSingle().Which.Should().BeSameAs(zero,
            "recording decorations must use the retained line's exact glyph reference");
        paragraph.Runs.Should().Equal(sourceRuns);
        for (var index = 0; index < sourceRuns.Length; index++) sourceRuns[index].Formatting.Should().BeSameAs(sourceFormats[index]);
        paragraph.PlainText.Should().Be(visibleText + zeroText);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(fontBytes);

        (GlyphRun[] Glyphs, GlyphRun[] Visible, (Rect Bounds, double Thickness, PenLineCap Cap)[] Lines) Capture()
        {
            var group = new DrawingGroup(); using (var context = group.Open()) view.Render(context);
            var glyphs = new List<GlyphRun>(); var visible = new List<GlyphRun>();
            var lines = new List<(Rect, double, PenLineCap)>();
            Visit(group, Matrix.Identity);
            return (glyphs.ToArray(), visible.ToArray(), lines.ToArray());

            void Visit(DrawingGroup drawing, Matrix parent)
            {
                var transform = (drawing.Transform?.Value ?? Matrix.Identity) * parent;
                foreach (var child in drawing.Children)
                    if (child is DrawingGroup nested) Visit(nested, transform);
                    else if (child is GlyphRunDrawing { GlyphRun: { } glyph } && glyph.Characters.Span.ToString() == zeroText)
                        glyphs.Add(glyph);
                    else if (child is GlyphRunDrawing { GlyphRun: { } visibleGlyph } && visibleGlyph.Characters.Span.ToString() == visibleText)
                        visible.Add(visibleGlyph);
                    else if (child is GeometryDrawing { Brush: null, Geometry: { } geometry, Pen: { Brush: ISolidColorBrush brush } pen }
                        && brush.Color == Ink)
                        lines.Add((geometry.Bounds.TransformToAABB(transform), pen.Thickness, pen.LineCap));
            }
        }
    }, CancellationToken.None);

    private static void AssertSavedGlyphs(PdfDocument pdf, Page page, PaintedText painted, byte[] sourceFont,
        Point pageOrigin, double pageHeight)
    {
        var saved = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        saved.Should().HaveCount(painted.Glyphs.Length);
        page.Letters.Should().HaveCount(painted.Glyphs.Length);
        using var sourceData = SKData.CreateCopy(sourceFont);
        using var sourceFace = SKTypeface.FromData(sourceData);
        using var sourceTypeface = new SKFont(sourceFace, (float)painted.EmSize);
        var advance = 0d;
        for (var index = 0; index < painted.Glyphs.Length; index++)
        {
            var glyph = painted.Glyphs[index];
            var point = (painted.Baseline + new Vector(advance + glyph.GlyphOffset.X, glyph.GlyphOffset.Y)).Transform(painted.Transform);
            page.Letters[index].StartBaseLine.X.Should().BeApproximately((point.X - pageOrigin.X) / DipPerPoint, 0.02);
            page.Letters[index].StartBaseLine.Y.Should().BeApproximately(pageHeight - (point.Y - pageOrigin.Y) / DipPerPoint, 0.02);
            saved[index].Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var subsetData = SKData.CreateCopy(saved[index].Font.EmbeddedTrueTypeProgram!);
            using var subsetFace = SKTypeface.FromData(subsetData);
            using var subsetFont = new SKFont(subsetFace, (float)painted.EmSize);
            using var sourceOutline = sourceTypeface.GetGlyphPath(glyph.GlyphIndex);
            using var savedOutline = subsetFont.GetGlyphPath(saved[index].Gid);
            sourceOutline.Should().NotBeNull();
            savedOutline.Should().NotBeNull();
            savedOutline!.ToSvgPathData().Should().Be(sourceOutline!.ToSvgPathData(),
                "the saved subset must paint the actual source glyph, not merely report the same font name");
            advance += glyph.GlyphAdvance;
        }
    }

    private sealed record Stroke(double Left, double Right, double Y, double Thickness, string Cap);
    private sealed record PaintedText(string Text, string Family, string FontHash, GlyphInfo[] Glyphs,
        double EmSize, Point Baseline, Matrix Transform);
    private sealed record Recording(Stroke[] Strokes, PaintedText[] Text, Rect[] Paper, string[] Problems);

    private static Recording Record(DocumentView view, string textToRecord = SourceText, Color? strokeInk = null)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) view.Render(context);
        var strokes = new List<Stroke>(); var text = new List<PaintedText>(); var paper = new List<Rect>();
        var problems = new List<string>();
        Visit(group, Matrix.Identity);
        return new(strokes.ToArray(), text.ToArray(), paper.ToArray(), problems.ToArray());

        void Visit(DrawingGroup drawing, Matrix parent)
        {
            var transform = (drawing.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in drawing.Children)
            {
                if (child is DrawingGroup nested) Visit(nested, transform);
                else if (child is GlyphRunDrawing { GlyphRun: { } glyph } && glyph.Characters.Span.ToString() == textToRecord)
                    text.Add(new(glyph.Characters.Span.ToString(), glyph.GlyphTypeface.FamilyName,
                        DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface), glyph.GlyphInfos.ToArray(),
                        glyph.FontRenderingEmSize, glyph.BaselineOrigin, transform));
                else if (child is GeometryDrawing { Geometry: { } geometry } shape)
                {
                    if (shape.Brush is ISolidColorBrush brush && brush.Color == Colors.White)
                        paper.Add(geometry.Bounds.TransformToAABB(transform));
                    var pen = shape.Pen;
                    if (shape.Brush is not null || pen is null || pen.Brush is not ISolidColorBrush ink || ink.Color != (strokeInk ?? Ink)) continue;
                    // DrawLineCore records PlatformGeometry, not necessarily public LineGeometry.
                    // A horizontal path's geometric bounds are its centerline, excluding the pen.
                    if (Math.Abs(geometry.Bounds.Height) > 0.001 || geometry.Bounds.Width <= 0
                        || transform.M11 != 1 || transform.M22 != 1 || transform.M12 != 0 || transform.M21 != 0
                        || (pen.DashStyle?.Dashes?.Count ?? 0) != 0)
                        problems.Add($"Unexpected stroke bounds={geometry.Bounds}, transform={transform}, dash={pen.DashStyle}");
                    var left = geometry.Bounds.TopLeft.Transform(transform);
                    var right = geometry.Bounds.TopRight.Transform(transform);
                    strokes.Add(new(left.X, right.X, left.Y, pen.Thickness, pen.LineCap switch
                    {
                        PenLineCap.Flat => "butt", PenLineCap.Round => "round", PenLineCap.Square => "square",
                        _ => throw new InvalidOperationException("Unknown painted line cap."),
                    }));
                }
            }
        }
    }

    private static IEnumerable<Stroke> SavedStrokes(Page page, Color? ink = null)
    {
        // Pinned PdfPig1.7.0-custom-5: PdfPath is List<PdfSubpath>; LineWidth is decimal,
        // and Line.From/To are the public parsed path centerlines in PDF page coordinates.
        foreach (var path in page.ExperimentalAccess.Paths.Where(path => path.IsStroked && IsInk(path.StrokeColor, ink)))
        {
            path.IsFilled.Should().BeFalse();
            (path.LineDashPattern?.Array.Count ?? 0).Should().Be(0);
            foreach (var subpath in path)
                foreach (var command in subpath.Commands)
                {
                    if (command is PdfSubpath.Move) continue;
                    command.Should().BeOfType<PdfSubpath.Line>("these saved single decorations must remain horizontal strokes");
                    var line = (PdfSubpath.Line)command;
                    line.From.Y.Should().BeApproximately(line.To.Y, 0.001);
                    yield return new(Math.Min(line.From.X, line.To.X), Math.Max(line.From.X, line.To.X),
                        line.From.Y, (double)path.LineWidth, path.LineCapStyle switch
                        {
                            LineCapStyle.Butt => "butt", LineCapStyle.Round => "round", LineCapStyle.ProjectingSquare => "square",
                            _ => throw new InvalidOperationException("Unknown saved line cap."),
                        });
                }
        }
    }

    private static bool IsInk(IColor? color, Color? expected = null)
    {
        if (color is null) return false;
        var (red, green, blue) = color.ToRGBValues();
        var ink = expected ?? Ink;
        return Math.Abs(red - ink.R / 255d) < 0.002 && Math.Abs(green - ink.G / 255d) < 0.002
            && Math.Abs(blue - ink.B / 255d) < 0.002;
    }

    private static void SaveBytes(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHAPED_DECORATION_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }

    private static void SaveObservation(string name, object value)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHAPED_DECORATION_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string SelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var marked in OutermostReplacements(page.GetMarkedContents()))
        {
            var letters = marked.Letters.ToArray(); letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++)
                replacements[letters[index]] = index == 0 ? marked.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
    }

    private static IEnumerable<MarkedContentElement> OutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else foreach (var child in OutermostReplacements(element.Children)) yield return child;
    }
}
