using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed partial class WordOptionalFontFeaturePolicyTests
{
    private const double EmDip = 16;
    private static readonly Color Ink = Color.Parse("#602B80");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(null, false)]
    [InlineData(0d, false)]
    [InlineData(20d, false)]
    [InlineData(12d, true)]
    [InlineData(8d, true)]
    public Task BuildHonorsEffectiveKerningPolicy(double? threshold, bool enabled) => Session.Dispatch(() =>
    {
        // Zero is FreeW's existing model/WPF reset convention. This is not a raw w:kern=0
        // roundtrip fixture or a claim that Word's treatment of that XML value was measured.
        var fixture = Create("AV", "build", Format() with { KerningMinSizePt = threshold });
        using var view = Layout(fixture.Document);
        CheckKerning("build-" + ThresholdName(threshold), fixture, CaptureBuild(view, fixture), enabled);
    }, CancellationToken.None);

    [Fact]
    public Task PublicBodyPaintKeepsKerningOffWhenNoThresholdIsInherited() => Session.Dispatch(() =>
    {
        var fixture = Create("AV", "body", Format());
        using var view = Layout(fixture.Document);
        CheckKerning("body-unset", fixture, Capture(context => view.Render(context)), false);
    }, CancellationToken.None);

    [Theory]
    [InlineData("header", null, false)]
    [InlineData("header", 12d, true)]
    [InlineData("footer", null, false)]
    [InlineData("footer", 12d, true)]
    public Task PublicStoryPaintHonorsEffectiveKerningPolicy(
        string surface, double? threshold, bool enabled) => Session.Dispatch(() =>
    {
        var fixture = Create("AV", surface, Format() with { KerningMinSizePt = threshold });
        using var view = Layout(fixture.Document);
        CheckKerning(surface + "-" + ThresholdName(threshold), fixture,
            Capture(context => view.Render(context)), enabled);
    }, CancellationToken.None);

    [Theory]
    [InlineData(LigatureMode.None, false)]
    [InlineData(LigatureMode.NoneExplicit, false)]
    [InlineData(LigatureMode.Standard, true)]
    public Task BuildHonorsResolvedWordLigatureChoice(LigatureMode mode, bool enabled) => Session.Dispatch(() =>
    {
        // An explicitly enabled kern threshold holds kerning constant while this test changes liga.
        var fixture = Create("ffi", "build", Format() with { KerningMinSizePt = 12, Ligatures = mode });
        using var view = Layout(fixture.Document);
        CheckLigatures("build-" + mode, fixture, CaptureBuild(view, fixture), enabled);
    }, CancellationToken.None);

    [Theory]
    [InlineData(LigatureMode.NoneExplicit, false)]
    [InlineData(LigatureMode.Standard, true)]
    public Task PublicHeaderPaintHonorsResolvedWordLigatureChoice(LigatureMode mode, bool enabled) => Session.Dispatch(() =>
    {
        var fixture = Create("ffi", "header", Format() with { KerningMinSizePt = 12, Ligatures = mode });
        using var view = Layout(fixture.Document);
        CheckLigatures("header-" + mode, fixture, Capture(context => view.Render(context)), enabled);
    }, CancellationToken.None);

    [Theory]
    [InlineData("build")]
    [InlineData("body")]
    [InlineData("header")]
    [InlineData("footer")]
    public Task OptionalFeaturesOffKeepsRequiredCombiningCompositionAndOriginalUnicode(string surface) => Session.Dispatch(() =>
    {
        var fixture = Create("e\u0301", surface,
            Format() with { KerningMinSizePt = 0, Ligatures = LigatureMode.NoneExplicit });
        using var view = Layout(fixture.Document);
        var painted = surface == "build" ? CaptureBuild(view, fixture) : Capture(context => view.Render(context));
        AssertAuthoredState(fixture, painted);
        var reference = ShapeReference(painted, fixture.Text, kern: false, standardLigatures: false);
        reference.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        reference.Select(info => info.GlyphCluster).Distinct().Should().ContainSingle(
            "REFERENCE CONTROL: optional Latin features must leave the authored combining element intact");
        reference.Should().ContainSingle("REFERENCE CONTROL: this tracked face composes the Latin accent");
        SaveEvidence("composition-" + surface, fixture, painted, reference, reference, "optional off");
        AssertPhysicalGlyphs(painted, reference);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public Task PublicHeaderUsesInheritedThresholdAndModelZeroOverride(bool directZero, bool enabled) => Session.Dispatch(() =>
    {
        var fixture = Create("AV", "header", Format() with { KerningMinSizePt = directZero ? 0 : null },
            (document, paragraph) =>
            {
                AddPolicyStyles(document, kerning: 8, ligatures: LigatureMode.None);
                paragraph.StyleId = "PolicyDerived";
            });
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        effective.KerningMinSizePt.Should().Be(directZero ? 0 : 8);
        effective.FontSizePt.Should().Be(12);
        using var view = Layout(fixture.Document);
        CheckKerning("header-cascade-" + directZero, fixture, Capture(context => view.Render(context)), enabled);
    }, CancellationToken.None);

    [Fact]
    public Task PublicHeaderExplicitNoneOverridesInheritedStandardLigatures() => Session.Dispatch(() =>
    {
        var fixture = Create("ffi", "header",
            Format() with { KerningMinSizePt = 12, Ligatures = LigatureMode.NoneExplicit },
            (document, paragraph) =>
            {
                AddPolicyStyles(document, kerning: 12, ligatures: LigatureMode.Standard);
                paragraph.StyleId = "PolicyDerived";
            });
        var effective = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        effective.Ligatures.Should().Be(LigatureMode.NoneExplicit);
        effective.KerningMinSizePt.Should().Be(12);
        using var view = Layout(fixture.Document);
        CheckLigatures("header-cascade-none", fixture, Capture(context => view.Render(context)), false);
    }, CancellationToken.None);

    [Fact]
    public Task BuildPreviewFeatureChangesDoNotReuseAWarmedKerningChoice() => Session.Dispatch(() =>
    {
        var fixture = Create("AV", "build", Format());
        using var view = Layout(fixture.Document);
        (double? Threshold, bool Enabled)[] states = [(12, true), (0, false), (8, true), (null, false)];
        for (var index = 0; index < states.Length; index++)
        {
            var request = fixture.Format with { KerningMinSizePt = states[index].Threshold };
            var painted = Capture(context => context.DrawText(view.Build(fixture.Text, request), new Point()));
            CheckKerning("warm-" + index, fixture, painted, states[index].Enabled, request);
        }
    }, CancellationToken.None);

    [Fact]
    public Task BuildPreviewFeatureChangesDoNotReuseAWarmedLigatureChoice() => Session.Dispatch(() =>
    {
        var fixture = Create("ffi", "build", Format() with { KerningMinSizePt = 12 });
        using var view = Layout(fixture.Document);
        (LigatureMode Mode, bool Enabled)[] states =
            [(LigatureMode.Standard, true), (LigatureMode.NoneExplicit, false),
                (LigatureMode.Standard, true), (LigatureMode.None, false)];
        for (var index = 0; index < states.Length; index++)
        {
            var request = fixture.Format with { Ligatures = states[index].Mode };
            var painted = Capture(context => context.DrawText(view.Build(fixture.Text, request), new Point()));
            CheckLigatures("warm-" + index, fixture, painted, states[index].Enabled, request);
        }
    }, CancellationToken.None);

    private static void CheckKerning(string name, Fixture fixture, PaintSnapshot painted, bool enabled,
        RunFormatting? request = null)
    {
        AssertAuthoredState(fixture, painted);
        var off = ShapeReference(painted, fixture.Text, kern: false, standardLigatures: false);
        var on = ShapeReference(painted, fixture.Text, kern: true, standardLigatures: false);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex),
            "REFERENCE CONTROL: this pair probe must change positioning rather than substitute glyphs");
        Math.Abs(off.Sum(info => info.GlyphAdvance) - on.Sum(info => info.GlyphAdvance)).Should()
            .BeGreaterThan(0.001, "REFERENCE CONTROL: the tracked face must expose a measurable kern on/off pair");
        SaveEvidence("kern-" + name, fixture, painted, off, on, enabled ? "kern on" : "kern off", request);
        AssertPhysicalGlyphs(painted, enabled ? on : off);
    }

    private static void CheckLigatures(string name, Fixture fixture, PaintSnapshot painted, bool enabled,
        RunFormatting? request = null)
    {
        AssertAuthoredState(fixture, painted);
        var off = ShapeReference(painted, fixture.Text, kern: true, standardLigatures: false);
        var on = ShapeReference(painted, fixture.Text, kern: true, standardLigatures: true);
        off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        on.Length.Should().BeLessThan(off.Length,
            "REFERENCE CONTROL: the tracked face must provide a positive standard-ligature substitution");
        SaveEvidence("liga-" + name, fixture, painted, off, on, enabled ? "standard liga on" : "optional liga off", request);
        AssertPhysicalGlyphs(painted, enabled ? on : off);
    }

    private static GlyphInfo[] ShapeReference(PaintSnapshot painted, string text, bool kern, bool standardLigatures)
    {
        // Independent, typed public API: no production planner, feature parser or Build-derived widths.
        // Required ccmp/mark/mkmk/rlig and script shaping remain at the shaper's normal settings.
        FontFeature[] features =
        [
            Feature("kern", kern ? 1 : 0), Feature("liga", standardLigatures ? 1 : 0),
            Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0),
        ];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            painted.Runs[0].Typeface, fontRenderingEmSize: EmDip, bidiLevel: 0,
            culture: CultureInfo.CurrentCulture, incrementalTabWidth: 0, letterSpacing: 0, fontFeatures: features));
        return shaped.ToArray();
    }

    private static FontFeature Feature(string tag, int value) => new()
        { Tag = tag, Value = value, Start = 0, End = int.MaxValue };

    private static void AssertPhysicalGlyphs(PaintSnapshot painted, GlyphInfo[] expected)
    {
        var actual = PhysicalGlyphs(painted);
        actual.Select(info => info.Gid).Should().Equal(expected.Select(info => info.GlyphIndex),
            "the effective optional-feature policy must determine the actual glyph sequence");
        var referenceX = 0d;
        var firstExpectedX = expected[0].GlyphOffset.X;
        var firstExpectedY = expected[0].GlyphOffset.Y;
        for (var index = 0; index < expected.Length; index++)
        {
            actual[index].Advance.Should().BeApproximately(expected[index].GlyphAdvance, 0.001);
            (actual[index].X - actual[0].X).Should().BeApproximately(
                referenceX + expected[index].GlyphOffset.X - firstExpectedX, 0.001);
            (actual[index].Y - actual[0].Y).Should().BeApproximately(
                expected[index].GlyphOffset.Y - firstExpectedY, 0.001);
            referenceX += expected[index].GlyphAdvance;
        }
    }

    private static RunFormatting Format() => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };

    private static Fixture Create(string text, string surface, RunFormatting format,
        Action<TextDocument, Paragraph>? configure = null)
    {
        // Recover the genuine document font through DOCX first. Author feature properties afterward:
        // explicit-zero persistence is a separate serializer issue, not this renderer-policy fixture.
        var document = DocumentEmbeddedFontTests.Reopen(DocumentEmbeddedFontTests.Document());
        document.Blocks.Clear(); document.Styles.Clear(); document.DefaultRun = RunFormatting.Default;
        var paragraph = new Paragraph(); var run = new Run(text, format); paragraph.Runs.Add(run);
        configure?.Invoke(document, paragraph);
        if (surface is "header" or "footer")
        {
            document.Blocks.Add(new Paragraph());
            var story = HeaderFooter.FromOrderedBlocks([paragraph]);
            if (surface == "header") document.Header = story; else document.Footer = story;
        }
        else document.Blocks.Add(paragraph);
        return new(document, paragraph, run, format, text,
            DocumentEmbeddedFontTests.FontBytes(document, false).ToArray());
    }

    private static void AddPolicyStyles(TextDocument document, double kerning, LigatureMode ligatures)
    {
        document.DefaultRun = Format() with { KerningMinSizePt = 20 };
        document.Styles["PolicyBase"] = new DocumentStyle
            { Id = "PolicyBase", Name = "PolicyBase", Run = Format() with { KerningMinSizePt = kerning, Ligatures = ligatures } };
        document.Styles["PolicyDerived"] = new DocumentStyle
            { Id = "PolicyDerived", Name = "PolicyDerived", BasedOnStyleId = "PolicyBase" };
    }

    private static DocumentView Layout(TextDocument document)
    {
        var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        return view;
    }

    private static PaintSnapshot CaptureBuild(DocumentView view, Fixture fixture) =>
        Capture(context => context.DrawText(view.Build(fixture.Text, fixture.Format), new Point()));

    private sealed record Fixture(TextDocument Document, Paragraph Paragraph, Run Run,
        RunFormatting Format, string Text, byte[] FontBytes);
    private sealed record PaintedRun(string Text, GlyphInfo[] Glyphs, double EmSize,
        Point Baseline, GlyphTypeface Typeface, byte[] FontBytes);
    private sealed record PaintSnapshot(PaintedRun[] Runs)
    {
        public string Text => string.Concat(Runs.Select(run => run.Text));
    }
    private sealed record PhysicalGlyph(ushort Gid, double Advance, double X, double Y);

    private static PaintSnapshot Capture(Action<DrawingContext> draw, Action<DrawingGroup>? inspectDrawing = null)
    {
        var captured = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush || brush.Color != Ink) return;
            glyph.GlyphTypeface.PlatformTypeface.TryGetStream(out var stream).Should().BeTrue();
            using (stream) using (var copy = new MemoryStream())
            {
                stream!.CopyTo(copy);
                captured[node] = new(glyph.Characters.Span.ToString(), glyph.GlyphInfos.ToArray(),
                    glyph.FontRenderingEmSize, glyph.BaselineOrigin, glyph.GlyphTypeface, copy.ToArray());
            }
        }))
        {
            using var context = drawing.Open(); draw(context);
        }
        var runs = Drawings(drawing, Matrix.Identity)
            .Where(item => item.Drawing is GlyphRunDrawing glyph && captured.ContainsKey(glyph))
            .Select(item =>
            {
                item.Transform.M11.Should().Be(1); item.Transform.M22.Should().Be(1);
                item.Transform.M12.Should().Be(0); item.Transform.M21.Should().Be(0);
                var run = captured[(GlyphRunDrawing)item.Drawing];
                return run with { Baseline = run.Baseline.Transform(item.Transform) };
            }).ToArray();
        runs.Should().NotBeEmpty("the public normal renderer must actually paint the fixture text");
        // Glyph values were copied synchronously by the property-event observer above.
        // Optional geometry inspectors must not replay or retain borrowed glyph drawings.
        inspectDrawing?.Invoke(drawing);
        return new(runs);
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static PhysicalGlyph[] PhysicalGlyphs(PaintSnapshot painted) => painted.Runs.SelectMany(run =>
    {
        var advance = 0d;
        return run.Glyphs.Select(info =>
        {
            var result = new PhysicalGlyph(info.GlyphIndex, info.GlyphAdvance,
                run.Baseline.X + advance + info.GlyphOffset.X, run.Baseline.Y + info.GlyphOffset.Y);
            advance += info.GlyphAdvance;
            return result;
        }).ToArray();
    }).ToArray();

    private static void AssertAuthoredState(Fixture fixture, PaintSnapshot painted)
    {
        painted.Text.Should().Be(fixture.Text);
        painted.Runs.Should().OnlyContain(run => run.EmSize == EmDip);
        painted.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes)
            == DocumentEmbeddedFontTests.Hash(fixture.FontBytes), "reference and production must use the exact authored font");
        painted.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
        fixture.Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(fixture.Run);
        fixture.Run.Text.Should().Be(fixture.Text);
        fixture.Run.Formatting.Should().BeSameAs(fixture.Format);
        DocumentEmbeddedFontTests.FontBytes(fixture.Document, false).Should().Equal(fixture.FontBytes);
    }

    private static string ThresholdName(double? threshold) => threshold?.ToString(CultureInfo.InvariantCulture) ?? "unset";

    private static void SaveEvidence(string name, Fixture fixture, PaintSnapshot painted,
        GlyphInfo[] off, GlyphInfo[] on, string expectedPolicy, RunFormatting? request = null)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WORD_FEATURE_EVIDENCE") is not { Length: > 0 } directory) return;
        var resolved = DocumentRunFormattingResolver.Resolve(fixture.Document, fixture.Paragraph, fixture.Run);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            sourceText = fixture.Text, expectedPolicy,
            sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            authoredKerning = fixture.Format.KerningMinSizePt, authoredLigatures = fixture.Format.Ligatures.ToString(),
            resolvedKerning = resolved.KerningMinSizePt, resolvedLigatures = resolved.Ligatures.ToString(),
            requestedKerning = (request ?? fixture.Format).KerningMinSizePt,
            requestedLigatures = (request ?? fixture.Format).Ligatures.ToString(), culture = CultureInfo.CurrentCulture.Name,
            actual = PhysicalGlyphs(painted),
            referenceOff = off.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
            referenceOn = on.Select(info => new { info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance, info.GlyphOffset }).ToArray(),
        });
        File.WriteAllBytes(Path.Combine(directory, name + ".json"), bytes);
    }
}
