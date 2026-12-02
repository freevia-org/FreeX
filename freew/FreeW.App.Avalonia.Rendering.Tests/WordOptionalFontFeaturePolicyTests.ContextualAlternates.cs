using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class WordOptionalFontFeaturePolicyTests
{
    // The existing bundled Carlito's GSUB tables have real contextual substitutions for these
    // capitals. The tests still require a physical typed-reference difference before any app RED.
    private const string CaltText = "\u0386\u0399";
    private const string CaltFontSha256 = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";

    [Theory]
    [InlineData("build", null, false)]
    [InlineData("build", true, true)]
    [InlineData("body", null, false)]
    [InlineData("body", true, true)]
    [InlineData("header", null, false)]
    [InlineData("header", true, true)]
    public Task ContextualAlternatesPlainGreekUsesTheEffectivePolicy(
        string surface, bool? authored, bool expected) => Session.Dispatch(() =>
    {
        var fixture = Create(CaltText, surface, CaltFormat(authored));
        using var view = Layout(fixture.Document);
        if (surface == "header")
            view.HeaderFooterUsesSharedLiteralLayout(fixture.Paragraph).Should().BeTrue();
        var painted = surface == "build" ? CaptureBuild(view, fixture) : Capture(context => view.Render(context));
        CheckCalt("plain-" + surface + "-" + (authored?.ToString() ?? "omitted"), fixture, painted, expected);
        if (surface == "body" && expected)
            view.BodyUsesShapedLiteralText(fixture.Paragraph).Should().BeTrue(
                "enabled contextual substitution must work on ordinary letters without an appended combining element");
    }, CancellationToken.None);

    [Fact]
    public Task ContextualAlternatesWarmPublicBuildUsesRequestedOffOnOffWithoutChangingModel() => Session.Dispatch(() =>
    {
        var fixture = Create(CaltText, "build", CaltFormat(null));
        using var view = Layout(fixture.Document);
        bool[] states = [false, true, false];
        for (var index = 0; index < states.Length; index++)
        {
            var request = CaltFormat(states[index]);
            (request with { TextEffects = fixture.Format.TextEffects }).Should().Be(fixture.Format,
                "the preview request must vary only the contextual-alternate slot");
            var painted = Capture(context => context.DrawText(view.Build(fixture.Text, request), new Point()));
            // The authored fixture stays omitted. AssertAuthoredState must inspect that original
            // model, while requested preview formatting is recorded as a separate input.
            CheckCalt("warm-build-" + index + "-" + states[index], fixture, painted, states[index], request);
        }
    }, CancellationToken.None);

    [Fact]
    public Task ContextualAlternatesWarmPlainBodyOffOnOffUsesNormalFormattingInvalidation() => Session.Dispatch(() =>
    {
        var original = Create(CaltText, "body", CaltFormat(null));
        using var view = Layout(original.Document);
        CheckCalt("warm-body-0-omitted", original, Capture(context => view.Render(context)), false);
        bool[] states = [true, false];
        for (var index = 0; index < states.Length; index++)
        {
            var enabled = states[index];
            var expectedFormat = CaltFormat(enabled);
            view.SelectAll();
            view.SelectedText.Should().Be(CaltText, "the public formatting command must target the existing body text");
            view.ApplyTextEffectFormatting(format => format with { TextEffects = expectedFormat.TextEffects });
            var paragraph = view.Document.Blocks.OfType<Paragraph>().Should().ContainSingle().Which;
            var run = paragraph.Runs.Should().ContainSingle().Which;
            run.Formatting.Should().Be(expectedFormat, "only the requested contextual-alternate slot should change");
            view.Measure(new Size(816, 1200));
            view.Arrange(new Rect(0, 0, 816, 1200));
            var current = new Fixture(view.Document, paragraph, run, run.Formatting, CaltText, original.FontBytes);
            // Evidence is saved separately for each reached state. A failed ON comparison must not
            // be reported as exercising the later OFF state of this same warm loop.
            CheckCalt("warm-body-" + (index + 1) + "-" + enabled, current,
                Capture(context => view.Render(context)), enabled);
        }
    }, CancellationToken.None);

    [Fact]
    public Task ContextualAlternatesKeepRequiredNfdCompositionAndOptionalLigaturesSeparate() => Session.Dispatch(() =>
    {
        // This is a separate required-composition control, not a way to make the plain-body test
        // enter a shaped path. Standard/contextual ligatures stay explicitly off in both references.
        var fixture = Create(CaltText + " e\u0301 ffi", "build", CaltFormat(true));
        using var view = Layout(fixture.Document);
        var painted = CaptureBuild(view, fixture);
        AssertAuthoredState(fixture, painted);
        var (off, on) = CaltReferences("nfd-and-ligatures", fixture, painted);
        var accentStart = CaltText.Length + 1;
        on.Where(info => info.GlyphCluster == accentStart).Should().ContainSingle(
            "REFERENCE CONTROL: required composition must still compose the existing e+acute text element");
        on.Select(info => info.GlyphCluster).Should().NotContain(accentStart + 1);
        var ffiStart = fixture.Text.Length - 3;
        on.Where(info => info.GlyphCluster >= ffiStart).Should().HaveCount(3,
            "REFERENCE CONTROL: enabling contextual alternates must leave optional standard ligatures off");
        SaveCaltEvidence("nfd-and-ligatures", fixture, painted, off, on, true);
        AssertPhysicalGlyphs(painted, on);
        // Carlito's positive calt control does not establish a physical clig capability. The
        // portable four-combination test checks that these two independent policy tags stay separate.
    }, CancellationToken.None);

    [Theory]
    [InlineData("AV")]
    [InlineData("To")]
    public Task PlainBodyAuthoredKerningOnMatchesTypedPairAdvance(string text) => Session.Dispatch(() =>
    {
        var fixture = Create(text, "body", CaltFormat(null) with { KerningMinSizePt = 12d });
        using var view = Layout(fixture.Document);
        var painted = Capture(context => view.Render(context));
        AssertAuthoredState(fixture, painted);
        DocumentEmbeddedFontTests.Hash(fixture.FontBytes).Should().Be(CaltFontSha256);
        var off = ShapeBodyOptionalReference(painted, text, kerning: false, ligatures: false, contextualAlternates: false);
        var on = ShapeBodyOptionalReference(painted, text, kerning: true, ligatures: false, contextualAlternates: false);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
        Math.Abs(off.Sum(info => info.GlyphAdvance) - on.Sum(info => info.GlyphAdvance)).Should()
            .BeGreaterThan(0.001, "REFERENCE CONTROL: actual source-font kern0/kern1 must change pair advances");
        SaveEvidence("plain-body-authored-kern-" + text, fixture, painted, off, on, "kern on");
        AssertPhysicalGlyphs(painted, on);
    }, CancellationToken.None);

    [Fact]
    public Task PlainBodyCaltAndLigatureOnWithMultiGraphemeClusterKeepsWholeLegacyParagraph() => Session.Dispatch(() =>
    {
        const string text = "ffi";
        var fixture = Create(text, "body", CaltFormat(true) with { Ligatures = LigatureMode.Standard });
        using var view = Layout(fixture.Document);
        var painted = Capture(context => view.Render(context));
        AssertAuthoredState(fixture, painted);
        DocumentEmbeddedFontTests.Hash(fixture.FontBytes).Should().Be(CaltFontSha256);
        var off = ShapeBodyOptionalReference(painted, text, kerning: false, ligatures: false, contextualAlternates: true);
        var on = ShapeBodyOptionalReference(painted, text, kerning: false, ligatures: true, contextualAlternates: true);
        off.Should().HaveCount(text.Length).And.OnlyContain(info => info.GlyphIndex != 0);
        on.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Length.Should().BeLessThan(off.Length,
            "REFERENCE CONTROL: actual source-font liga1 must create a real multi-grapheme cluster");
        on.Select(info => info.GlyphCluster).Distinct().Count().Should().BeLessThan(text.Length);
        SaveEvidence("plain-body-multi-grapheme-fallback", fixture, painted, off, on,
            "whole legacy paragraph until a legal interior-caret policy is implemented");
        painted.Runs.Select(run => run.Text).Should().Equal(new string[] { "f", "f", "i" },
            "unsupported multi-grapheme clusters must decline the entire retained-line path without changing authored features");
        AssertAuthoredState(fixture, painted);
    }, CancellationToken.None);

    [Theory]
    [InlineData("underline")]
    [InlineData("strike")]
    [InlineData("hyperlink")]
    public Task PlainBodyOptionalFeatureDecorationsKeepWholeLegacyParagraph(string decoration) => Session.Dispatch(() =>
    {
        var format = CaltFormat(null) with
        {
            KerningMinSizePt = 12d,
            Underline = decoration == "underline",
            Strikethrough = decoration == "strike",
        };
        var fixture = Create("AV", "body", format);
        var url = decoration == "hyperlink" ? "https://example.invalid/body-feature-policy" : null;
        fixture.Run.HyperlinkUrl = url;
        using var view = Layout(fixture.Document);
        var painted = Capture(context => view.Render(context));
        AssertAuthoredState(fixture, painted);
        var off = ShapeBodyOptionalReference(painted, fixture.Text, kerning: false, ligatures: false, contextualAlternates: false);
        var on = ShapeBodyOptionalReference(painted, fixture.Text, kerning: true, ligatures: false, contextualAlternates: false);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
        Math.Abs(off.Sum(info => info.GlyphAdvance) - on.Sum(info => info.GlyphAdvance)).Should()
            .BeGreaterThan(0.001, "REFERENCE CONTROL: this source font must have real optional shaping to decline");
        SaveEvidence("plain-body-decoration-fallback-" + decoration, fixture, painted, off, on,
            "whole legacy paragraph until retained paint/PDF decoration metrics agree");
        painted.Runs.Select(run => run.Text).Should().Equal(new string[] { "A", "V" },
            "authored or hyperlink-synthesized decoration must decline the entire new plain retained-line path");
        fixture.Run.HyperlinkUrl.Should().Be(url);
        fixture.Run.Formatting.Underline.Should().Be(decoration == "underline");
        fixture.Run.Formatting.Strikethrough.Should().Be(decoration == "strike");
        AssertAuthoredState(fixture, painted);
    }, CancellationToken.None);

    private static GlyphInfo[] ShapeBodyOptionalReference(PaintSnapshot painted, string text,
        bool kerning, bool ligatures, bool contextualAlternates)
    {
        FontFeature[] features =
        [
            Feature("kern", kerning ? 1 : 0), Feature("liga", ligatures ? 1 : 0), Feature("clig", 0),
            Feature("hlig", 0), Feature("dlig", 0), Feature("calt", contextualAlternates ? 1 : 0),
        ];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            painted.Runs[0].Typeface, fontRenderingEmSize: EmDip, bidiLevel: 0,
            culture: CultureInfo.CurrentCulture, incrementalTabWidth: 0, letterSpacing: 0, fontFeatures: features));
        return shaped.ToArray();
    }

    private static RunFormatting CaltFormat(bool? enabled) => Format() with
    {
        Ligatures = LigatureMode.NoneExplicit,
        TextEffects = enabled is null ? null : new RunTextEffects
        {
            ContextualAlternates = $"<w14:cntxtAlts w14:val=\"{(enabled.Value ? "1" : "0")}\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
        },
    };

    private static void CheckCalt(string name, Fixture fixture, PaintSnapshot painted, bool expected, RunFormatting? request = null)
    {
        AssertAuthoredState(fixture, painted);
        var (off, on) = CaltReferences(name, fixture, painted);
        SaveCaltEvidence(name, fixture, painted, off, on, expected, request);
        AssertPhysicalGlyphs(painted, expected ? on : off);
    }

    private static (GlyphInfo[] Off, GlyphInfo[] On) CaltReferences(string name, Fixture fixture, PaintSnapshot painted)
    {
        DocumentEmbeddedFontTests.Hash(fixture.FontBytes).Should().Be(CaltFontSha256,
            "REFERENCE SETUP: this fixture must use the exact bundled Carlito face whose calt tables were inspected");
        var off = ShapeCaltReference(painted.Runs[0].Typeface, fixture.Text, false);
        var on = ShapeCaltReference(painted.Runs[0].Typeface, fixture.Text, true);
        SaveCaltReferenceObservation(name, fixture, off, on);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Select(info => info.GlyphIndex).Should().NotEqual(off.Select(info => info.GlyphIndex),
            "REFERENCE CONTROL: calt0/calt1 must produce an actual glyph substitution before classifying app behavior");
        return (off, on);
    }

    private static GlyphInfo[] ShapeCaltReference(GlyphTypeface face, string text, bool enabled)
    {
        // Independent public typed features; no production planner/feature-string parser and no
        // required ccmp/mark/mkmk/rlig/rclt masks. Advance equality is not used as a positive control.
        FontFeature[] features =
        [
            Feature("kern", 0), Feature("liga", 0), Feature("clig", 0), Feature("hlig", 0),
            Feature("dlig", 0), Feature("calt", enabled ? 1 : 0),
        ];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            face, fontRenderingEmSize: EmDip, bidiLevel: 0, culture: CultureInfo.CurrentCulture,
            incrementalTabWidth: 0, letterSpacing: 0, fontFeatures: features));
        return shaped.ToArray();
    }

    private static void SaveCaltReferenceObservation(string name, Fixture fixture, GlyphInfo[] off, GlyphInfo[] on)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WORD_FEATURE_EVIDENCE") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, "calt-reference-" + name + ".json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            sourceText = fixture.Text, sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            positiveControl = !on.Select(info => info.GlyphIndex).SequenceEqual(off.Select(info => info.GlyphIndex)),
            classification = "reference observation before app assertions; a non-positive control is setup, not product RED",
            referenceOff = off.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
            referenceOn = on.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
        }));
    }

    private static void SaveCaltEvidence(string name, Fixture fixture, PaintSnapshot painted,
        GlyphInfo[] off, GlyphInfo[] on, bool expected, RunFormatting? request = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WORD_FEATURE_EVIDENCE") is not { Length: > 0 } directory) return;
        var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        File.WriteAllBytes(Path.Combine(directory, "calt-" + name + ".json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            sourceText = fixture.Text, sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            authoredContextualAlternates = fixture.Format.TextEffects?.ContextualAlternates,
            resolvedContextualAlternates = resolved.TextEffects?.ContextualAlternates,
            previewRequest = request is not null,
            requestedContextualAlternates = request?.TextEffects?.ContextualAlternates,
            authoredLigatures = fixture.Format.Ligatures.ToString(), expectedContextualAlternates = expected,
            referenceControlReached = true, culture = CultureInfo.CurrentCulture.Name,
            actual = PhysicalGlyphs(painted),
            referenceOff = off.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
            referenceOn = on.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
        }));
    }
}
