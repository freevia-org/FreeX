using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class WordOptionalFontFeaturePolicyTests
{
    [Fact]
    public Task PublicMixedHeaderPreservesContiguousOffOnKerningRegions() => Session.Dispatch(() =>
    {
        var fixture = CreateMixed("AV ", "AV", "header", ligatures: false);
        using var view = Layout(fixture.Document);
        view.HeaderFooterUsesSharedLiteralLayout(fixture.Paragraph).Should().BeTrue();
        CheckMixedRegions("mixed-kern-header", fixture, view, ligatures: false);
    }, CancellationToken.None);

    [Fact]
    public Task PublicMixedFooterPreservesContiguousOffOnLigatureRegions() => Session.Dispatch(() =>
    {
        var fixture = CreateMixed("ffi ", "ffi", "footer", ligatures: true);
        using var view = Layout(fixture.Document);
        view.HeaderFooterUsesSharedLiteralLayout(fixture.Paragraph).Should().BeTrue();
        CheckMixedRegions("mixed-liga-footer", fixture, view, ligatures: true);
    }, CancellationToken.None);

    [Fact]
    public Task PublicShapedBodyKeepsKerningOffInPairAndCombiningText() => Session.Dispatch(() =>
    {
        var fixture = Create("AV e\u0301", "body", Format());
        using var view = Layout(fixture.Document);
        view.BodyUsesShapedLiteralText(fixture.Paragraph).Should().BeTrue(
            "the combining element must force the real shaped-body route rather than the ASCII scalar control");
        CheckKerning("shaped-body-pair-nfd", fixture, Capture(context => view.Render(context)), false);
    }, CancellationToken.None);

    private static void CheckMixedRegions(string name, MixedFixture fixture, DocumentView view, bool ligatures)
    {
        var painted = Capture(context => view.Render(context));
        AssertMixedAuthoredState(fixture, painted);
        var off = ShapeReference(painted, fixture.Text, kern: ligatures, standardLigatures: false);
        var on = ShapeReference(painted, fixture.Text, kern: true, standardLigatures: ligatures);
        var vector = MixedFeatureVector(ligatures, fixture.Boundary, fixture.Text.Length);
        var mixed = ShapeWithFeatures(painted.Runs[0].Typeface, fixture.Text, vector);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        mixed.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        if (ligatures)
        {
            mixed.Length.Should().BeGreaterThan(on.Length,
                "REFERENCE CONTROL: the first source region must remain unligated");
            mixed.Length.Should().BeLessThan(off.Length,
                "REFERENCE CONTROL: the second source region must provide a positive ligature");
        }
        else
        {
            mixed.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
            on.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
            mixed.Sum(info => info.GlyphAdvance).Should().BeGreaterThan(on.Sum(info => info.GlyphAdvance) + 0.001,
                "REFERENCE CONTROL: the first pair must keep kerning off");
            mixed.Sum(info => info.GlyphAdvance).Should().BeLessThan(off.Sum(info => info.GlyphAdvance) - 0.001,
                "REFERENCE CONTROL: the second pair must have measurable kerning");
        }

        var diagnostics = CaptureTypedLayoutDiagnostics(fixture, vector, ligatures);
        AssertMixedAuthoredState(fixture, painted);
        SaveMixedEvidence(name, fixture, painted, off, on, mixed, diagnostics);
        // The raw typed layouts below are observations, not a gate which permanently expects an
        // upstream grouping defect. The application must preserve the authored mixed policy.
        AssertPhysicalGlyphs(painted, mixed);
    }

    private static FontFeature[] MixedFeatureVector(bool ligatures, int boundary, int length) => ligatures
        ? [Feature("kern", 1), Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0),
            RangeFeature("liga", 0, 0, boundary), RangeFeature("liga", 1, boundary, length)]
        : [Feature("liga", 0), Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0),
            RangeFeature("kern", 0, 0, boundary), RangeFeature("kern", 1, boundary, length)];

    private static FontFeature RangeFeature(string tag, int value, int start, int end) => new()
        { Tag = tag, Value = value, Start = start, End = end };

    private static GlyphInfo[] ShapeWithFeatures(GlyphTypeface face, string text, IReadOnlyList<FontFeature> features)
    {
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            face, fontRenderingEmSize: EmDip, bidiLevel: 0, culture: CultureInfo.CurrentCulture,
            incrementalTabWidth: 0, letterSpacing: 0, fontFeatures: features));
        return shaped.ToArray();
    }

    private static TypedLayoutDiagnostics CaptureTypedLayoutDiagnostics(
        MixedFixture fixture, FontFeature[] fullSourceVector, bool ligatures)
    {
        // PDF carrier tokens are not font-manager families. Use the supported bundled asset family
        // for the same Carlito bytes, with one real Typeface shared by both feature regions/draws.
        const string family = "avares://FreeW/Assets/Fonts/Carlito#Carlito";
        var typeface = new Typeface(new FontFamily(family), FontStyle.Normal, FontWeight.Normal);
        FontManager.Current.TryGetGlyphTypeface(typeface, out _).Should().BeTrue(
            "RAW DIAGNOSTIC SETUP: the bundled asset family must resolve before comparing grouping");
        var fontHash = DocumentEmbeddedFontTests.FontHash(typeface.GlyphTypeface);
        fontHash.Should().Be(DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            "RAW DIAGNOSTIC SETUP: the raw layouts must use the exact source font bytes");
        var localOff = new FontFeatureCollection(UniformFeatures(kern: ligatures, standardLigatures: false));
        var localOn = new FontFeatureCollection(UniformFeatures(kern: true, standardLigatures: ligatures));
        var vector = new FontFeatureCollection(fullSourceVector);
        var perRunLocal = CaptureTypedLayout(typeface, fixture.Text, fixture.Boundary, localOff, localOn);
        var vectorOnEveryRun = CaptureTypedLayout(typeface, fixture.Text, fixture.Boundary, vector, vector);
        AssertDiagnosticSource(fixture, perRunLocal);
        AssertDiagnosticSource(fixture, vectorOnEveryRun);
        return new(perRunLocal, vectorOnEveryRun, family, fontHash);
    }

    private static FontFeature[] UniformFeatures(bool kern, bool standardLigatures) =>
        [Feature("kern", kern ? 1 : 0), Feature("liga", standardLigatures ? 1 : 0),
            Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0)];

    private static PaintSnapshot CaptureTypedLayout(Typeface typeface, string text, int boundary,
        FontFeatureCollection firstFeatures, FontFeatureCollection secondFeatures)
    {
        var brush = new SolidColorBrush(Ink);
        var first = new GenericTextRunProperties(typeface, EmDip, foregroundBrush: brush,
            cultureInfo: CultureInfo.CurrentCulture, fontFeatures: firstFeatures);
        var second = new GenericTextRunProperties(typeface, EmDip, foregroundBrush: brush,
            cultureInfo: CultureInfo.CurrentCulture, fontFeatures: secondFeatures);
        // Retain borrowed shaped buffers through the draw. Reverse using disposal releases the
        // layout before its cache, including cache cleanup if layout construction throws.
        using var shapeCache = new TextRunCache();
        using var layout = new TextLayout(new TypedFeatureTextSource(text, boundary, first, second),
            new GenericTextParagraphProperties(first, textWrapping: TextWrapping.NoWrap),
            textRunCache: shapeCache);
        return Capture(context => layout.Draw(context, new Point()));
    }

    private sealed class TypedFeatureTextSource(string text, int boundary,
        TextRunProperties first, TextRunProperties second) : ITextSource
    {
        public TextRun? GetTextRun(int textSourceIndex)
        {
            if (textSourceIndex >= text.Length) return null;
            var end = textSourceIndex < boundary ? boundary : text.Length;
            // Both slices retain this exact full backing string and its UTF-16 source coordinates.
            return new TextCharacters(text.AsMemory(textSourceIndex, end - textSourceIndex),
                textSourceIndex < boundary ? first : second);
        }
    }

    private sealed record MixedFixture(TextDocument Document, Paragraph Paragraph, Run[] Runs,
        RunFormatting[] Formats, string Text, int Boundary, byte[] FontBytes);
    private sealed record TypedLayoutDiagnostics(PaintSnapshot PerRunLocal, PaintSnapshot FullSourceVector,
        string FontFamily, string FontSHA256);

    private static MixedFixture CreateMixed(string first, string second, string surface, bool ligatures)
    {
        var document = DocumentEmbeddedFontTests.Reopen(DocumentEmbeddedFontTests.Document());
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        var off = Format() with
            { KerningMinSizePt = ligatures ? 12 : null, Ligatures = ligatures ? LigatureMode.NoneExplicit : LigatureMode.None };
        var on = Format() with
            { KerningMinSizePt = 12, Ligatures = ligatures ? LigatureMode.Standard : LigatureMode.None };
        var paragraph = new Paragraph();
        Run[] runs = [new(first, off), new(second, on)]; paragraph.Runs.AddRange(runs);
        document.Blocks.Add(new Paragraph());
        var story = HeaderFooter.FromOrderedBlocks([paragraph]);
        if (surface == "header") document.Header = story; else document.Footer = story;
        return new(document, paragraph, runs, [off, on], first + second, first.Length,
            DocumentEmbeddedFontTests.FontBytes(document, false).ToArray());
    }

    private static void AssertMixedAuthoredState(MixedFixture fixture, PaintSnapshot painted)
    {
        AssertDiagnosticSource(fixture, painted);
        fixture.Paragraph.Runs.Should().HaveCount(2);
        for (var index = 0; index < fixture.Runs.Length; index++)
        {
            fixture.Paragraph.Runs[index].Should().BeSameAs(fixture.Runs[index]);
            fixture.Runs[index].Formatting.Should().BeSameAs(fixture.Formats[index]);
        }
        fixture.Paragraph.PlainText.Should().Be(fixture.Text);
        DocumentEmbeddedFontTests.FontBytes(fixture.Document, false).Should().Equal(fixture.FontBytes);
    }

    private static void AssertDiagnosticSource(MixedFixture fixture, PaintSnapshot painted)
    {
        painted.Text.Should().Be(fixture.Text);
        painted.Runs.Should().OnlyContain(run => run.EmSize == EmDip);
        painted.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes)
            == DocumentEmbeddedFontTests.Hash(fixture.FontBytes));
        painted.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
    }

    private static bool MatchesReference(PaintSnapshot painted, GlyphInfo[] expected)
    {
        var actual = PhysicalGlyphs(painted);
        if (actual.Length != expected.Length || actual.Length == 0) return false;
        var x = 0d;
        for (var index = 0; index < expected.Length; index++)
        {
            if (actual[index].Gid != expected[index].GlyphIndex
                || Math.Abs(actual[index].Advance - expected[index].GlyphAdvance) > 0.001
                || Math.Abs(actual[index].X - actual[0].X - (x + expected[index].GlyphOffset.X - expected[0].GlyphOffset.X)) > 0.001
                || Math.Abs(actual[index].Y - actual[0].Y - (expected[index].GlyphOffset.Y - expected[0].GlyphOffset.Y)) > 0.001) return false;
            x += expected[index].GlyphAdvance;
        }
        return true;
    }

    private static void SaveMixedEvidence(string name, MixedFixture fixture, PaintSnapshot painted,
        GlyphInfo[] off, GlyphInfo[] on, GlyphInfo[] mixed, TypedLayoutDiagnostics diagnostics)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WORD_FEATURE_EVIDENCE") is not { Length: > 0 } directory) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            sourceText = fixture.Text, boundary = fixture.Boundary,
            sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            authoredRegions = fixture.Formats.Select((format, index) => new
                { start = index == 0 ? 0 : fixture.Boundary, end = index == 0 ? fixture.Boundary : fixture.Text.Length,
                    format.KerningMinSizePt, ligatures = format.Ligatures.ToString() }).ToArray(),
            actualApp = PhysicalGlyphs(painted),
            expectedMixed = ReferenceData(mixed), uniformOff = ReferenceData(off), uniformOn = ReferenceData(on),
            rawDiagnosticFontFamily = diagnostics.FontFamily,
            rawDiagnosticFontSHA256 = diagnostics.FontSHA256,
            rawPerRunLocalFontSHA256 = diagnostics.PerRunLocal.Runs.Select(run => DocumentEmbeddedFontTests.Hash(run.FontBytes)).Distinct().ToArray(),
            rawFullSourceVectorFontSHA256 = diagnostics.FullSourceVector.Runs.Select(run => DocumentEmbeddedFontTests.Hash(run.FontBytes)).Distinct().ToArray(),
            rawPerRunLocalFeatures = PhysicalGlyphs(diagnostics.PerRunLocal),
            rawFullSourceVectorOnEveryRun = PhysicalGlyphs(diagnostics.FullSourceVector),
            diagnosticMatches = new
            {
                perRunLocalMixed = MatchesReference(diagnostics.PerRunLocal, mixed),
                perRunLocalUniformOff = MatchesReference(diagnostics.PerRunLocal, off),
                perRunLocalUniformOn = MatchesReference(diagnostics.PerRunLocal, on),
                fullVectorMixed = MatchesReference(diagnostics.FullSourceVector, mixed),
                fullVectorUniformOff = MatchesReference(diagnostics.FullSourceVector, off),
                fullVectorUniformOn = MatchesReference(diagnostics.FullSourceVector, on),
            },
            qualification = "Raw typed layout results are diagnostic observations; only desired application mixed policy is gated.",
        });
        File.WriteAllBytes(Path.Combine(directory, name + ".json"), bytes);
    }

    private static object[] ReferenceData(GlyphInfo[] infos) => infos.Select(info => (object)new
        { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray();
}
