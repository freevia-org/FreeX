using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using FluentAssertions.Execution;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Xunit.Abstractions;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Finite ASCII adapter controls. Word's Calibri/Arial exports motivate the roles;
// embedded Carlito supplies a reproducible physical font, not Word metric goldens.
public sealed class BodySmallCapsRenderingTests(ITestOutputHelper output)
{
    private const double DipPerPoint = 96d / 72d;
    private const string SourceText = "Hello World abc XYZ 09 ()";
    private const string UpperText = "HELLO WORLD ABC XYZ 09 ()";
    private const string FontHash = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private const string Following = "NEXT";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    private sealed record Segment(string Text, double Points);
    private sealed record Case(string Id, string Source, string Visual, double Nominal, Segment[] Segments,
        string Kind = "direct", bool Wrapped = false, bool ExplicitMark = false, bool OriginalStrut = false);

    [Theory]
    [InlineData(8, 6.5)]
    [InlineData(11, 9)]
    [InlineData(24, 19)]
    public Task MixedOriginalCaseUsesExplicitPhysicalSizeRoles(double nominal, double reduced) => Run(() =>
        Check(new("mixed-" + nominal, SourceText, UpperText, nominal, Mixed(nominal, reduced),
            Kind: nominal == 11 ? "inherited" : "direct")));

    [Theory]
    [InlineData("lower", 11, 9)]
    [InlineData("upper", 11, 9)]
    [InlineData("spaces", 11, 9)]
    [InlineData("lower", 24, 19)]
    public Task OriginalCaseAndSpaceOnlyKeepTheirSourceSizedBaseline(string role, double nominal, double reduced) => Run(() =>
    {
        var test = role switch
        {
            "lower" => new Case("lower-" + nominal, "hello world abc xyz", "HELLO WORLD ABC XYZ", nominal,
                [new("HELLO WORLD ABC XYZ", reduced)], OriginalStrut: true),
            "upper" => new Case("upper-" + nominal, "HELLO WORLD ABC XYZ", "HELLO WORLD ABC XYZ", nominal,
                [new("HELLO", nominal), new(" ", reduced), new("WORLD", nominal), new(" ", reduced),
                 new("ABC", nominal), new(" ", reduced), new("XYZ", nominal)], OriginalStrut: true),
            "spaces" => new Case("spaces-" + nominal, "   ", "   ", nominal,
                [new("   ", reduced)], OriginalStrut: true),
            _ => throw new ArgumentOutOfRangeException(nameof(role)),
        };
        Check(test);
    });

    [Fact]
    public Task ExplicitSmallCapsOffRetainsMixedCaseAndOriginalSize() => Run(() =>
        Check(new("direct-off", SourceText, SourceText, 11, [new(SourceText, 11)], Kind: "direct-off")));

    [Fact]
    public Task WrappedSmallCapsRetainsLogicalNativeSelectionAndActualReferenceGeometry() => Run(() =>
        Check(new("wrapped", "aaaa A0 aaaa A0 target aaaa A0", "AAAA A0 AAAA A0 TARGET AAAA A0", 11,
            [new("AAAA ", 9), new("A0", 11), new(" AAAA ", 9), new("A0", 11),
             new(" TARGET AAAA ", 9), new("A0", 11)], Wrapped: true)));

    [Fact]
    public Task ExplicitOriginalSizeParagraphMarkParticipatesInBaselineReservation() => Run(() =>
        Check(new("explicit-mark", "hello world abc xyz", "HELLO WORLD ABC XYZ", 11,
            [new("HELLO WORLD ABC XYZ", 9)], ExplicitMark: true, OriginalStrut: true)));

