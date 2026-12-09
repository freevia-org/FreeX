using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FluentAssertions.Execution;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Documents;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Xunit.Abstractions;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Additive controls: explicit sampled candidate sizes, not an implementation of its formula.
// Actual resolved Aptos fallback bytes are observed; no installed-family/Word metric claim.
public sealed class BodySmallCapsPolicyBoundaryTests(ITestOutputHelper output)
{
    private const double DipPerPoint = 96d / 72d;
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private sealed record Span(string Text, double Points);
    private sealed record Observed(Paint.PaintSnapshot Paint, SmallCapsPdfPhysicalEvidence.Glyph[] Pdf, double[] Carrier);

    [Fact]
    public Task NominalElevenPointKerningThresholdTenStaysEnabledOnReducedNinePointGlyphs() => Run(() =>
    {
        Span[] literal = [new("AV", 9)];
        using var reference = new Scene(Carlito(literal, small: false, kern: 1));
        var expected = Reference(reference, literal, "kern-nominal-literal");
        reference.View.BodyUsesShapedLiteralText(reference.First).Should().BeTrue();
        var face = expected.Paint.Runs[0].Typeface;
        var on = ShapePair(face, 9, kern: true); var off = ShapePair(face, 9, kern: false);
        on.Select(g => g.GlyphIndex).Should().Equal(off.Select(g => g.GlyphIndex));
        Math.Abs(on.Sum(g => g.GlyphAdvance) - off.Sum(g => g.GlyphAdvance)).Should().BeGreaterThan(.001,
            "the independent physical pair must distinguish kern1 from kern0 at the reduced size");
        Paint.PhysicalGlyphs(expected.Paint).Take(2).Select(g => g.AdvanceDip)
            .Should().Equal(on.Select(g => g.GlyphAdvance));
        output.WriteLine("SMALLCAPS_BOUNDARY reference-complete nominal-kern");

        using var target = new Scene(Carlito([new("av", 11)], small: true, kern: 10));
        target.First.Runs.Single().Formatting.KerningMinSizePt.Should().Be(10);
        var xml = Xml(target.Document);
        xml.Descendants(W + "kern").Select(e => (string?)e.Attribute(W + "val")).Should().Contain("20");
        var before = Witness.Capture(target); var actual = Observe(target, "kern-nominal-target"); before.AssertCurrent(target);
        using var scope = new AssertionScope();
        SameVisual(actual, expected, literal);
        Paint.PhysicalGlyphs(actual.Paint).Take(2).Select(g => g.AdvanceDip)
            .Should().Equal(on.Select(g => g.GlyphAdvance),
                "the authored11pt source enables threshold10 even though its displayed glyph is9pt");
    });

