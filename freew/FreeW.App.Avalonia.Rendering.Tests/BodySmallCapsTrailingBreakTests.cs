using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FluentAssertions.Execution;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Xunit.Abstractions;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// A soft line break is not the paragraph mark. These independent ordinary-source controls
// distinguish its preceding11pt line from the real terminal empty line's24pt mark strut.
public sealed class BodySmallCapsTrailingBreakTests(ITestOutputHelper output)
{
    private const double DipPerPoint = 96d / 72d;
    private const string FontSha = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("lf", "\n")]
    [InlineData("crlf", "\r\n")]
    public Task TerminalMarkBelongsOnlyToTheRealEmptyLineAfterATrailingSoftBreak(string id, string lineBreak) =>
        Session.Dispatch(() =>
        {
            // Separate ordinary paragraphs with explicit zero spacing provide an independent
            // 11pt text line + empty24pt source mark + NEXT11pt reservation reference.
            using var source = new Scene(Document("HELLO", 11, emptyParagraph: true));
            using var withoutEmpty = new Scene(Document("HELLO", 11));
            using var glyph = new Scene(Document("HELLO", 9));
            var sourcePaint = Reference(source, [11, 11, 11, 11, 11, 11, 11, 11, 11], id + "-source-struts");
            var noEmptyPaint = Reference(withoutEmpty, [11, 11, 11, 11, 11, 11, 11, 11, 11], id + "-no-empty-contrast");
            var glyphPaint = Reference(glyph, [9, 9, 9, 9, 9, 11, 11, 11, 11], id + "-glyph-literal");
            source.View.BodyUsesShapedLiteralText(source.First).Should().BeTrue();
            withoutEmpty.View.BodyUsesShapedLiteralText(withoutEmpty.First).Should().BeTrue();
            var full = Paint.PhysicalGlyphs(sourcePaint); var compact = Paint.PhysicalGlyphs(noEmptyPaint);
            full[0].YDip.Should().BeApproximately(compact[0].YDip, .001,
                "the later empty paragraph cannot change the preceding ordinary line's baseline");
            (full[^1].YDip - compact[^1].YDip).Should().BeGreaterThan(.001,
                "the independent empty24pt paragraph must reserve measurable space before NEXT");

            // Exercise the real pinned formatter through public APIs. Its string source must
            // produce both the softbreak line and a distinct empty terminal line. This existing
            // tracked asset must resolve to the same actual bytes as the source-font controls.
            var typeface = new Typeface(new FontFamily("avares://FreeW/Assets/Fonts/Carlito#Carlito"));
            FontManager.Current.TryGetGlyphTypeface(typeface, out var selected).Should().BeTrue();
            DocumentEmbeddedFontTests.FontHash(selected!).Should().Be(FontSha);
            var properties = new GenericTextRunProperties(typeface, 11 * DipPerPoint, foregroundBrush: Brushes.Black);
            var paragraph = new GenericTextParagraphProperties(properties, textWrapping: TextWrapping.Wrap);
            var input = new ExplicitTrailingSource(lineBreak.Length, properties);
            using var cache = new TextRunCache();
            using var firstLine = TextFormatter.Current.FormatLine(input, 0, 600, paragraph, null, cache);
            firstLine.Should().NotBeNull(); firstLine!.Length.Should().Be(5 + lineBreak.Length);
            firstLine.TextLineBreak!.TextEndOfLine.Should().BeAssignableTo<TextEndOfLine>()
                .And.NotBeOfType<TextEndOfParagraph>();
            // The custom EOL is a source run; NewLineLength comes from shaped glyph metrics.
            firstLine.TextLineBreak!.TextEndOfLine!.Length.Should().Be(lineBreak.Length);
            using var terminal = TextFormatter.Current.FormatLine(input, firstLine.Length, 600, paragraph, firstLine.TextLineBreak, cache);
            terminal.Should().NotBeNull(); terminal!.FirstTextSourceIndex.Should().Be(5 + lineBreak.Length);
            terminal.Length.Should().Be(1, "the layout-only EOP token is distinct from the original source storage");
            terminal.TextLineBreak!.TextEndOfLine.Should().BeOfType<TextEndOfParagraph>();
            terminal.WidthIncludingTrailingWhitespace.Should().Be(0); terminal.Height.Should().BeGreaterThan(0);
            terminal.TextRuns.OfType<ShapedTextRun>().Should().BeEmpty("the EOP token is not another drawable source glyph");
            output.WriteLine("SMALLCAPS_TRAILING_FORMATTER " + JsonSerializer.Serialize(new
                { id, sourceBreakLength = lineBreak.Length, endOfLineLength = firstLine.TextLineBreak!.TextEndOfLine!.Length,
                  formatterLines = new[] { firstLine, terminal }.Select(line => new
                      { line.FirstTextSourceIndex, line.Length, line.NewLineLength, line.Height, line.Baseline }) }));
            output.WriteLine("SMALLCAPS_TRAILING reference-complete " + id);

            using var target = new Scene(Document("hello" + lineBreak, 11, small: true, terminalMark: true));
            target.First.PlainText.Should().Be("hello" + lineBreak);
            var mark = target.First.MarkFormatting; mark!.FontSizePt.Should().Be(24);
            var before = target.Witness();
            var actual = Observe(target, id + "-target");
            target.AssertCurrent(before); target.First.MarkFormatting.Should().BeSameAs(mark);
            target.First.Runs.Single().Formatting.FontSizePt.Should().Be(11);
            var a = Paint.PhysicalGlyphs(actual.Paint); var expected = Paint.PhysicalGlyphs(glyphPaint);
            output.WriteLine("SMALLCAPS_TRAILING_OBSERVED " + JsonSerializer.Serialize(new
                { id, actual = a, baselineReference = full, noEmptyReference = compact, actual.Pdf, actual.Carrier,
                  formatterLines = new[] { firstLine, terminal }.Select(line => new
                      { line.FirstTextSourceIndex, line.Length, line.NewLineLength, line.Height, line.Baseline }) }));

            using var scope = new AssertionScope();
            a.Select(g => (g.FontSHA256, g.OutlineSHA256)).Should().Equal(expected.Select(g => (g.FontSHA256, g.OutlineSHA256)));
            a.Should().HaveCount(9);
            for (var index = 0; index < Math.Min(a.Length, expected.Length); index++)
            {
                a[index].EmSizeDip.Should().BeApproximately(expected[index].EmSizeDip, .000001);
                a[index].AdvanceDip.Should().BeApproximately(expected[index].AdvanceDip, .001);
            }
            a[0].YDip.Should().BeApproximately(full[0].YDip, .001,
                "the preceding softbreak line owns only its original11pt source strut, not the terminal24pt mark");
            a[^1].YDip.Should().BeApproximately(full[^1].YDip, .001,
                "only the real final empty line reserves the24pt paragraph-mark height before NEXT");
            actual.Pdf.Select(g => g.OutlineSha256).Should().Equal(expected.Select(g => g.OutlineSHA256));
            double[] points = [9, 9, 9, 9, 9, 11, 11, 11, 11]; actual.Pdf.Should().HaveCount(points.Length);
            for (var index = 0; index < Math.Min(actual.Pdf.Length, points.Length); index++)
                actual.Pdf[index].EffectiveEmPoints.Should().BeApproximately(points[index], .00001);
            actual.Carrier.Should().Equal(points);
        }, CancellationToken.None);

    private sealed record Observation(Paint.PaintSnapshot Paint, SmallCapsPdfPhysicalEvidence.Glyph[] Pdf, double[] Carrier);
    private Paint.PaintSnapshot Reference(Scene scene, double[] points, string name)
    {
        var before = scene.Witness(); var result = Observe(scene, name); scene.AssertCurrent(before);
        result.Paint.Text.Should().Be("HELLONEXT");
        result.Paint.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == FontSha
            && run.Typeface.PlatformTypeface.FontSimulations == FontSimulations.None);
        var physical = Paint.PhysicalGlyphs(result.Paint); physical.Should().HaveCount(points.Length);
        var offset = 0;
        foreach (var run in result.Paint.Runs)
            foreach (var info in run.Glyphs)
            {
                run.Typeface.CharacterToGlyphMap.TryGetGlyph("HELLONEXT"[offset], out var gid).Should().BeTrue();
                gid.Should().NotBe(0); info.GlyphIndex.Should().Be(gid);
                physical[offset].EmSizeDip.Should().BeApproximately(points[offset] * DipPerPoint, .000001); offset++;
            }
        result.Pdf.Select(g => g.OutlineSha256).Should().Equal(physical.Select(g => g.OutlineSHA256));
        result.Pdf.Should().HaveCount(points.Length);
        for (var index = 0; index < Math.Min(result.Pdf.Length, points.Length); index++)
            result.Pdf[index].EffectiveEmPoints.Should().BeApproximately(points[index], .00001);
        result.Carrier.Should().Equal(points); return result.Paint;
    }
    private Observation Observe(Scene scene, string name)
    {
        AssertResolvedZeroSpacing(scene.Document);
        output.WriteLine("SMALLCAPS_TRAILING_SPACING " + JsonSerializer.Serialize(new
            { name, defaults = SpacingValues(scene.Document.DefaultParagraph),
              preservedDefaultsPresent = scene.Document.Preserved.DocumentDefaults is not null,
              paragraphs = scene.Document.Paragraphs.Select(paragraph => new
                  { raw = SpacingValues(paragraph.Formatting),
                    resolved = SpacingValues(ParagraphStyleCascade.Resolve(scene.Document, paragraph)) }) }));
        var paint = Paint.Capture(scene.View.Render); using var bytes = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(scene.View, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        Save(name + ".pdf", bytes.ToArray()); var saved = SmallCapsPdfPhysicalEvidence.Read(bytes.ToArray());
        using var repeat = new MemoryStream(); FreeWAvaloniaPdfExport.Save(scene.View, repeat).Backend.Should().Be(PdfExportBackend.Skia);
        Save(name + "-repeat.pdf", repeat.ToArray());
        SmallCapsPdfPhysicalEvidence.Read(repeat.ToArray()).Select(g => (g.OutlineSha256, g.EffectiveEmPoints))
            .Should().Equal(saved.Select(g => (g.OutlineSha256, g.EffectiveEmPoints)));
        var carrier = scene.View.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .SelectMany(span => span.Text.Select(_ => span.FontSize)).ToArray();
        return new(paint, saved, carrier);
    }
    private static void Save(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_BODY_SMALLCAPS_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, "trailing-" + name), bytes);
    }
    // Independent standard formatter input: literal text, a soft break, then a separate EOP.
    // It does not call the editor's source adapter or any case-plan/line-box implementation.
    private sealed class ExplicitTrailingSource(int breakLength, TextRunProperties properties) : ITextSource
    {
        public TextRun? GetTextRun(int offset) => offset switch
        {
            < 5 => new TextCharacters("HELLO".AsMemory(offset), properties),
            5 => new SoftBreak(breakLength, properties),
            _ when offset == 5 + breakLength => new TextEndOfParagraph(1),
            _ => null,
        };
        private sealed class SoftBreak(int length, TextRunProperties properties) : TextEndOfLine(length)
        { public override TextRunProperties Properties => properties; }
    }
    private static TextDocument Document(string text, double points, bool emptyParagraph = false, bool small = false, bool terminalMark = false)
    {
        var d = DocumentEmbeddedFontTests.Document(); d.Blocks.Clear(); d.Styles.Clear(); d.Properties.Clear();
        d.DefaultRun = DocumentEmbeddedFontTests.Formatting() with
            { FontSizePt = 11, LanguageTag = "en-US", ColorHex = "#602B80", KerningMinSizePt = 1, Ligatures = LigatureMode.NoneExplicit };
        d.DefaultParagraph = ExplicitZeroSpacing();
        var first = new Paragraph { Formatting = ExplicitZeroSpacing() }; first.Runs.Add(new Run(text, d.DefaultRun with { FontSizePt = points, SmallCaps = small }));
        if (terminalMark) first.MarkFormatting = d.DefaultRun with { FontSizePt = 24 };
        d.Blocks.Add(first);
        if (emptyParagraph) d.Blocks.Add(new Paragraph { Formatting = ExplicitZeroSpacing(), MarkFormatting = d.DefaultRun with { FontSizePt = 24 } });
        var next = new Paragraph { Formatting = ExplicitZeroSpacing() }; next.Runs.Add(new Run("NEXT", d.DefaultRun)); d.Blocks.Add(next); return d;
    }
    private static ParagraphFormatting ExplicitZeroSpacing() => ParagraphFormatting.Default with
        { LineRule = LineSpacingRule.Multiple, LineSpacing = 1, LineSpacingIsSet = true,
          SpaceBeforePt = 0, SpaceAfterPt = 0, SpaceBeforeIsSet = true, SpaceAfterIsSet = true };
    private static void AssertResolvedZeroSpacing(TextDocument document)
    {
        foreach (var paragraph in document.Paragraphs)
        {
            paragraph.Formatting.SpaceBeforeIsSet.Should().BeTrue(); paragraph.Formatting.SpaceAfterIsSet.Should().BeTrue();
            paragraph.Formatting.SpaceBeforePt.Should().Be(0); paragraph.Formatting.SpaceAfterPt.Should().Be(0);
            var resolved = ParagraphStyleCascade.Resolve(document, paragraph);
            resolved.SpaceBeforeIsSet.Should().BeTrue(); resolved.SpaceAfterIsSet.Should().BeTrue();
            resolved.SpaceBeforePt.Should().Be(0); resolved.SpaceAfterPt.Should().Be(0);
            resolved.BeforeAutoSpacing.Should().BeFalse(); resolved.AfterAutoSpacing.Should().BeFalse();
        }
    }
    private static object SpacingValues(ParagraphFormatting formatting) => new
        { formatting.SpaceBeforePt, formatting.SpaceBeforeIsSet, formatting.SpaceAfterPt, formatting.SpaceAfterIsSet,
          formatting.BeforeAutoSpacing, formatting.AfterAutoSpacing };
    private sealed class Scene : IDisposable
    {
        internal TextDocument Document { get; }
        internal Paragraph First => Document.Paragraphs.First();
        internal DocumentView View { get; }
        private readonly OpenDocumentEditingSession _owner;
        private readonly Window _window;
        private readonly IDisposable _observe;
        private int _transitions;
        internal Scene(TextDocument document)
        {
            Document = document; AssertResolvedZeroSpacing(document);
            _owner = new(document); View = new DocumentView();
            _window = new Window { Content = View, Width = 900, Height = 800 };
            _observe = _owner.ObserveCommittedTransitions(_ => _transitions++, _ => { });
            try { View.AttachDocument(_owner); _window.Show(); View.Measure(new Size(816, 1200));
                View.Arrange(new Rect(0, 0, 816, 1200)); View.Focus().Should().BeTrue(); }
            catch { Dispose(); throw; }
        }
        internal SourceWitness Witness() => new(JsonSerializer.Serialize(new
            { Document.Blocks, Document.Styles, Document.DefaultRun, Document.DefaultParagraph, Document.Page, Document.Properties }),
            _owner.GetCommittedState(), Document.Paragraphs.ToArray(), Document.Paragraphs.SelectMany(p => p.Runs).ToArray(),
            Document.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Formatting).ToArray(), _transitions);
        internal void AssertCurrent(SourceWitness before)
        {
            Witness().Raw.Should().Be(before.Raw); _owner.GetCommittedState().Should().Be(before.State); _transitions.Should().Be(before.Transitions);
            Document.Paragraphs.Should().Equal(before.Paragraphs, (a, e) => ReferenceEquals(a, e));
            Document.Paragraphs.SelectMany(p => p.Runs).Should().Equal(before.Runs, (a, e) => ReferenceEquals(a, e));
            for (var index = 0; index < before.Runs.Length; index++) before.Runs[index].Formatting.Should().BeSameAs(before.Formats[index]);
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }
        public void Dispose() { try { _window.Close(); } finally { try { View.Dispose(); } finally { _observe.Dispose(); _owner.Dispose(); } } }
    }
    private sealed record SourceWitness(string Raw, DocumentCommittedStateSnapshot State, Paragraph[] Paragraphs,
        Run[] Runs, RunFormatting[] Formats, int Transitions);
}