    [Theory]
    [InlineData("unicode", "a \u00df e\u0301")]
    [InlineData("invalid-both", "a A")]
    public Task UnsupportedOrNonconformingCaseInputPreservesCanonicalSource(string kind, string source) => Run(() =>
    {
        // The second row is deliberately nonconforming. Neither row supplies a
        // general Word Unicode/precedence oracle or freezes a permanent refusal.
        var probe = new Case("observer-positive-" + kind, "a A0()", "A A0()", 11,
            [new("A ", 9), new("A0()", 11)]);
        using (var reference = new Fixture(probe, literal: true))
            AssertLiteralReference(reference, probe);
        output.WriteLine("SMALLCAPS_STAGE reference-complete " + kind);
        var test = new Case(kind, source, source, 11, [new(source, 11)], Kind: kind);
        using var target = new Fixture(test);
        AssertSourceSelection(target);
        var paint = Capture(target);
        paint.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == FontHash);
        _ = Export(target, kind + "-observed");
        target.AssertUntouched();
    });

    private static Segment[] Mixed(double nominal, double reduced) =>
        [new("H", nominal), new("ELLO ", reduced), new("W", nominal), new("ORLD ABC ", reduced),
         new("XYZ", nominal), new(" ", reduced), new("09", nominal), new(" ", reduced), new("()", nominal)];

    private void Check(Case test)
    {
        string.Concat(test.Segments.Select(span => span.Text)).Should().Be(test.Visual);
        test.Source.Length.Should().Be(test.Visual.Length, "these controls have one-to-one ASCII source maps");
        // A no-case document with independently authored literal text/point-size runs
        // must first validate the physical-font and PDF readers before product RED.
        Paint.PaintSnapshot literalPaint;
        using (var reference = new Fixture(test, literal: true))
        {
            literalPaint = AssertLiteralReference(reference, test);
            reference.AssertUntouched();
        }
        output.WriteLine("SMALLCAPS_STAGE reference-complete " + test.Id);
        using var wrappedRole = test.Wrapped ? CreateWrappedOriginalRole(test, literalPaint) : null;

        Paint.PaintSnapshot? originalPaint = null;
        if (test.OriginalStrut)
        {
            using var original = new Fixture(test, regular: true);
            original.View.BodyUsesShapedLiteralText(original.Paragraph).Should().BeTrue(
                "the source-sized comparator must use the existing retained shaping route");
            originalPaint = Capture(original);
            AssertFontAndExplicitSizes(originalPaint, [new(test.Source, test.Nominal), new(Following, test.Nominal)], false);
            _ = Export(original, test.Id + "-source-strut");
            original.AssertUntouched();
            output.WriteLine("SMALLCAPS_STAGE original-strut-reference-complete " + test.Id);
        }
        using var target = new Fixture(test);
        AssertSourceSelection(target);
        var actual = Capture(target);
        // Save raw evidence before the visual assertions, so a genuine paint RED
        // does not prevent independent observation of the public PDF transports.
        var exported = Export(target, test.Id + "-target");
        var carrier = target.View.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
        var carrierPoints = carrier.SelectMany(span => span.Text.Select(_ => span.FontSize)).ToArray();
        var expectedPoints = AllSegments(test).SelectMany(span => span.Text.Select(_ => span.Points)).ToArray();
        output.WriteLine("SMALLCAPS_OBSERVED " + JsonSerializer.Serialize(new
        {
            test.Id, actualGlyphs = Paint.PhysicalGlyphs(actual), scalarCarrierPoints = carrierPoints,
            savedPhysical = exported, expectedPoints,
        }));
        target.AssertUntouched();

        using var assertions = new AssertionScope();
        AssertFontAndExplicitSizes(actual, AllSegments(test), !(test.Wrapped || test.OriginalStrut));
        var physical = Paint.PhysicalGlyphs(actual); var literalPhysical = Paint.PhysicalGlyphs(literalPaint);
        for (var index = 0; index < Math.Min(physical.Length, literalPhysical.Length); index++)
            physical[index].AdvanceDip.Should().BeApproximately(literalPhysical[index].AdvanceDip, .001,
                "the independently authored literal reference fixes the selected font/feature advances");
        AssertSavedPhysical(exported, literalPaint, expectedPoints);
        carrierPoints.Should().Equal(expectedPoints,
            "public BuildPdfContent must retain each visual em rather than reverting to original source size");
        if (originalPaint is not null)
        {
            var actualGlyphs = Paint.PhysicalGlyphs(actual); var fullGlyphs = Paint.PhysicalGlyphs(originalPaint);
            actualGlyphs[0].YDip.Should().BeApproximately(fullGlyphs[0].YDip, .001,
                "reducing the displayed glyph must retain the original nominal source baseline");
            actualGlyphs[^1].YDip.Should().BeApproximately(fullGlyphs[^1].YDip, .001,
                "the following paragraph must not move because the preceding glyphs became smaller");
        }
        if (test.Wrapped)
        {
            var expected = Paint.PhysicalGlyphs(literalPaint); var result = Paint.PhysicalGlyphs(actual);
            literalPaint.Runs.Select(run => run.Baseline.Y).Distinct().Count().Should().BeGreaterThan(2,
                "the target wraps before the separate following paragraph");
            AssertWrappedPhysicalRoles(result, expected, wrappedRole!, test.Visual.Length);
            AssertWrappedCaretMatchesReference(target, test, wrappedRole!);
        }
    }

    private sealed record WrappedOriginalRole(Fixture Source, Paint.PaintSnapshot Paint,
        int[] LiteralMembership, double[] LineBaselines) : IDisposable
    { public void Dispose() => Source.Dispose(); }

    private WrappedOriginalRole CreateWrappedOriginalRole(Case test, Paint.PaintSnapshot literalPaint)
    {
        var literal = WrappedLines(Paint.PhysicalGlyphs(literalPaint), test.Visual.Length);
        literal.Baselines.Should().HaveCountGreaterThan(1);
        // Literal9/11pt source fixes widths/wraps, but its nonuniform source sizes select
        // the existing legacy vertical context. Use short, independently authored11pt
        // source lines for the original strut; full-sized original words would wrap differently.
        var roleText = string.Join("\n", Enumerable.Repeat("Ag", literal.Baselines.Length));
        var roleCase = new Case(test.Id + "-original-role", roleText, roleText, test.Nominal,
            [new(roleText, test.Nominal)], Kind: "wrapped-original-role", Wrapped: true, OriginalStrut: true);
        var source = new Fixture(roleCase, regular: true);
        try
        {
            source.View.BodyUsesShapedLiteralText(source.Paragraph).Should().BeTrue();
            source.Paragraph.Runs.Should().OnlyContain(run =>
                !DocumentRunFormattingResolver.Resolve(source.Document, source.Paragraph, run).SmallCaps
                && !DocumentRunFormattingResolver.Resolve(source.Document, source.Paragraph, run).AllCaps);
            var paint = Capture(source);
            Segment[] visible = [new(string.Concat(Enumerable.Repeat("Ag", literal.Baselines.Length)), test.Nominal),
                new(Following, test.Nominal)];
            AssertFontAndExplicitSizes(paint, visible, false);
            var glyphs = Paint.PhysicalGlyphs(paint);
            var role = WrappedLines(glyphs, literal.Baselines.Length * 2);
            role.Baselines.Should().HaveCount(literal.Baselines.Length,
                "the short explicit role lines must not acquire an extra automatic wrap");
            Math.Abs((role.Baselines[1] - role.Baselines[0]) - (literal.Baselines[1] - literal.Baselines[0]))
                .Should().BeGreaterThan(.001, "the independent uniform source and mixed-size legacy references must distinguish the vertical roles");
            var points = visible.SelectMany(span => span.Text.Select(_ => span.Points)).ToArray();
            AssertSavedPhysical(Export(source, test.Id + "-original-role"), paint, points);
            source.View.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .SelectMany(span => span.Text.Select(_ => span.FontSize)).Should().Equal(points);
            source.AssertUntouched();
            output.WriteLine("SMALLCAPS_STAGE wrapped-original-strut-reference-complete " + test.Id);
            output.WriteLine("SMALLCAPS_WRAPPED_ROLE " + JsonSerializer.Serialize(new
                { source = roleText, originalNominal = test.Nominal, literalMembership = literal.Membership,
                  literalBaselines = literal.Baselines, originalBaselines = role.Baselines, nextBaseline = glyphs[^1].YDip }));
            return new(source, paint, literal.Membership, role.Baselines);
        }
        catch { source.Dispose(); throw; }
    }

    private static (int[] Membership, double[] Baselines) WrappedLines(Paint.PhysicalGlyph[] glyphs, int count)
    {
        glyphs.Length.Should().BeGreaterThanOrEqualTo(count);
        var membership = new int[count]; var baselines = new List<double>();
        for (var index = 0; index < count; index++)
        {
            var y = glyphs[index].YDip; double.IsFinite(y).Should().BeTrue();
            if (baselines.Count == 0 || baselines[^1] != y)
            {
                if (baselines.Count > 0) y.Should().BeGreaterThan(baselines[^1]);
                baselines.Add(y);
            }
            membership[index] = baselines.Count - 1;
        }
        return (membership, baselines.ToArray());
    }

    private static void AssertWrappedPhysicalRoles(Paint.PhysicalGlyph[] actual, Paint.PhysicalGlyph[] literal,
        WrappedOriginalRole role, int sourceLength)
    {
        // Preserve the literal font/GID/em/advance/X checks. Only the vertical oracle changes:
        // every wrapped line keeps its independently measured ORIGINAL11pt source strut.
        actual.Select(g => (g.FontSHA256, g.OutlineSHA256)).Should().Equal(literal.Select(g => (g.FontSHA256, g.OutlineSHA256)));
        actual.Should().HaveCount(literal.Length);
        WrappedLines(actual, sourceLength).Membership.Should().Equal(role.LiteralMembership);
        var original = Paint.PhysicalGlyphs(role.Paint);
        for (var index = 0; index < Math.Min(actual.Length, literal.Length); index++)
        {
            actual[index].EmSizeDip.Should().Be(literal[index].EmSizeDip);
            actual[index].AdvanceDip.Should().BeApproximately(literal[index].AdvanceDip, .001);
            (actual[index].XDip - actual[0].XDip).Should().BeApproximately(literal[index].XDip - literal[0].XDip, .001);
            actual[index].YDip.Should().BeApproximately(index < sourceLength
                ? role.LineBaselines[role.LiteralMembership[index]] : original[^1].YDip, .001);
        }
    }

    private Paint.PaintSnapshot AssertLiteralReference(Fixture reference, Case test)
    {
        reference.Paragraph.Runs.Should().OnlyContain(run =>
            !DocumentRunFormattingResolver.Resolve(reference.Document, reference.Paragraph, run).SmallCaps
            && !DocumentRunFormattingResolver.Resolve(reference.Document, reference.Paragraph, run).AllCaps);
        var paint = Capture(reference);
        if (test.Wrapped || test.OriginalStrut)
            reference.View.BodyUsesShapedLiteralText(reference.Paragraph).Should().BeTrue(
                "the explicit-size comparator must use the same existing shaping route");
        AssertFontAndExplicitSizes(paint, AllSegments(test), !(test.Wrapped || test.OriginalStrut));
        var expectedPoints = AllSegments(test).SelectMany(span => span.Text.Select(_ => span.Points)).ToArray();
        var pdf = Export(reference, test.Id + "-literal-reference");
        AssertSavedPhysical(pdf, paint, expectedPoints);
        reference.View.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
            .SelectMany(span => span.Text.Select(_ => span.FontSize)).Should().Equal(expectedPoints);
        reference.AssertUntouched();
        return paint;
    }

    private static Segment[] AllSegments(Case test) => [.. test.Segments, new(Following, test.Nominal)];

    private static void AssertFontAndExplicitSizes(Paint.PaintSnapshot paint, IReadOnlyList<Segment> spans, bool checkFontUnits)
    {
        paint.Paper.Should().NotBeNull();
        paint.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == FontHash
            && run.Typeface.PlatformTypeface.FontSimulations == FontSimulations.None);
        var actual = Paint.PhysicalGlyphs(paint);
        var letters = spans.SelectMany(span => span.Text.Select(letter => (Letter: letter, span.Points))).ToArray();
        actual.Should().HaveCount(letters.Length);
        var face = paint.Runs.First().Typeface; var font = paint.Runs.First().FontBytes;
        for (var index = 0; index < Math.Min(actual.Length, letters.Length); index++)
        {
            var expected = letters[index];
            face.CharacterToGlyphMap.TryGetGlyph(expected.Letter, out var glyph).Should().BeTrue();
            glyph.Should().NotBe(0);
            actual[index].OutlineSHA256.Should().Be(SmallCapsPdfPhysicalEvidence.Outline(font, glyph));
            actual[index].EmSizeDip.Should().BeApproximately(expected.Points * DipPerPoint, .000001);
            if (checkFontUnits)
            {
                face.TryGetHorizontalGlyphAdvance(glyph, out var advance).Should().BeTrue();
                actual[index].AdvanceDip.Should().BeApproximately(
                    advance * expected.Points * DipPerPoint / face.Metrics.DesignEmHeight, .001);
            }
        }
    }

    private static void AssertSavedPhysical(SmallCapsPdfPhysicalEvidence.Glyph[] saved, Paint.PaintSnapshot reference,
        double[] expectedPoints)
    {
        var glyphs = Paint.PhysicalGlyphs(reference);
        saved.Select(glyph => glyph.OutlineSha256).Should().Equal(glyphs.Select(glyph => glyph.OutlineSHA256));
        saved.Should().HaveCount(expectedPoints.Length);
        for (var index = 0; index < Math.Min(saved.Length, expectedPoints.Length); index++)
            saved[index].EffectiveEmPoints.Should().BeApproximately(expectedPoints[index], .00001);
    }

    private SmallCapsPdfPhysicalEvidence.Glyph[] Export(Fixture fixture, string label)
    {
        using var stream = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(fixture.View, stream).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = stream.ToArray(); SaveEvidence(label + ".pdf", bytes);
        var glyphs = SmallCapsPdfPhysicalEvidence.Read(bytes);
        glyphs.Should().NotBeEmpty();
        using var again = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(fixture.View, again).Backend.Should().Be(PdfExportBackend.Skia);
        SaveEvidence(label + "-repeat.pdf", again.ToArray());
        SmallCapsPdfPhysicalEvidence.Read(again.ToArray()).Select(g => (g.OutlineSha256, g.EffectiveEmPoints))
            .Should().Equal(glyphs.Select(g => (g.OutlineSha256, g.EffectiveEmPoints)));
        fixture.AssertUntouched();
        output.WriteLine("SMALLCAPS_STAGE export-observed " + label);
        return glyphs;
    }

    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_BODY_SMALLCAPS_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }

    private static Paint.PaintSnapshot Capture(Fixture fixture) => Paint.Capture(fixture.View.Render);

    private static TextInputMethodClient Client(DocumentView view)
    {
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        view.RaiseEvent(request); request.Client.Should().NotBeNull();
        request.Client!.SupportsSurroundingText.Should().BeTrue();
        return request.Client;
    }

    private static void AssertSourceSelection(Fixture fixture)
    {
        var client = Client(fixture.View); client.SurroundingText.Should().Be(fixture.Test.Source);
        client.Selection = new TextSelection(0, fixture.Test.Source.Length); Layout(fixture.View);
        fixture.View.SelectedText.Should().Be(fixture.Test.Source);
        var range = fixture.View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(fixture.Paragraph); range.StartOffset.Should().Be(0);
        range.EndOffset.Should().Be(fixture.Test.Source.Length);
        Client(fixture.View).Selection = new TextSelection(0, 0); Layout(fixture.View);
        fixture.AssertUntouched();
    }

    private static void AssertWrappedCaretMatchesReference(Fixture target, Case test, WrappedOriginalRole role)
    {
        using var reference = new Fixture(test, literal: true);
        var start = test.Source.IndexOf("target", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        reference.View.Focus().Should().BeTrue();
        Client(reference.View).Selection = new TextSelection(start + 2, start + 2); Layout(reference.View);
        var expected = Client(reference.View).CursorRectangle;
        var line = role.LiteralMembership[start + 2];
        var roleOffset = line * 3 + 1; // Independently authored "Ag\n" line, away from a wrap boundary.
        role.Source.View.Focus().Should().BeTrue();
        var roleClient = Client(role.Source.View);
        roleClient.SurroundingText.Should().Be(role.Source.Test.Source);
        roleClient.Selection = new TextSelection(roleOffset, roleOffset); Layout(role.Source.View);
        var original = Client(role.Source.View).CursorRectangle;
        target.View.Focus().Should().BeTrue();
        Client(target.View).Selection = new TextSelection(start + 2, start + 2); Layout(target.View);
        var actual = Client(target.View).CursorRectangle;
        actual.X.Should().BeApproximately(expected.X, .001);
        actual.Y.Should().BeApproximately(original.Y, .001);
        actual.Height.Should().BeApproximately(original.Height, .001);
        actual.Height.Should().BeGreaterThan(0);
        double.IsFinite(actual.Y).Should().BeTrue();
        var glyph = Paint.PhysicalGlyphs(Capture(target))[start + 2];
        actual.Top.Should().BeLessThan(glyph.YDip);
        actual.Bottom.Should().BeGreaterThan(glyph.YDip);
        // Literal9pt glyph widths fix caretX; the ordinary original11pt role fixes
        // native caretY/height. Neither component comparison is a Word caret measurement.
        Client(target.View).SurroundingText.Should().Be(test.Source);
        target.AssertUntouched(); reference.AssertUntouched(); role.Source.AssertUntouched();
    }

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static void Layout(DocumentView view)
    { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }

    private sealed class Fixture : IDisposable
    {
        internal Case Test { get; }
        internal TextDocument Document { get; }
        internal Paragraph Paragraph { get; }
        internal DocumentView View { get; }
        private readonly Window _window;
        private readonly OpenDocumentEditingSession _owner;
        private readonly IDisposable _observe;
        private readonly List<DocumentCommittedTransition> _transitions = [];
        private readonly string _raw;
        private readonly DocumentCommittedStateSnapshot _saved;
        private readonly Run[] _runs;
        private readonly RunFormatting[] _formats;
        private readonly Paragraph[] _paragraphs;
        private readonly Dictionary<string, DocumentStyle> _styles;
        private readonly RunFormatting _defaultRun;
        private readonly ParagraphFormatting _defaultParagraph;
        private readonly byte[] _fontReference;
        private readonly byte[] _font;

        internal Fixture(Case test, bool literal = false, bool regular = false)
        {
            Test = test;
            var input = Create(test, literal, regular);
            using var bytes = new MemoryStream(); DocxWriter.Write(input, bytes);
            AssertPackage(bytes.ToArray(), test, literal, regular);
            bytes.Position = 0; Document = DocxReader.Read(bytes);
            Paragraph = Document.Blocks.OfType<Paragraph>().First();
            Paragraph.PlainText.Should().Be(literal ? test.Visual : test.Source);
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(Document, false)).Should().Be(FontHash);
            if (!literal && !regular)
            {
                var resolved = DocumentRunFormattingResolver.Resolve(Document, Paragraph, Paragraph.Runs.Single());
                resolved.SmallCaps.Should().Be(test.Kind != "direct-off");
                resolved.AllCaps.Should().Be(test.Kind == "invalid-both");
            }
            _paragraphs = Document.Blocks.OfType<Paragraph>().ToArray();
            _paragraphs.Should().HaveCount(2);
            _runs = _paragraphs.SelectMany(p => p.Runs).ToArray();
            _formats = _runs.Select(run => run.Formatting).ToArray();
            _styles = Document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
            _defaultRun = Document.DefaultRun; _defaultParagraph = Document.DefaultParagraph;
            _fontReference = DocumentEmbeddedFontTests.FontBytes(Document, false);
            _font = _fontReference.ToArray();
            _raw = Raw(Document);
            _owner = new OpenDocumentEditingSession(Document);
            _saved = _owner.GetCommittedState();
            _observe = _owner.ObserveCommittedTransitions(_transitions.Add, _ => { });
            View = new DocumentView();
            _window = new Window { Content = View, Width = 900, Height = 800 };
            try
            {
                View.AttachDocument(_owner);
                _window.Show(); Layout(View); View.Focus().Should().BeTrue();
            }
            catch { Dispose(); throw; }
        }

        internal void AssertUntouched()
        {
            Raw(Document).Should().Be(_raw);
            Document.Blocks.Should().HaveCount(2);
            for (var index = 0; index < _paragraphs.Length; index++)
                Document.Blocks[index].Should().BeSameAs(_paragraphs[index]);
            Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs).Should().Equal(_runs,
                (actual, expected) => ReferenceEquals(actual, expected));
            for (var index = 0; index < _runs.Length; index++) _runs[index].Formatting.Should().BeSameAs(_formats[index]);
            Document.Styles.Keys.Should().BeEquivalentTo(_styles.Keys);
            foreach (var pair in _styles) Document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            Document.DefaultRun.Should().BeSameAs(_defaultRun); Document.DefaultParagraph.Should().BeSameAs(_defaultParagraph);
            ReferenceEquals(DocumentEmbeddedFontTests.FontBytes(Document, false), _fontReference).Should().BeTrue();
            DocumentEmbeddedFontTests.FontBytes(Document, false).Should().Equal(_font);
            _owner.GetCommittedState().Should().Be(_saved); _transitions.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
        }

        public void Dispose()
        {
            try { _window.Close(); }
            finally
            {
                try { View.Dispose(); }
                finally { _observe.Dispose(); _owner.Dispose(); }
            }
        }
    }

    private static TextDocument Create(Case test, bool literal, bool regular)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Styles.Clear(); document.Properties.Clear();
        var format = DocumentEmbeddedFontTests.Formatting() with
        {
            FontSizePt = test.Nominal, ColorHex = "#602B80", LanguageTag = "en-US",
            AllCaps = false, SmallCaps = false, Ligatures = LigatureMode.NoneExplicit,
            // Same existing optional-feature shaping route on wrapped/strut comparators;
            // the other positive rows still prove omitted-feature ordinary admission.
            KerningMinSizePt = test.Wrapped || test.OriginalStrut ? 1 : null,
        };
        document.DefaultRun = format;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = format };
        document.Styles["CaseSmall"] = new DocumentStyle
            { Id = "CaseSmall", Name = "CaseSmall", Type = StyleType.Character, Run = new RunFormatting { SmallCaps = true } };
        var paragraph = new Paragraph { StyleId = "Normal" };
        // The target's explicit mark has exactly this resolved default typography.
        // Independent literal/source-strut references leave it implicit to avoid the
        // existing mark-admission guard selecting an unrelated scalar comparator.
        if (test.ExplicitMark && !literal && !regular) paragraph.MarkFormatting = format;
        if (literal)
            foreach (var span in test.Segments) paragraph.Runs.Add(new Run(span.Text, format with { FontSizePt = span.Points }));
        else
        {
            var raw = regular ? format : test.Kind switch
            {
                "inherited" => format,
                "direct-off" => format with { ExplicitlyOff = RunToggleOverrides.SmallCaps },
                "invalid-both" => format with { AllCaps = true, SmallCaps = true },
                _ => format with { SmallCaps = true },
            };
            paragraph.Runs.Add(new Run(test.Source, raw)
                { StyleId = !regular && (test.Kind is "inherited" or "direct-off") ? "CaseSmall" : null });
        }
        document.Blocks.Add(paragraph);
        var following = new Paragraph { StyleId = "Normal" };
        following.Runs.Add(new Run(Following, format)); document.Blocks.Add(following);
        if (test.Wrapped) document.Page.MarginRightPt = 420;
        return document;
    }

    private static string Raw(TextDocument document) => JsonSerializer.Serialize(new
        { document.Blocks, document.Styles, document.DefaultRun, document.DefaultParagraph, document.Page, document.Properties });

    private static void AssertPackage(byte[] bytes, Case test, bool literal, bool regular)
    {
        using var input = new MemoryStream(bytes); using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        using var part = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(part);
        var paragraphs = xml.Root!.Element(W + "body")!.Elements(W + "p").ToArray(); paragraphs.Should().HaveCount(2);
        if (regular && test.Kind == "wrapped-original-role")
        {
            // This NEW role source explicitly authors LF; w:br is its serialized source
            // representation. Existing eleven cases retain their exact prior text oracle.
            var content = paragraphs[0].Elements(W + "r").SelectMany(run => run.Elements()
                .Where(e => e.Name == W + "t" || e.Name == W + "br")).ToArray();
            content.Where(e => e.Name == W + "br").Should().OnlyContain(e => !e.HasAttributes);
            content.Count(e => e.Name == W + "br").Should().Be(test.Source.Count(c => c == '\n'));
            string.Concat(content.Select(e => e.Name == W + "br" ? "\n" : e.Value)).Should().Be(test.Source);
        }
        else string.Concat(paragraphs[0].Descendants(W + "t").Select(e => e.Value)).Should().Be(literal ? test.Visual : test.Source);
        if (!literal && !regular)
        {
            var properties = paragraphs[0].Elements(W + "r").Should().ContainSingle().Which.Element(W + "rPr")!;
            var small = properties.Element(W + "smallCaps");
            ((string?)properties.Element(W + "rStyle")?.Attribute(W + "val"))
                .Should().Be(test.Kind is "inherited" or "direct-off" ? "CaseSmall" : null);
            if (test.Kind == "inherited") small.Should().BeNull();
            else
            {
                small.Should().NotBeNull();
                var accepted = test.Kind == "direct-off" ? new[] { "0", "false", "off" } : new[] { "1", "true", "on" };
                ((string?)small!.Attribute(W + "val") ?? "1").Should()
                    .BeOneOf(accepted);
            }
            if (test.Kind == "invalid-both") properties.Element(W + "caps").Should().NotBeNull();
            if (test.ExplicitMark)
                ((string?)paragraphs[0].Element(W + "pPr")!.Element(W + "rPr")!.Element(W + "sz")!.Attribute(W + "val"))
                    .Should().Be("22");
        }
        using (var stylesPart = zip.GetEntry("word/styles.xml")!.Open())
        {
            var styles = XDocument.Load(stylesPart);
            styles.Root!.Elements(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "CaseSmall")
                .Element(W + "rPr")!.Element(W + "smallCaps").Should().NotBeNull();
        }
        foreach (var entry in zip.Entries.Where(e => e.FullName is "docProps/core.xml" or "docProps/app.xml"))
        {
            using var stream = entry.Open(); var metadata = XDocument.Load(stream);
            metadata.Descendants().Where(e => e.Name.LocalName is "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                .Should().OnlyContain(e => string.IsNullOrEmpty(e.Value), "anonymous source fixtures must not carry Office identity/path data");
        }
    }
}