    [Fact]
    public Task ActualBlankAptosTwelvePublicSmallCapsTogglePreservesNullLanguageAndHistory() => Run(() =>
    {
        // 12→9.5 is the existing local candidate. This is not a measured Word/Aptos size rule.
        Span[] literal = [new("H", 12), new("ELLO A ", 9.5), new("A0", 12)];
        var referenceDocument = FreeWNewBlankDocumentFactory.Create();
        foreach (var span in literal)
            referenceDocument.Paragraphs.Single().Runs.Add(new Run(span.Text, new RunFormatting { FontSizePt = span.Points }));
        using var reference = new Scene(referenceDocument, Colors.Black);
        var expected = Reference(reference, literal, "blank-aptos-literal");
        reference.Document.DefaultRun.FontFamily.Should().Be("Aptos");
        reference.Document.DefaultRun.LanguageTag.Should().BeNull();
        output.WriteLine("SMALLCAPS_BOUNDARY reference-complete blank-aptos");

        using var target = new Scene(FreeWNewBlankDocumentFactory.Create(), Colors.Black);
        target.First.Runs.Should().BeEmpty(); target.First.MarkFormatting.Should().BeNull();
        target.Document.DefaultRun.FontFamily.Should().Be("Aptos"); target.Document.DefaultRun.FontSizePt.Should().Be(12);
        target.Document.DefaultRun.LanguageTag.Should().BeNull();
        var defaults = target.Document.DefaultRun; var catalog = JsonSerializer.Serialize(target.Document.Styles);
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "Hello a A0" };
        target.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(target.View);
        target.First.PlainText.Should().Be("Hello a A0"); target.Transitions.Should().ContainSingle();
        var typed = target.Owner.GetCommittedState(); var typedRuns = target.First.Runs.ToArray();
        var typedFormats = typedRuns.Select(run => run.Formatting).ToArray();
        target.View.SelectAll(); target.View.SelectedText.Should().Be("Hello a A0");
        target.View.ToggleSmallCaps(); Layout(target.View);
        target.Transitions.Should().HaveCount(2); var accepted = target.Owner.GetCommittedState();
        target.First.Runs.Should().OnlyContain(run => run.Formatting.SmallCaps && run.Formatting.LanguageTag == null);
        var before = Witness.Capture(target); var actual = Observe(target, "blank-aptos-target"); before.AssertCurrent(target);
        var xml = Xml(target.Document);
        xml.Descendants(W + "lang").Should().BeEmpty(); xml.Descendants(W + "smallCaps").Should().NotBeEmpty();
        string.Concat(xml.Descendants(W + "t").Select(e => e.Value)).Should().Be("Hello a A0");
        var defaultsXml = Xml(target.Document, "word/styles.xml").Descendants(W + "rPrDefault").Elements(W + "rPr").Single();
        ((string?)defaultsXml.Element(W + "rFonts")!.Attribute(W + "ascii")).Should().Be("Aptos");
        ((string?)defaultsXml.Element(W + "sz")!.Attribute(W + "val")).Should().Be("24");
        defaultsXml.Element(W + "lang").Should().BeNull();
        using var encoded = new MemoryStream(); DocxWriter.Write(target.Document, encoded); encoded.Position = 0;
        var fresh = DocxReader.Read(encoded); fresh.DefaultRun.FontFamily.Should().Be("Aptos");
        fresh.DefaultRun.FontSizePt.Should().Be(12); fresh.DefaultRun.LanguageTag.Should().BeNull();
        fresh.Paragraphs.Single().Runs.Should().OnlyContain(run => run.Formatting.SmallCaps && run.Formatting.LanguageTag == null);

        // Real public formatting/history, with the original typing command as the independent before state.
        target.View.Undo(); Layout(target.View); target.Owner.GetCommittedState().Identity.Should().Be(typed.Identity);
        target.First.Runs.Should().Equal(typedRuns);
        for (var index = 0; index < typedRuns.Length; index++) typedRuns[index].Formatting.Should().BeSameAs(typedFormats[index]);
        target.View.Redo(); Layout(target.View); target.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        target.First.PlainText.Should().Be("Hello a A0"); target.First.MarkFormatting.Should().BeNull();
        target.Document.DefaultRun.Should().BeSameAs(defaults); JsonSerializer.Serialize(target.Document.Styles).Should().Be(catalog);
        target.Transitions.Should().HaveCount(4);
        var replay = Observe(target, "blank-aptos-redo");
        using var scope = new AssertionScope(); SameVisual(actual, expected, literal); SameVisual(replay, expected, literal);
    });

    [Fact]
    public Task MixedNominalElevenAndTwentyFourPointSourceKeepsItsWrappedPhysicalRolesAndSelection() => Run(() =>
    {
        Span[] source = [new("aaaa A0 aaaa A0 ", 11), new("bbbb B1 bbbb B1", 24)];
        Span[] literal = [new("AAAA ", 9), new("A0", 11), new(" AAAA ", 9), new("A0", 11), new(" ", 9),
            new("BBBB ", 19), new("B1", 24), new(" BBBB ", 19), new("B1", 24)];
        using var reference = new Scene(Carlito(literal, small: false, kern: 1, wrapped: true));
        var expected = Reference(reference, literal, "mixed-wrapped-literal");
        reference.View.BodyUsesShapedLiteralText(reference.First).Should().BeTrue();
        LineIndices(expected.Paint).Distinct().Count().Should().BeGreaterThan(1);
        output.WriteLine("SMALLCAPS_BOUNDARY reference-complete mixed-wrapped");

        using var target = new Scene(Carlito(source, small: true, kern: 1, wrapped: true));
        var rawText = string.Concat(source.Select(s => s.Text));
        target.View.SelectAll(); target.View.SelectedText.Should().Be(rawText);
        var ranges = target.View.GetSelectionRichSnapshot().Ranges;
        ranges.Should().NotBeEmpty().And.OnlyContain(range => ReferenceEquals(range.Paragraph, target.First));
        ranges.Min(range => range.StartOffset).Should().Be(0); ranges.Max(range => range.EndOffset).Should().Be(rawText.Length);
        var before = Witness.Capture(target); var actual = Observe(target, "mixed-wrapped-target"); before.AssertCurrent(target);
        using var scope = new AssertionScope(); SameVisual(actual, expected, literal);
        var actualLines = LineIndices(actual.Paint); var expectedLines = LineIndices(expected.Paint);
        actualLines.Should().Equal(expectedLines, "the independent literal widths fix the wrap boundaries");
        var a = Paint.PhysicalGlyphs(actual.Paint); var e = Paint.PhysicalGlyphs(expected.Paint);
        for (var index = 0; index < Math.Min(a.Length, e.Length); index++)
        {
            var first = Array.IndexOf(expectedLines, expectedLines[index]);
            (a[index].XDip - a[first].XDip).Should().BeApproximately(e[index].XDip - e[first].XDip, .001);
        }
        // Literal9/19pt line heights are not an original11/24pt baseline oracle.
        // This row asserts wrap membership/X, glyph/feature/em, PDF and canonical source only.
    });

    [Fact]
    public Task TerminalTwentyFourPointMarkReservesItsOwnBaselineWithoutEnlargingNinePointGlyphs() => Run(() =>
    {
        Span[] literal = [new("HELLO", 9), new("NEXT", 11)];
        using var glyphReference = new Scene(Carlito([new("HELLO", 9)], false, 1, following: true));
        var expected = Reference(glyphReference, literal, "mark24-glyph-literal");
        using var source24 = new Scene(Carlito([new("HELLO", 24)], false, 1, following: true));
        using var source11 = new Scene(Carlito([new("HELLO", 11)], false, 1, following: true));
        var strut24 = Reference(source24, [new("HELLO", 24), new("NEXT", 11)], "mark24-full-source-reference");
        var strut11 = Reference(source11, [new("HELLO", 11), new("NEXT", 11)], "mark24-small-source-contrast");
        source24.View.BodyUsesShapedLiteralText(source24.First).Should().BeTrue();
        source11.View.BodyUsesShapedLiteralText(source11.First).Should().BeTrue();
        var full = Paint.PhysicalGlyphs(strut24.Paint); var small = Paint.PhysicalGlyphs(strut11.Paint);
        Math.Abs(full[0].YDip - small[0].YDip).Should().BeGreaterThan(.001);
        Math.Abs(full[^1].YDip - small[^1].YDip).Should().BeGreaterThan(.001,
            "the independently authored24pt source must provide a measurable baseline/advance strut");
        output.WriteLine("SMALLCAPS_BOUNDARY reference-complete terminal-mark");

        var document = Carlito([new("hello", 11)], true, 1, following: true);
        document.Paragraphs.First().MarkFormatting = document.DefaultRun with { FontSizePt = 24 };
        using var target = new Scene(document);
        ((string?)Xml(document).Descendants(W + "pPr").Elements(W + "rPr").Elements(W + "sz").Single().Attribute(W + "val"))
            .Should().Be("48");
        var mark = target.First.MarkFormatting; var before = Witness.Capture(target);
        var actual = Observe(target, "mark24-target"); before.AssertCurrent(target);
        target.First.MarkFormatting.Should().BeSameAs(mark); target.First.MarkFormatting!.FontSizePt.Should().Be(24);
        target.First.Runs.Single().Formatting.FontSizePt.Should().Be(11);
        using var scope = new AssertionScope(); SameVisual(actual, expected, literal);
        var glyphs = Paint.PhysicalGlyphs(actual.Paint);
        glyphs[0].YDip.Should().BeApproximately(full[0].YDip, .001);
        glyphs[^1].YDip.Should().BeApproximately(full[^1].YDip, .001);
    });

    private Observed Reference(Scene scene, Span[] literal, string label)
    {
        var before = Witness.Capture(scene); var observation = Observe(scene, label); before.AssertCurrent(scene);
        var text = string.Concat(literal.Select(s => s.Text)); observation.Paint.Text.Should().Be(text);
        var expectedPoints = Points(literal); var physical = Paint.PhysicalGlyphs(observation.Paint);
        physical.Should().HaveCount(text.Length); observation.Paint.Runs.Should().OnlyContain(run =>
            run.Typeface.PlatformTypeface.FontSimulations == FontSimulations.None);
        var position = 0;
        foreach (var run in observation.Paint.Runs)
            foreach (var glyph in run.Glyphs)
            {
                run.Typeface.CharacterToGlyphMap.TryGetGlyph(text[position], out var expectedGid).Should().BeTrue();
                glyph.GlyphIndex.Should().Be(expectedGid); expectedGid.Should().NotBe(0);
                physical[position].EmSizeDip.Should().BeApproximately(expectedPoints[position] * DipPerPoint, .000001);
                position++;
            }
        observation.Pdf.Select(g => g.OutlineSha256).Should().Equal(physical.Select(g => g.OutlineSHA256));
        observation.Pdf.Should().HaveCount(expectedPoints.Length);
        for (var index = 0; index < Math.Min(observation.Pdf.Length, expectedPoints.Length); index++)
            observation.Pdf[index].EffectiveEmPoints.Should().BeApproximately(expectedPoints[index], .00001);
        observation.Carrier.Should().Equal(expectedPoints); return observation;
    }

    private Observed Observe(Scene scene, string label)
    {
        var paint = Paint.Capture(scene.View.Render, scene.Color);
        using var bytes = new MemoryStream(); FreeWAvaloniaPdfExport.Save(scene.View, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        Save(label + ".pdf", bytes.ToArray()); var saved = SmallCapsPdfPhysicalEvidence.Read(bytes.ToArray());
        using var repeat = new MemoryStream(); FreeWAvaloniaPdfExport.Save(scene.View, repeat).Backend.Should().Be(PdfExportBackend.Skia);
        Save(label + "-repeat.pdf", repeat.ToArray());
        SmallCapsPdfPhysicalEvidence.Read(repeat.ToArray()).Select(g => (g.OutlineSha256, g.EffectiveEmPoints))
            .Should().Equal(saved.Select(g => (g.OutlineSha256, g.EffectiveEmPoints)));
        var carrier = scene.View.BuildPdfContent().Pages.SelectMany(p => p.Ops).OfType<PdfText>()
            .SelectMany(span => span.Text.Select(_ => span.FontSize)).ToArray();
        output.WriteLine("SMALLCAPS_BOUNDARY_OBSERVED " + JsonSerializer.Serialize(new
            { label, physical = Paint.PhysicalGlyphs(paint), saved, carrier }));
        return new(paint, saved, carrier);
    }

    private static void SameVisual(Observed actual, Observed reference, Span[] literal)
    {
        var a = Paint.PhysicalGlyphs(actual.Paint); var e = Paint.PhysicalGlyphs(reference.Paint);
        a.Select(g => (g.FontSHA256, g.OutlineSHA256)).Should().Equal(e.Select(g => (g.FontSHA256, g.OutlineSHA256)));
        a.Should().HaveCount(e.Length);
        for (var index = 0; index < Math.Min(a.Length, e.Length); index++)
        {
            a[index].EmSizeDip.Should().BeApproximately(e[index].EmSizeDip, .000001);
            a[index].AdvanceDip.Should().BeApproximately(e[index].AdvanceDip, .001);
        }
        actual.Pdf.Select(g => g.OutlineSha256).Should().Equal(reference.Pdf.Select(g => g.OutlineSha256));
        var points = Points(literal); actual.Pdf.Should().HaveCount(points.Length);
        for (var index = 0; index < Math.Min(points.Length, actual.Pdf.Length); index++)
            actual.Pdf[index].EffectiveEmPoints.Should().BeApproximately(points[index], .00001);
        actual.Carrier.Should().Equal(points);
    }

    private static GlyphInfo[] ShapePair(GlyphTypeface face, double points, bool kern)
    {
        FontFeature[] features = [Feature("kern", kern ? 1 : 0), Feature("liga", 0), Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0)];
        using var shaped = TextShaper.Current.ShapeText("AV".AsMemory(), new TextShaperOptions(face, points * DipPerPoint,
            0, CultureInfo.GetCultureInfo("en-US"), 0, 0, features));
        return shaped.ToArray();
        static FontFeature Feature(string tag, int value) => new() { Tag = tag, Value = value, Start = 0, End = int.MaxValue };
    }

    private static int[] LineIndices(Paint.PaintSnapshot paint)
    {
        var output = new List<int>(); double? last = null; var line = -1;
        foreach (var glyph in Paint.PhysicalGlyphs(paint))
        {
            double.IsFinite(glyph.YDip).Should().BeTrue();
            if (last != glyph.YDip) { if (last is { } y) glyph.YDip.Should().BeGreaterThan(y); line++; last = glyph.YDip; }
            output.Add(line);
        }
        return output.ToArray();
    }
    private static double[] Points(Span[] spans) => spans.SelectMany(s => s.Text.Select(_ => s.Points)).ToArray();
    private static void Save(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_BODY_SMALLCAPS_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, "boundary-" + name), bytes);
    }
    private static XDocument Xml(TextDocument document, string name = "word/document.xml")
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read); using var part = zip.GetEntry(name)!.Open();
        return XDocument.Load(part);
    }
    private static TextDocument Carlito(Span[] spans, bool small, double kern, bool wrapped = false, bool following = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear(); document.Properties.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting() with
            { FontSizePt = 11, LanguageTag = "en-US", ColorHex = "#602B80", Ligatures = LigatureMode.NoneExplicit, KerningMinSizePt = kern };
        document.DefaultParagraph = ParagraphFormatting.Default with
            { LineRule = LineSpacingRule.Multiple, LineSpacing = 1, LineSpacingIsSet = true, SpaceBeforePt = 0, SpaceAfterPt = 0 };
        var paragraph = new Paragraph();
        foreach (var span in spans) paragraph.Runs.Add(new Run(span.Text, document.DefaultRun with { FontSizePt = span.Points, SmallCaps = small }));
        document.Blocks.Add(paragraph);
        if (following) { var next = new Paragraph(); next.Runs.Add(new Run("NEXT", document.DefaultRun)); document.Blocks.Add(next); }
        if (wrapped) document.Page.MarginRightPt = 420;
        return document;
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }

    private sealed class Scene : IDisposable
    {
        internal TextDocument Document { get; }
        internal Paragraph First => Document.Paragraphs.First();
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; }
        internal Color Color { get; }
        internal List<DocumentCommittedTransition> Transitions { get; } = [];
        private readonly Window _window; private readonly IDisposable _observe;
        internal Scene(TextDocument document, Color? color = null)
        {
            Document = document; Color = color ?? Paint.TextColor; Owner = new(document); View = new DocumentView();
            _window = new Window { Content = View, Width = 900, Height = 800 };
            _observe = Owner.ObserveCommittedTransitions(Transitions.Add, _ => { });
            try { View.AttachDocument(Owner); _window.Show(); Layout(View); View.Focus().Should().BeTrue(); }
            catch { Dispose(); throw; }
        }
        public void Dispose() { try { _window.Close(); } finally { try { View.Dispose(); } finally { _observe.Dispose(); Owner.Dispose(); } } }
    }
    private sealed record Witness(string Raw, DocumentCommittedStateSnapshot State, Paragraph[] Paragraphs,
        Run[] Runs, RunFormatting[] Formats, int Transitions)
    {
        internal static Witness Capture(Scene scene)
        {
            var paragraphs = scene.Document.Paragraphs.ToArray(); var runs = paragraphs.SelectMany(p => p.Runs).ToArray();
            return new(RawModel(scene.Document), scene.Owner.GetCommittedState(), paragraphs, runs,
                runs.Select(r => r.Formatting).ToArray(), scene.Transitions.Count);
        }
        internal void AssertCurrent(Scene scene)
        {
            RawModel(scene.Document).Should().Be(Raw); scene.Owner.GetCommittedState().Should().Be(State);
            scene.Document.Paragraphs.Should().Equal(Paragraphs, (a, e) => ReferenceEquals(a, e));
            scene.Document.Paragraphs.SelectMany(p => p.Runs).Should().Equal(Runs, (a, e) => ReferenceEquals(a, e));
            for (var index = 0; index < Runs.Length; index++) Runs[index].Formatting.Should().BeSameAs(Formats[index]);
            scene.Transitions.Should().HaveCount(Transitions);
        }
        private static string RawModel(TextDocument d) => JsonSerializer.Serialize(new
            { d.Blocks, d.Styles, d.DefaultRun, d.DefaultParagraph, d.Page, d.Properties });
    }
}
