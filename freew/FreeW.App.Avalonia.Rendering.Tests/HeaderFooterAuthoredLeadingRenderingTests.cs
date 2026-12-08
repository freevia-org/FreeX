using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterAuthoredLeadingRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const double DipPerPoint = 4d / 3;
    private static readonly Color HeaderColor = Color.FromRgb(96, 48, 112);
    private static readonly Color BodyColor = Color.FromRgb(40, 100, 72);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualHeaderLeadingChangesPaintAndBodyCapacityWithoutAnyKeep(bool projectedCase) =>
        Session.Dispatch(() =>
        {
            // Ordinary direct leading and case-projected style-inherited leading are independent
            // of KeepWithNext. No paginator estimate or private header status is an oracle.
            using var shortSingle = new Fixture(20, false, projectedCase);
            using var tallSingle = new Fixture(60, false, projectedCase);
            using var shortMulti = new Fixture(20, true, projectedCase);
            using var tallMulti = new Fixture(60, true, projectedCase);
            try
            {
                var shortPaint = Paint(shortSingle); var tallPaint = Paint(tallSingle);
                shortPaint.HeaderBaselines.Should().ContainSingle(); tallPaint.HeaderBaselines.Should().ContainSingle();
                shortPaint.HeaderNaturalHeight.Should().BeGreaterThan(0);
                tallPaint.HeaderNaturalHeight.Should().BeApproximately(shortPaint.HeaderNaturalHeight, .001);
                (20 * DipPerPoint).Should().BeGreaterThan(Math.Max(shortPaint.HeaderNaturalHeight, tallPaint.HeaderNaturalHeight),
                    "BOTH authored line heights exceed the actual selected font's natural line spacing");
                // ECMA w:line exact/atLeast centers text when the line box is larger than text:
                // https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.spacingbetweenlines.line
                (tallPaint.HeaderBaselines[0] - shortPaint.HeaderBaselines[0]).Should().BeApproximately(20 * DipPerPoint, .05,
                    "the40pt larger line box contributes20pt above the same natural text");
                (tallPaint.BodyBaseline - shortPaint.BodyBaseline).Should().BeApproximately(40 * DipPerPoint, .05,
                    "10pt header distance plus 20/60pt advance ends at30/70pt; BODY must move40pt");
                var shortLines = Paint(shortMulti); var tallLines = Paint(tallMulti);
                shortLines.HeaderBaselines.Should().HaveCount(2); tallLines.HeaderBaselines.Should().HaveCount(2);
                (shortLines.HeaderBaselines[1] - shortLines.HeaderBaselines[0]).Should().BeApproximately(20 * DipPerPoint, .05);
                (tallLines.HeaderBaselines[1] - tallLines.HeaderBaselines[0]).Should().BeApproximately(60 * DipPerPoint, .05);
                (tallLines.BodyBaseline - shortLines.BodyBaseline).Should().BeApproximately(80 * DipPerPoint, .05,
                    "two authored advances extend the header flow by80pt");

                // Public PDF must retain the SAME actual line positions; it is not the expected
                // source for the native assertions above.
                CheckPdf(shortSingle, shortPaint); CheckPdf(tallSingle, tallPaint);
                CheckPdf(shortMulti, shortLines); CheckPdf(tallMulti, tallLines);
            }
            finally
            {
                shortSingle.AssertSource(); tallSingle.AssertSource(); shortMulti.AssertSource(); tallMulti.AssertSource();
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TooSmallExactRetainsTheNaturalBandUntilClippingIsSupported(bool projectedCase) =>
        Session.Dispatch(() =>
        {
            using var natural = new Fixture(null, false, projectedCase);
            using var small = new Fixture(1, false, projectedCase);
            try
            {
                var naturalFormatting = natural.EffectiveHeaderFormatting;
                var smallFormatting = small.EffectiveHeaderFormatting;
                (smallFormatting with
                {
                    LineRule = naturalFormatting.LineRule, LineHeightPt = naturalFormatting.LineHeightPt,
                    LineSpacing = naturalFormatting.LineSpacing, LineSpacingIsSet = naturalFormatting.LineSpacingIsSet,
                    InheritedLineSpacing = naturalFormatting.InheritedLineSpacing,
                }).Should().BeEquivalentTo(naturalFormatting, "every non-line value of these independent fixtures must be identical");
                var ordinary = Paint(natural); var refusedSmallBand = Paint(small);
                (1 * DipPerPoint).Should().BeLessThan(refusedSmallBand.HeaderNaturalHeight);
                refusedSmallBand.HeaderBaselines.Should().Equal(ordinary.HeaderBaselines);
                refusedSmallBand.BodyBaseline.Should().BeApproximately(ordinary.BodyBaseline, .05,
                    "this conservative compatibility fallback must not reserve a clipped1pt band while painting natural text outside it");
                CheckPdf(natural, ordinary); CheckPdf(small, refusedSmallBand);
            }
            finally { natural.AssertSource(); small.AssertSource(); }
        }, CancellationToken.None);

    private static ParagraphFormatting Leading(double points) => ParagraphFormatting.Default with
    {
        LineRule = LineSpacingRule.Exact, LineHeightPt = points, LineSpacingIsSet = true,
        SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
        KeepWithNext = false, KeepWithNextIsSet = true, KeepLinesTogether = false, KeepLinesTogetherIsSet = true,
        WidowControl = false, WidowControlIsSet = true,
    };

    private static ParagraphFormatting WithoutLeading() => Leading(20) with
    {
        LineRule = ParagraphFormatting.Default.LineRule, LineHeightPt = ParagraphFormatting.Default.LineHeightPt,
        LineSpacing = ParagraphFormatting.Default.LineSpacing, LineSpacingIsSet = false,
    };

    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document;
        internal readonly DocumentView View;
        internal readonly string HeaderText;
        private readonly OpenDocumentEditingSession _owner;
        private readonly DocumentCommittedStateSnapshot _state;
        private readonly string _source;
        private readonly HeaderFooter _header;
        private readonly Paragraph _headerParagraph;
        private readonly Paragraph _body;
        private readonly ModelRun _headerRun;
        private readonly ModelRun _bodyRun;
        private readonly List<DocumentCommittedTransition> _receipts = [];
        private readonly IDisposable _observer;
        private int _changed;
        internal ParagraphFormatting EffectiveHeaderFormatting => ParagraphStyleCascade.Resolve(Document, _headerParagraph);
        internal Fixture(double? points, bool multiline, bool projectedCase)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            Document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
            Document.Page.WidthPt = 612; Document.Page.HeightPt = 300;
            Document.Page.MarginTopPt = Document.Page.MarginBottomPt = 30;
            Document.Page.MarginLeftPt = Document.Page.MarginRightPt = 72; Document.Page.HeaderDistancePt = 10;
            HeaderText = multiline ? "HEADER_ONE\nHEADER_TWO" : "HEADER_ONE";
            _headerParagraph = new Paragraph { Formatting = points is { } authored ? Leading(authored) : WithoutLeading() };
            if (projectedCase)
            {
                Document.Styles.Add("HeaderLeading", new DocumentStyle
                    { Id = "HeaderLeading", Name = "Header leading", Paragraph = points is { } inherited ? Leading(inherited) : WithoutLeading() });
                _headerParagraph.StyleId = "HeaderLeading";
                _headerParagraph.Formatting = WithoutLeading();
                _headerParagraph.Formatting.LineSpacingIsSet.Should().BeFalse();
            }
            var effective = ParagraphStyleCascade.Resolve(Document, _headerParagraph);
            if (points is { } expected)
            {
                effective.LineSpacingIsSet.Should().BeTrue(); effective.LineRule.Should().Be(LineSpacingRule.Exact);
                effective.LineHeightPt.Should().Be(expected);
            }
            else effective.LineSpacingIsSet.Should().BeFalse();
            effective.KeepWithNext.Should().BeFalse();
            _headerRun = new ModelRun(projectedCase ? HeaderText.ToLowerInvariant() : HeaderText,
                DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#603070", AllCaps = projectedCase, LanguageTag = projectedCase ? "en-US" : null });
            _headerParagraph.Runs.Add(_headerRun);
            _headerRun.Formatting.AllCaps.Should().Be(projectedCase);
            var effectiveRun = RunStyleCascade.Resolve(Document, _headerParagraph, _headerRun);
            effectiveRun.AllCaps.Should().Be(projectedCase);
            if (projectedCase) effectiveRun.LanguageTag.Should().Be("en-US",
                "the measured case projection supports explicit English/Turkish; null language intentionally falls back");
            _header = HeaderFooter.FromOrderedBlocks([_headerParagraph]); Document.Header = _header;
            _body = new Paragraph { Formatting = Leading(20) };
            _bodyRun = new ModelRun("BODY_TEXT", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#286448" });
            _body.Runs.Add(_bodyRun); Document.Blocks.Add(_body);
            HeaderFooter.ValidateOrderedDocumentOwnership(Document);
            _source = Snapshot(Document); _owner = new OpenDocumentEditingSession(Document); _state = _owner.GetCommittedState();
            _owner.Changed += Changed; _observer = _owner.ObserveCommittedTransitions(_receipts.Add, fault => throw fault.Exception);
            View = new DocumentView { ViewMode = DocumentViewMode.PrintLayout }; View.AttachDocument(_owner);
            View.Measure(new Size(900, 2000)); View.Arrange(new Rect(0, 0, 900, 2000));
        }
        private void Changed() => _changed++;
        internal void AssertSource()
        {
            Snapshot(Document).Should().Be(_source); Document.Header.Should().BeSameAs(_header);
            _header.OrderedBlocks.Should().ContainSingle().Which.Should().BeSameAs(_headerParagraph);
            _headerParagraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(_headerRun);
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(_body);
            _body.Runs.Should().ContainSingle().Which.Should().BeSameAs(_bodyRun);
            _owner.GetCommittedState().Should().Be(_state); _changed.Should().Be(0); _receipts.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }
        public void Dispose() { _observer.Dispose(); _owner.Changed -= Changed; View.Dispose(); _owner.Dispose(); }
    }

    private sealed record Glyph(string Text, Point Baseline, Color Color, string FontHash, double NaturalHeight);
    private sealed record Painted(Rect Paper, double[] HeaderBaselines, double BodyBaseline, double HeaderNaturalHeight);
    private static Painted Paint(Fixture fixture)
    {
        var glyphs = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance); var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } run || node.Foreground is not ISolidColorBrush brush
                || brush.Color != HeaderColor && brush.Color != BodyColor) return;
            run.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) glyphs[node] = new(run.Characters.Span.ToString(), run.BaselineOrigin, brush.Color,
                Convert.ToHexStringLower(SHA256.HashData(stream!)), run.GlyphTypeface.Metrics.LineSpacing
                    * run.FontRenderingEmSize / run.GlyphTypeface.Metrics.DesignEmHeight);
        }))
        { using var context = drawing.Open(); fixture.View.Render(context); }
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var paper = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush brush, Geometry: not null } && brush.Color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Should().ContainSingle(rect => Math.Abs(rect.Width - 612 * DipPerPoint) < .02
                && Math.Abs(rect.Height - 300 * DipPerPoint) < .02).Which;
        fixture.View.PageCount.Should().Be(1);
        var actual = nodes.Where(node => node.Drawing is GlyphRunDrawing glyph && glyphs.ContainsKey(glyph))
            .Select(node => glyphs[(GlyphRunDrawing)node.Drawing] with
                { Baseline = glyphs[(GlyphRunDrawing)node.Drawing].Baseline.Transform(node.Transform) }).ToArray();
        actual.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontHash ==
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(fixture.Document, false)));
        var header = actual.Where(glyph => glyph.Color == HeaderColor).ToArray();
        var body = actual.Where(glyph => glyph.Color == BodyColor).ToArray();
        string.Concat(header.Select(glyph => glyph.Text)).Should().Be(fixture.HeaderText.Replace("\n", ""));
        string.Concat(body.Select(glyph => glyph.Text)).Should().Be("BODY_TEXT");
        var headerBaselines = header.Select(glyph => glyph.Baseline.Y - paper.Top).DistinctBy(y => Math.Round(y, 3)).Order().ToArray();
        var bodyBaseline = body.Select(glyph => glyph.Baseline.Y - paper.Top)
            .DistinctBy(y => Math.Round(y, 3)).Should().ContainSingle().Which;
        return new(paper, headerBaselines, bodyBaseline, header.Max(glyph => glyph.NaturalHeight));
    }
    private static void CheckPdf(Fixture fixture, Painted paint)
    {
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(fixture.View, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
        var letters = pdf.GetPage(1).Letters.ToArray();
        var text = string.Concat(letters.Select(letter => letter.Value));
        foreach (var (token, baseline) in fixture.HeaderText.Split('\n').Zip(paint.HeaderBaselines)
            .Append(("BODY_TEXT", paint.BodyBaseline)))
        {
            var index = text.IndexOf(token, StringComparison.Ordinal); index.Should().BeGreaterThanOrEqualTo(0);
            letters[index].StartBaseLine.Y.Should().BeApproximately(300 - baseline / DipPerPoint, .05);
        }
    }
    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.Blocks, document.FinalSectionHeadersFooters, document.Styles, document.DefaultRun,
            document.DefaultParagraph, document.Page, document.Properties, document.TrackRevisions },
        new JsonSerializerOptions { IncludeFields = true });
}
