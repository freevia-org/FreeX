using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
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
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RetainedCellDecorationPdfSaveTests
{
    private const double DipPerPoint = 4d / 3;
    private const string Nfd = "e\u0301gyp";
    private static readonly Color Ink = Paint.TextColor;
    private static readonly Color SecondInk = Color.Parse("#1670A0");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    // This is a source-shaping verdict, independent of whether Save transports an actual
    // scalar fallback faithfully. The model represents only single underline/strike here.
    [Theory]
    [InlineData("AV", true, true, false)]
    [InlineData("AV", true, false, true)]
    [InlineData("To", true, true, false)]
    [InlineData("To", true, false, true)]
    [InlineData(Nfd, false, true, false)]
    [InlineData(Nfd, false, false, true)]
    public Task DecoratedCellPainterMatchesIntactResolvedReference(string text, bool kerning, bool underline, bool strike) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(text, kerning, underline, strike, 1);
            using var view = Paint.Layout(fixture.Document);
            var actual = Record(context => view.Render(context), Ink);
            var reference = NativeReference(fixture, text, kerning, underline, strike);
            if (kerning)
            {
                var off = NativeReference(fixture, text, false, underline, strike);
                Math.Abs(reference.Runs.Sum(run => run.Glyphs.Sum(glyph => glyph.GlyphAdvance))
                    - off.Runs.Sum(run => run.Glyphs.Sum(glyph => glyph.GlyphAdvance)))
                    .Should().BeGreaterThan(0.001, "the exact source-font pair must demonstrate real enabled kerning first");
            }
            else
            {
                reference.Runs.Should().ContainSingle().Which.Glyphs.Select(glyph => glyph.GlyphCluster)
                    .Should().NotContain(1, "the NFD acute belongs to its authored first cluster");
            }
            var name = Label("source", text, underline, strike, 1);
            SaveRecording(name + "-actual.json", actual);
            SaveRecording(name + "-reference.json", reference);
            actual.Problems.Should().BeEmpty(); reference.Problems.Should().BeEmpty();
            actual.Text.Should().Be(text); reference.Text.Should().Be(text);
            AssertSource(fixture);
            Paint.AssertPhysicalEquivalent(Physical(actual), Physical(reference));
            var actualBaseline = actual.Runs.First().Baseline;
            var referenceBaseline = reference.Runs.First().Baseline;
            AssertStrokes(actual.Strokes.Select(line => Relative(line, actualBaseline)).ToArray(),
                reference.Strokes.Select(line => Relative(line, referenceBaseline)).ToArray(), 0.001);
        }, CancellationToken.None);

    // Do not require the desired painter here: recording all colored scalar or retained glyph
    // drawings allows a genuine transport result even while the source-shaping test is RED.
    [Theory]
    [InlineData("AV", true, true, false, 1d)]
    [InlineData("AV", true, false, true, 1d)]
    [InlineData("To", true, true, false, 1d)]
    [InlineData("To", true, false, true, 1d)]
    [InlineData(Nfd, false, true, false, 1d)]
    [InlineData(Nfd, false, false, true, 1d)]
    [InlineData(Nfd, false, true, false, 2d)]
    [InlineData(Nfd, false, false, true, 2d)]
    public Task PublicSavePreservesActualCellDecorationInk(string text, bool kerning, bool underline, bool strike, double spacing) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(text, kerning, underline, strike, spacing);
            using var view = Paint.Layout(fixture.Document);
            var before = Record(context => view.Render(context), Ink);
            before.Problems.Should().BeEmpty(); before.Text.Should().Be(text);
            before.Strokes.Should().NotBeEmpty("an authored decoration must actually be painted");
            var name = Label("transport", text, underline, strike, spacing);
            SaveRecording(name + "-painted.json", before);
            using var stream = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, stream).Backend.Should().Be(PdfExportBackend.Skia);
            var bytes = stream.ToArray(); SaveBytes(name + ".pdf", bytes);
            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(1);
            var saved = SavedStrokes(page, Ink).ToArray();
            SaveJson(name + "-paths.json", saved);
            var after = Record(context => view.Render(context), Ink);
            after.Problems.Should().BeEmpty(); after.Text.Should().Be(text);
            Physical(after).Should().Equal(Physical(before));
            after.Strokes.Should().Equal(before.Strokes);
            AssertSource(fixture);
            AssertSavedGlyphs(pdf, page, before, fixture.Document, name);
            var paper = Paper(before, fixture.Document);
            var expected = before.Strokes.Select(line => ToPdf(line, paper, fixture.Document.Page.HeightPt)).ToArray();
            SaveJson(name + "-ink-unions.json", new
            { paintedSegments = expected, savedSegments = saved, paintedInk = VisibleInkUnion(expected), savedInk = VisibleInkUnion(saved) });
            AssertStrokes(saved, expected, 0.02);
        }, CancellationToken.None);

    [Fact]
    public Task MixedWrappedCellOwnersKeepGlyphThenDecorationOrder() => Session.Dispatch(() =>
    {
        const string second = "A\u0301gyp";
        var fixture = Create(Nfd, false, true, false, 1);
        var paragraph = fixture.Paragraph;
        paragraph.Runs.Add(new Run(second, paragraph.Runs[0].Formatting with
        { FontSizePt = 24, Underline = false, Strikethrough = true, ColorHex = "#1670A0" }));
        var table = (Table)fixture.Document.Blocks[0];
        table.PreferredWidthPt = 60; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(60);
        fixture = Snapshot(fixture.Document, paragraph);
        using var view = Paint.Layout(fixture.Document);
        var before = Record(context => view.Render(context), Ink, SecondInk);
        before.Problems.Should().BeEmpty(); before.Text.Should().Be(Nfd + second);
        // Different font sizes can have different baselines even without wrapping. Use the
        // public cell caret's line-top geometry as the independent positive wrap control.
        var lineTops = new List<double>();
        foreach (var offset in StringInfo.ParseCombiningCharacters(fixture.Text).Append(fixture.Text.Length))
        {
            view.PlaceCaretInCell(0, 0, 0, 0, offset);
            view.CellCaretInfo.Should().Be((0, 0, 0, 0, offset));
            lineTops.Add(view.CaretTop);
        }
        lineTops.Distinct().Count().Should().BeGreaterThan(1,
            "the mixed-size owner control must actually wrap before testing per-line paint ownership");
        before.Strokes.Where(line => line.Ink == Ink).Should().NotBeEmpty();
        before.Strokes.Where(line => line.Ink == SecondInk).Should().NotBeEmpty();
        SaveRecording("mixed-wrapped-painted.json", before);
        var contentOrder = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).Select(operation => operation switch
        {
            PdfText text when IsInk(text.Color, Ink) => "text:" + Key(Ink) + ":" + text.Text,
            PdfText text when IsInk(text.Color, SecondInk) => "text:" + Key(SecondInk) + ":" + text.Text,
            Free.Shared.Pdf.PdfLine line when IsInk(line.Color, Ink) => "line:" + Key(Ink),
            Free.Shared.Pdf.PdfLine line when IsInk(line.Color, SecondInk) => "line:" + Key(SecondInk),
            _ => null,
        }).Where(operation => operation is not null).ToArray();
        // This is a structural owner-order control, not a claim that different segmentation
        // alone changes visible ink. Keep its verdict separate from the final PDF ink audit.
        SaveJson("mixed-wrapped-order.json", new
        { painted = before.Order, content = contentOrder, qualification = "Structural sequencing only; cardinality/segmentation alone does not establish visible ink loss." });
        using var stream = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, stream).Backend.Should().Be(PdfExportBackend.Skia);
        SaveBytes("mixed-wrapped.pdf", stream.ToArray());
        using var pdf = PdfDocument.Open(stream.ToArray());
        var page = pdf.GetPage(1);
        AssertSource(fixture);
        AssertSavedGlyphs(pdf, page, before, fixture.Document, "mixed-wrapped");
        var paper = Paper(before, fixture.Document);
        foreach (var color in new[] { Ink, SecondInk })
            AssertStrokes(SavedStrokes(page, color).ToArray(),
                before.Strokes.Where(line => line.Ink == color).Select(line => ToPdf(line, paper, fixture.Document.Page.HeightPt)).ToArray(), 0.02);
        contentOrder.Should().Equal(before.Order,
            "this separate structural control preserves owner sequencing, not a pixel-loss inference from segment counts");
    }, CancellationToken.None);

    [Fact]
    public Task LeftGutterKeepsSavedCellGlyphsAndNativePensAtTheSamePageLocalOrigin() => Session.Dispatch(() =>
    {
        const double gutterPt = 18;
        var zero = Create("AV", true, true, false, 1);
        zero.Document.Page.GutterPt.Should().Be(0);
        var authored = Create("AV", true, true, false, 1);
        authored.Document.Page.GutterPt = gutterPt;
        authored.Document.Page.GutterAtTop = false;
        authored.Document.Page.MirrorMargins = false;
        var document = DocumentEmbeddedFontTests.Reopen(authored.Document);
        var paragraph = ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs.Single();
        var gutter = Snapshot(document, paragraph);
        document.Page.GutterPt.Should().Be(gutterPt);
        document.Page.GutterAtTop.Should().BeFalse(); document.Page.MirrorMargins.Should().BeFalse();
        using var zeroView = Paint.Layout(zero.Document);
        using var gutterView = Paint.Layout(document);
        var zeroPaint = Record(context => zeroView.Render(context), Ink);
        var gutterPaint = Record(context => gutterView.Render(context), Ink);
        SaveRecording("gutter-zero-native.json", zeroPaint);
        SaveRecording("gutter-18-native.json", gutterPaint);
        zeroPaint.Problems.Should().BeEmpty(); gutterPaint.Problems.Should().BeEmpty();
        zeroPaint.Text.Should().Be("AV"); gutterPaint.Text.Should().Be("AV");
        var zeroPaper = Paper(zeroPaint, zero.Document); var gutterPaper = Paper(gutterPaint, document);
        var zeroGlyphs = Physical(zeroPaint); var gutterGlyphs = Physical(gutterPaint);
        var fontHash = DocumentEmbeddedFontTests.Hash(gutter.FontBytes);
        zeroGlyphs.Concat(gutterGlyphs).Should().OnlyContain(glyph => glyph.FontSHA256 == fontHash);
        Paint.AssertPhysicalEquivalent(gutterGlyphs, zeroGlyphs);
        (gutterGlyphs[0].XDip - gutterPaper.Left - (zeroGlyphs[0].XDip - zeroPaper.Left))
            .Should().BeApproximately(gutterPt * DipPerPoint, 0.001,
                "the native cell must actually move by the authored left gutter before checking export");
        var zeroInk = VisibleInkUnion(zeroPaint.Strokes); var gutterInk = VisibleInkUnion(gutterPaint.Strokes);
        zeroInk.Should().NotBeEmpty(); gutterInk.Should().HaveCount(zeroInk.Length);
        for (var index = 0; index < zeroInk.Length; index++)
            (gutterInk[index].Left - gutterPaper.Left - (zeroInk[index].Left - zeroPaper.Left))
                .Should().BeApproximately(gutterPt * DipPerPoint, 0.001);
        AssertStrokes(gutterPaint.Strokes.Select(line => Relative(line, gutterPaint.Runs[0].Baseline)).ToArray(),
            zeroPaint.Strokes.Select(line => Relative(line, zeroPaint.Runs[0].Baseline)).ToArray(), 0.001);
        using var stream = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(gutterView, stream).Backend.Should().Be(PdfExportBackend.Skia);
        SaveBytes("gutter-18.pdf", stream.ToArray());
        using var pdf = PdfDocument.Open(stream.ToArray());
        var page = pdf.GetPage(1);
        AssertSavedGlyphs(pdf, page, gutterPaint, document, "gutter-18");
        var savedInk = SavedStrokes(page, Ink).ToArray();
        var expectedInk = gutterPaint.Strokes.Select(line => ToPdf(line, gutterPaper, document.Page.HeightPt)).ToArray();
        SaveJson("gutter-18-ink-unions.json", new
        { paintedSegments = expectedInk, savedSegments = savedInk, paintedInk = VisibleInkUnion(expectedInk), savedInk = VisibleInkUnion(savedInk) });
        AssertStrokes(savedInk, expectedInk, 0.02);
        AssertSource(zero); AssertSource(gutter);
        document.Page.GutterPt.Should().Be(gutterPt);
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Paragraph, Run[] Runs,
        RunFormatting[] RunFormats, ParagraphFormatting ParagraphFormat, string Text, byte[] FontBytes);

    private static Fixture Create(string text, bool kerning, bool underline, bool strike, double spacing)
    {
        CheckInkUnionOracle();
        var (source, paragraph) = Paint.Document(text, wordDefaultOff: true);
        paragraph.Formatting = paragraph.Formatting with
        {
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
            LineRule = LineSpacingRule.Multiple, LineSpacing = spacing, LineSpacingIsSet = true,
        };
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with
        { KerningMinSizePt = kerning ? 1d : null, Underline = underline, Strikethrough = strike, NoProof = true };
        var document = DocumentEmbeddedFontTests.Reopen(source);
        var accepted = ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs.Single();
        var resolved = DocumentRunFormattingResolver.Resolve(document, accepted, accepted.Runs.Single());
        if (kerning) resolved.KerningMinSizePt.Should().Be(1d);
        else resolved.KerningMinSizePt.Should().BeNull("this control authors omitted-through-cascade kerning, not XML kern=0");
        resolved.Ligatures.Should().Be(LigatureMode.NoneExplicit);
        resolved.Underline.Should().Be(underline); resolved.Strikethrough.Should().Be(strike);
        accepted.Formatting.LineSpacing.Should().Be(spacing);
        return Snapshot(document, accepted);
    }

    private static Fixture Snapshot(TextDocument document, Paragraph paragraph) =>
        new(document, paragraph, paragraph.Runs.ToArray(), paragraph.Runs.Select(run => run.Formatting).ToArray(),
            paragraph.Formatting, paragraph.PlainText, DocumentEmbeddedFontTests.FontBytes(document, false).ToArray());

    private static void AssertSource(Fixture fixture)
    {
        fixture.Paragraph.Runs.Should().Equal(fixture.Runs);
        for (var index = 0; index < fixture.Runs.Length; index++)
            fixture.Runs[index].Formatting.Should().BeSameAs(fixture.RunFormats[index]);
        fixture.Paragraph.Formatting.Should().BeSameAs(fixture.ParagraphFormat);
        fixture.Paragraph.PlainText.Should().Be(fixture.Text);
        DocumentEmbeddedFontTests.FontBytes(fixture.Document, false).Should().Equal(fixture.FontBytes);
    }

    private static Recording NativeReference(Fixture fixture, string text, bool kerning, bool underline, bool strike)
    {
        // This is the existing bundled asset route, not a font registration or a PDF carrier
        // key. Verify its actual bytes equal the authored embedded stream before using it.
        var typeface = new Typeface(new FontFamily("avares://FreeW/Assets/Fonts/Carlito#Carlito"));
        FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphFace).Should().BeTrue();
        DocumentEmbeddedFontTests.FontHash(glyphFace!).Should().Be(DocumentEmbeddedFontTests.Hash(fixture.FontBytes));
        var decorations = new TextDecorationCollection();
        if (underline) foreach (var item in TextDecorations.Underline) decorations.Add(item);
        if (strike) foreach (var item in TextDecorations.Strikethrough) decorations.Add(item);
        var features = new FontFeatureCollection(new[]
        {
            Feature("kern", kerning ? 1 : 0), Feature("liga", 0), Feature("clig", 0),
            Feature("hlig", 0), Feature("dlig", 0), Feature("calt", 0),
        });
        var properties = new GenericTextRunProperties(typeface, 16, textDecorations: decorations,
            foregroundBrush: new SolidColorBrush(Ink), cultureInfo: CultureInfo.CurrentCulture, fontFeatures: features);
        using var cache = new TextRunCache();
        using var layout = new TextLayout(new ReferenceSource(text, properties),
            new GenericTextParagraphProperties(properties, textWrapping: TextWrapping.NoWrap), textRunCache: cache);
        return Record(context => layout.Draw(context, new Point()), Ink);
        static FontFeature Feature(string tag, int value) => new() { Tag = tag, Value = value, Start = 0, End = -1 };
    }

    private sealed class ReferenceSource(string text, TextRunProperties properties) : ITextSource
    {
        public TextRun? GetTextRun(int textSourceIndex) => textSourceIndex >= text.Length ? null
            : new TextCharacters(text.AsMemory(textSourceIndex), properties);
    }

    private sealed record Stroke(double Left, double Right, double Y, double Thickness, string Cap, Color Ink);
    private sealed record RunInk(Paint.PaintedRun Run, Color Ink);
    private sealed record Recording(RunInk[] ColoredRuns, Stroke[] Strokes, Rect[] Paper, string[] Order, string[] Problems)
    {
        public Paint.PaintedRun[] Runs => ColoredRuns.Select(run => run.Run).ToArray();
        public string Text => string.Concat(Runs.Select(run => run.Text));
    }

    private static Recording Record(Action<DrawingContext> draw, params Color[] inks)
    {
        var captured = new Dictionary<GlyphRunDrawing, RunInk>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        // Transient FormattedText drawings can release pooled glyph storage during Render.
        // Snapshot at the public property event, then read only those copies in the tree walk.
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush || !inks.Contains(brush.Color)) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy);
                captured[node] = new(new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                    glyph.FontRenderingEmSize, glyph.BaselineOrigin, copy.ToArray(), glyph.GlyphTypeface), brush.Color);
            }
        }))
        {
            using var context = drawing.Open(); draw(context);
        }
        var runs = new List<RunInk>(); var strokes = new List<Stroke>(); var papers = new List<Rect>();
        var order = new List<string>(); var problems = new List<string>();
        Visit(drawing, Matrix.Identity);
        return new(runs.ToArray(), strokes.ToArray(), papers.ToArray(), order.ToArray(), problems.ToArray());

        void Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
            {
                if (child is DrawingGroup nested) Visit(nested, transform);
                else if (child is GlyphRunDrawing glyph && captured.TryGetValue(glyph, out var frozen))
                {
                    CheckTransform();
                    runs.Add(frozen with { Run = frozen.Run with { Baseline = frozen.Run.Baseline.Transform(transform) } });
                    order.Add("text:" + Key(frozen.Ink) + ":" + frozen.Run.Text);
                }
                else if (child is GeometryDrawing { Geometry: { } geometry } shape)
                {
                    if (shape.Brush is ISolidColorBrush { Color: var fill } && fill == Colors.White)
                        papers.Add(geometry.Bounds.TransformToAABB(transform));
                    if (shape.Brush is not null || shape.Pen is not { Brush: ISolidColorBrush penInk } pen || !inks.Contains(penInk.Color)) continue;
                    CheckTransform();
                    var bounds = geometry.Bounds;
                    if (!double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y)
                        || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height)
                        || bounds.Height != 0 || bounds.Width < 0
                        || !double.IsFinite(pen.Thickness) || pen.Thickness <= 0 || pen.LineCap != PenLineCap.Flat
                        || (pen.DashStyle?.Dashes?.Count ?? 0) != 0 || pen.DashStyle is { Offset: not 0 }
                        || penInk.Opacity != 1 || penInk.Color.A != 255
                        || geometry.Transform is { } geometryTransform && !IsTranslation(geometryTransform.Value))
                        problems.Add("Unexpected painted pen geometry, dash or opacity.");
                    // A valid exactly zero-width flat stroke paints no ink. Keep the original
                    // segment in evidence; VisibleInkUnion omits it only after validation.
                    var left = geometry.Bounds.TopLeft.Transform(transform);
                    var right = geometry.Bounds.TopRight.Transform(transform);
                    strokes.Add(new(left.X, right.X, left.Y, pen.Thickness, pen.LineCap switch
                    { PenLineCap.Flat => "butt", PenLineCap.Round => "round", PenLineCap.Square => "square", _ => throw new InvalidOperationException() }, penInk.Color));
                    order.Add("line:" + Key(penInk.Color));
                }
            }
            void CheckTransform()
            {
                if (!IsTranslation(transform))
                    problems.Add("Fixture ink has a nontranslation transform.");
            }
        }
    }

    private static Paint.PhysicalGlyph[] Physical(Recording recording) =>
        Paint.PhysicalGlyphs(new(recording.Runs, null));

    private static Rect Paper(Recording recording, TextDocument document) => recording.Paper.Should().ContainSingle(rect =>
        Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < 0.001
        && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;

    private static Stroke Relative(Stroke stroke, Point origin) => stroke with
    { Left = stroke.Left - origin.X, Right = stroke.Right - origin.X, Y = stroke.Y - origin.Y };

    private static Stroke ToPdf(Stroke stroke, Rect paper, double heightPt) => stroke with
    { Left = (stroke.Left - paper.Left) / DipPerPoint, Right = (stroke.Right - paper.Left) / DipPerPoint,
        Y = heightPt - (stroke.Y - paper.Top) / DipPerPoint, Thickness = stroke.Thickness / DipPerPoint };

    private static void AssertStrokes(Stroke[] actual, Stroke[] expected, double tolerance)
    {
        actual = VisibleInkUnion(actual);
        expected = VisibleInkUnion(expected);
        actual.Should().HaveCount(expected.Length);
        expected.Should().NotBeEmpty();
        foreach (var (a, e) in actual.Zip(expected))
        {
            a.Left.Should().BeApproximately(e.Left, tolerance); a.Right.Should().BeApproximately(e.Right, tolerance);
            a.Y.Should().BeApproximately(e.Y, tolerance); a.Thickness.Should().BeApproximately(e.Thickness, tolerance);
            a.Cap.Should().Be(e.Cap); a.Ink.Should().Be(e.Ink);
        }
    }

    private static Stroke[] VisibleInkUnion(IEnumerable<Stroke> segments)
    {
        var source = segments.ToArray();
        foreach (var line in source)
            if (!double.IsFinite(line.Left) || !double.IsFinite(line.Right) || !double.IsFinite(line.Y)
                || !double.IsFinite(line.Thickness) || line.Thickness <= 0 || line.Right < line.Left
                || line.Ink.A != 255 || line.Cap != "butt")
                throw new InvalidDataException("Visible-ink comparison requires validated opaque horizontal flat strokes.");
        var result = new List<Stroke>();
        foreach (var group in source.Where(line => line.Right > line.Left)
            .GroupBy(line => (line.Ink, line.Y, line.Thickness, line.Cap))
            .OrderBy(group => Key(group.Key.Ink), StringComparer.Ordinal).ThenBy(group => group.Key.Y)
            .ThenBy(group => group.Key.Thickness).ThenBy(group => group.Key.Cap, StringComparer.Ordinal))
        {
            Stroke? current = null;
            foreach (var line in group.OrderBy(line => line.Left).ThenBy(line => line.Right))
            {
                // Deliberately use zero gap tolerance: even a tiny positive skip-ink gap is
                // retained. Round-trip precision is allowed only by the final coordinate
                // comparison, never by bridging separated intervals or nearby parallel lines.
                if (current is { } previous && line.Left <= previous.Right)
                    current = previous with { Right = Math.Max(previous.Right, line.Right) };
                else
                {
                    if (current is not null) result.Add(current);
                    current = line;
                }
            }
            if (current is not null) result.Add(current);
        }
        return result.ToArray();
    }

    private static bool IsTranslation(Matrix transform) => transform.M11 == 1 && transform.M22 == 1
        && transform.M12 == 0 && transform.M21 == 0 && transform.M13 == 0 && transform.M23 == 0 && transform.M33 == 1
        && double.IsFinite(transform.M31) && double.IsFinite(transform.M32);

    private static void CheckInkUnionOracle()
    {
        var first = new Stroke(0, 1, 0, 1, "butt", Ink);
        var contiguous = first with { Left = 1, Right = 2 };
        var noOp = first with { Left = 3, Right = 3 };
        VisibleInkUnion([first, contiguous, noOp]).Should().ContainSingle().Which
            .Should().Be(first with { Right = 2 });
        VisibleInkUnion([first, contiguous with { Left = 1.0000001 }]).Should().HaveCount(2,
            "even a positive gap far below the final PDF coordinate tolerance remains real ink separation");
        VisibleInkUnion([first, contiguous with { Y = 0.0000001 }]).Should().HaveCount(2,
            "nearby parallel strokes are not collinear");
        VisibleInkUnion([first, contiguous with { Thickness = 1.0000001 }]).Should().HaveCount(2,
            "different pen thicknesses cannot be combined");
    }

    private static IEnumerable<Stroke> SavedStrokes(Page page, Color ink)
    {
        foreach (var path in page.ExperimentalAccess.Paths.Where(path => path.IsStroked && IsInk(path.StrokeColor, ink)))
        {
            path.IsFilled.Should().BeFalse(); (path.LineDashPattern?.Array.Count ?? 0).Should().Be(0);
            foreach (var command in path.SelectMany(subpath => subpath.Commands))
            {
                if (command is PdfSubpath.Move) continue;
                var line = command.Should().BeOfType<PdfSubpath.Line>().Which;
                line.From.Y.Should().BeApproximately(line.To.Y, 0.001);
                yield return new(Math.Min(line.From.X, line.To.X), Math.Max(line.From.X, line.To.X), line.From.Y,
                    (double)path.LineWidth, path.LineCapStyle switch
                    { LineCapStyle.Butt => "butt", LineCapStyle.Round => "round", LineCapStyle.ProjectingSquare => "square", _ => throw new InvalidOperationException() }, ink);
            }
        }
    }

    private static void AssertSavedGlyphs(PdfDocument pdf, Page page, Recording painted, TextDocument document, string name)
    {
        pdf.NumberOfPages.Should().Be(1);
        SelectableText(page).Should().Be(painted.Text);
        var actual = Physical(painted);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        var outlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!);
            using var face = SKTypeface.FromData(data); using var font = new SKFont(face, 16);
            using var outline = font.GetGlyphPath(item.Gid);
            outline.Should().NotBeNull();
            return DocumentEmbeddedFontTests.Hash(Encoding.UTF8.GetBytes(outline!.ToSvgPathData()));
        }).ToArray();
        SaveJson(name + "-glyphs.json", new
        {
            actual, encoded = encoded.Select(item => new
            { item.Font.BaseFont, item.Gid, programSHA256 = DocumentEmbeddedFontTests.Hash(item.Font.EmbeddedTrueTypeProgram!) }), outlines,
            letters = page.Letters.Select(letter => new { letter.Value, letter.FontName, letter.StartBaseLine.X, letter.StartBaseLine.Y }),
        });
        outlines.Should().Equal(actual.Select(glyph => glyph.OutlineSHA256));
        // PdfPig may merge a combining sequence: Letters are a first-baseline control only,
        // never the physical glyph count or a claim about hidden secondary glyph origins.
        var first = page.Letters.First(); var paper = Paper(painted, document);
        first.StartBaseLine.X.Should().BeApproximately((actual[0].XDip - paper.Left) / DipPerPoint, 0.02);
        first.StartBaseLine.Y.Should().BeApproximately(document.Page.HeightPt - (actual[0].YDip - paper.Top) / DipPerPoint, 0.02);
    }

    private static string SelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var element in Outermost(page.GetMarkedContents()))
        {
            var letters = element.Letters.ToArray(); letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++) replacements[letters[index]] = index == 0 ? element.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
        static IEnumerable<MarkedContentElement> Outermost(IEnumerable<MarkedContentElement> elements)
        {
            foreach (var element in elements)
                if (element.ActualText is not null) yield return element;
                else foreach (var child in Outermost(element.Children)) yield return child;
        }
    }

    private static string Key(Color color) => $"{color.R:X2}{color.G:X2}{color.B:X2}";
    private static bool IsInk(PdfColor color, Color ink) => color == new PdfColor(ink.R, ink.G, ink.B);
    private static bool IsInk(IColor? color, Color ink)
    {
        if (color is null) return false;
        var (r, g, b) = color.ToRGBValues();
        return Math.Abs(r - ink.R / 255d) < 0.002 && Math.Abs(g - ink.G / 255d) < 0.002 && Math.Abs(b - ink.B / 255d) < 0.002;
    }
    private static string Label(string verdict, string text, bool underline, bool strike, double spacing) =>
        $"{verdict}-{Convert.ToHexStringLower(Encoding.UTF8.GetBytes(text))}-{(underline ? "underline" : strike ? "strike" : "none")}-multiple{spacing:0}";
    private static void SaveRecording(string name, Recording value) => SaveJson(name, new
    {
        value.Text, value.Strokes, value.Paper, value.Order, value.Problems,
        visibleInk = value.Problems.Length == 0 ? VisibleInkUnion(value.Strokes) : null,
        glyphs = value.ColoredRuns.Select(item => new
        { item.Run.Text, Ink = Key(item.Ink), item.Run.Baseline, item.Run.EmSizeDip,
            fontSHA256 = DocumentEmbeddedFontTests.Hash(item.Run.FontBytes), item.Run.Glyphs }),
    });
    private static void SaveJson(string name, object value) => SaveBytes(name,
        JsonSerializer.SerializeToUtf8Bytes(value, new JsonSerializerOptions { WriteIndented = true }));
    private static void SaveBytes(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_CELL_DECORATION_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
}
