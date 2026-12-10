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
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OrderedHeaderFooterParagraphSpacingTests
{
    private const double Dip = 4d / 3;
    private static readonly Color StoryColor = Color.Parse("#603070");
    private static readonly Color BodyColor = Color.Parse("#286448");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, "ordinary", 12d)]
    [InlineData(true, "ordinary", 12d)]
    [InlineData(false, "previous", 2d)]
    [InlineData(true, "previous", 2d)]
    [InlineData(false, "both", 0d)]
    [InlineData(true, "both", 0d)]
    [InlineData(false, "legacy-zero", 0d)]
    public Task TwoPhysicalParagraphsShareTheWordBoundaryGapWithoutChangingTheirSource(bool footer, string mode, double gap) =>
        Session.Dispatch(() =>
        {
            using var fixture = new Fixture(footer, mode);
            using var zero = new Fixture(footer, "zero");
            fixture.AssertDocx(); zero.AssertDocx();
            var actual = Capture(fixture); var reference = Capture(zero);
            (actual.Baselines[1] - actual.Baselines[0]).Should().BeApproximately((20 + gap) * Dip, .05,
                "two actual paragraphs own one maximum/contextual boundary, not the sum of both requests");
            (reference.Baselines[1] - reference.Baselines[0]).Should().BeApproximately(20 * Dip, .05);
            if (footer)
            {
                actual.Baselines[1].Should().BeApproximately(reference.Baselines[1], .05,
                    "the last footer line retains its bottom anchor while the earlier line moves");
                actual.Baselines[0].Should().BeApproximately(reference.Baselines[0] - gap * Dip, .05);
                actual.BodyBaseline.Should().BeApproximately(reference.BodyBaseline, .05);
            }
            else (actual.BodyBaseline - reference.BodyBaseline).Should().BeApproximately(gap * Dip, .05,
                "header measurement and actual paint must reserve the same boundary gap above BODY");
            CheckPdf(fixture, actual); CheckPdf(zero, reference);
            fixture.AssertSource(); zero.AssertSource();
        }, CancellationToken.None);

    private sealed class Fixture : IDisposable
    {
        internal readonly TextDocument Document;
        internal readonly DocumentView View;
        internal readonly bool Footer;
        private readonly HeaderFooter _story;
        private readonly Paragraph[] _paragraphs;
        private readonly Run[] _runs;
        private readonly string _source;
        private readonly OpenDocumentEditingSession _owner;
        private readonly DocumentCommittedStateSnapshot _state;
        private readonly List<DocumentCommittedTransition> _receipts = [];
        private readonly IDisposable _observer;
        private int _changed;

        internal Fixture(bool footer, string mode)
        {
            Footer = footer;
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            Document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
            Document.Page.MarginTopPt = Document.Page.MarginBottomPt = 30;
            Document.Page.HeaderDistancePt = Document.Page.FooterDistancePt = 10;
            var zero = mode is "zero" or "legacy-zero";
            Document.Styles["GapStyle"] = new DocumentStyle { Id = "GapStyle", Name = "Gap style", Type = StyleType.Paragraph };
            Paragraph P(string text, double before, double after, bool contextual)
            {
                var paragraph = new Paragraph
                {
                    StyleId = "GapStyle",
                    Formatting = Leading with { SpaceBeforePt = before, SpaceAfterPt = after, ContextualSpacing = contextual },
                };
                paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#603070" }));
                return paragraph;
            }
            _paragraphs = [P("FIRST", 0, zero ? 0 : 10, mode is "previous" or "both"),
                P("SECOND", zero ? 0 : 12, 0, mode == "both")];
            _story = mode == "legacy-zero" ? new HeaderFooter() : HeaderFooter.FromOrderedBlocks(_paragraphs);
            if (mode == "legacy-zero") _story.Paragraphs.AddRange(_paragraphs);
            _story.HasOrderedBlocks.Should().Be(mode != "legacy-zero");
            if (footer) Document.Footer = _story; else Document.Header = _story;
            var body = new Paragraph { Formatting = Leading };
            body.Runs.Add(new Run("BODY", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#286448" }));
            Document.Blocks.Add(body); _runs = _paragraphs.SelectMany(paragraph => paragraph.Runs).ToArray();
            HeaderFooter.ValidateOrderedDocumentOwnership(Document);
            _source = Snapshot(Document); _owner = new OpenDocumentEditingSession(Document); _state = _owner.GetCommittedState();
            _owner.Changed += Changed; _observer = _owner.ObserveCommittedTransitions(_receipts.Add, fault => throw fault.Exception);
            View = new DocumentView { ViewMode = DocumentViewMode.PrintLayout, ShowRuler = false };
            View.AttachDocument(_owner); View.Measure(new Size(816, 1200)); View.Arrange(new Rect(0, 0, 816, 1200));
        }
        private void Changed() => _changed++;
        internal void AssertDocx()
        {
            var imported = DocumentEmbeddedFontTests.Reopen(Document);
            var story = Footer ? imported.Footer! : imported.Header!;
            story.IsReadOnly.Should().BeFalse(); story.Paragraphs.Should().HaveCount(2);
            story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("FIRST", "SECOND");
            for (var index = 0; index < 2; index++)
            {
                var original = _paragraphs[index].Formatting;
                var paragraph = story.Paragraphs[index]; paragraph.StyleId.Should().Be("GapStyle");
                var actual = ParagraphStyleCascade.Resolve(imported, paragraph);
                actual.SpaceBeforePt.Should().Be(original.SpaceBeforePt); actual.SpaceAfterPt.Should().Be(original.SpaceAfterPt);
                actual.ContextualSpacing.Should().Be(original.ContextualSpacing);
                actual.LineRule.Should().Be(LineSpacingRule.Exact); actual.LineHeightPt.Should().Be(20);
            }
            // Default DOCX Open can retain plain stories in its legacy representation. This
            // checks persisted source values; the physical target here is explicitly ordered.
        }
        internal void AssertSource()
        {
            Snapshot(Document).Should().Be(_source);
            (Footer ? Document.Footer : Document.Header).Should().BeSameAs(_story);
            _story.Paragraphs.Should().Equal(_paragraphs);
            _story.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().Equal(_runs);
            _owner.GetCommittedState().Should().Be(_state); _changed.Should().Be(0); _receipts.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }
        public void Dispose() { _observer.Dispose(); _owner.Changed -= Changed; View.Dispose(); _owner.Dispose(); }
    }

    private static ParagraphFormatting Leading => ParagraphFormatting.Default with
    {
        LineRule = LineSpacingRule.Exact, LineHeightPt = 20, LineSpacingIsSet = true,
        SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
        KeepWithNext = false, KeepWithNextIsSet = true, KeepLinesTogether = false, KeepLinesTogetherIsSet = true,
        WidowControl = false, WidowControlIsSet = true,
    };
    private sealed record Observation(Rect Paper, double[] Baselines, double BodyBaseline);
    private static Observation Capture(Fixture fixture)
    {
        var paint = Paint.Capture(fixture.View.Render, textColor: StoryColor);
        paint.Text.Should().Be("FIRSTSECOND"); paint.Paper.Should().NotBeNull();
        var natural = paint.Runs.Max(run => run.Typeface.Metrics.LineSpacing * run.EmSizeDip / run.Typeface.Metrics.DesignEmHeight);
        (20 * Dip).Should().BeGreaterThan(natural, "authored line boxes must exceed the actual document font's natural band");
        Paint.PhysicalGlyphs(paint).Should().OnlyContain(glyph => glyph.FontSHA256 ==
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(fixture.Document, false)));
        var baselines = Paint.PhysicalGlyphs(paint).Select(glyph => glyph.YDip - paint.Paper!.Value.Y)
            .DistinctBy(y => Math.Round(y, 3)).Order().ToArray(); baselines.Should().HaveCount(2);
        var body = Paint.Capture(fixture.View.Render, textColor: BodyColor); body.Text.Should().Be("BODY");
        var bodyBaseline = Paint.PhysicalGlyphs(body).Select(glyph => glyph.YDip - paint.Paper!.Value.Y)
            .DistinctBy(y => Math.Round(y, 3)).Should().ContainSingle().Which;
        return new(paint.Paper.Value, baselines, bodyBaseline);
    }
    private static void CheckPdf(Fixture fixture, Observation paint)
    {
        using var output = new MemoryStream(); FreeWAvaloniaPdfExport.Save(fixture.View, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray()); pdf.NumberOfPages.Should().Be(1);
        var letters = pdf.GetPage(1).Letters.ToArray(); var text = string.Concat(letters.Select(letter => letter.Value));
        foreach (var (token, baseline) in new[] { ("FIRST", paint.Baselines[0]), ("SECOND", paint.Baselines[1]), ("BODY", paint.BodyBaseline) })
        {
            var index = text.IndexOf(token, StringComparison.Ordinal); index.Should().BeGreaterThanOrEqualTo(0);
            letters[index].StartBaseLine.Y.Should().BeApproximately(792 - baseline / Dip, .05);
        }
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters, document.Styles,
            document.DefaultRun, document.DefaultParagraph, document.Page, document.Properties, document.TrackRevisions },
        new JsonSerializerOptions { IncludeFields = true });
}
