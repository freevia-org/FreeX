using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using DrawingGroup = Avalonia.Media.DrawingGroup;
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
    public Task PlainBodyKerningOnDecorationsUseNativeShapingAndSavedPens(string decoration) =>
        CheckPlainFeatureDecoration(decoration, contextualAlternates: false);

    [Theory]
    [InlineData("underline")]
    [InlineData("strike")]
    public Task PlainBodyContextualAlternatesOnDecorationsUseNativeShapingAndSavedPens(string decoration) =>
        CheckPlainFeatureDecoration(decoration, contextualAlternates: true);

    private static Task CheckPlainFeatureDecoration(string decoration, bool contextualAlternates) => Session.Dispatch(() =>
    {
        var name = "plain-feature-decoration-" + (contextualAlternates ? "calt-" : "kern-") + decoration;
        var format = CaltFormat(contextualAlternates ? true : null) with
        {
            KerningMinSizePt = contextualAlternates ? null : 12d,
            Underline = decoration == "underline", Strikethrough = decoration == "strike",
        };
        var fixture = Create(contextualAlternates ? CaltText : "AV", "body", format);
        var url = decoration == "hyperlink" ? "https://example.invalid/body-feature-policy" : null;
        fixture.Run.HyperlinkUrl = url;
        var paragraphFormatting = fixture.Paragraph.Formatting;
        var styleId = fixture.Paragraph.StyleId;
        using var view = Layout(fixture.Document);
        var actual = CapturePlainDecoration(context => view.Render(context));
        AssertAuthoredState(fixture, actual.Paint);
        DocumentEmbeddedFontTests.Hash(fixture.FontBytes).Should().Be(CaltFontSha256);
        GlyphInfo[] off, on;
        if (contextualAlternates)
            (off, on) = CaltReferences(name, fixture, actual.Paint);
        else
        {
            off = ShapeBodyOptionalReference(actual.Paint, fixture.Text, kerning: false, ligatures: false, contextualAlternates: false);
            on = ShapeBodyOptionalReference(actual.Paint, fixture.Text, kerning: true, ligatures: false, contextualAlternates: false);
            off.Should().NotBeEmpty().And.OnlyContain(info => info.GlyphIndex != 0);
            on.Select(info => info.GlyphIndex).Should().Equal(off.Select(info => info.GlyphIndex));
            Math.Abs(off.Sum(info => info.GlyphAdvance) - on.Sum(info => info.GlyphAdvance)).Should().BeGreaterThan(0.001,
                "REFERENCE CONTROL: actual source-font kern0/kern1 must change the pair advance");
        }
        var native = CapturePlainNativeReference(fixture, decoration, contextualAlternates);
        AssertPhysicalGlyphs(native.Paint, on); // typed reference itself must implement the positive ON policy
        using var saved = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, saved).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(saved.ToArray());
        var page = pdf.GetPage(1);
        var savedPens = PlainSavedPens(page).ToArray();
        SaveEvidence(name, fixture, actual.Paint, off, on, "features ON and font-native decoration");
        SavePlainDecorationEvidence(name, fixture, actual, native, savedPens, saved.ToArray());

        // Preserve the model/URL/style controls before the desired application assertions.
        // A scalar painter copied faithfully by Save must not satisfy this feature-policy test.
        AssertAuthoredState(fixture, actual.Paint);
        fixture.Run.HyperlinkUrl.Should().Be(url);
        fixture.Run.Formatting.Underline.Should().Be(decoration == "underline");
        fixture.Run.Formatting.Strikethrough.Should().Be(decoration == "strike");
        fixture.Paragraph.Formatting.Should().BeSameAs(paragraphFormatting);
        fixture.Paragraph.StyleId.Should().Be(styleId);
        AssertPhysicalGlyphs(actual.Paint, on);
        actual.Paint.Runs.Select(run => run.Text).Should().Equal(new[] { fixture.Text },
            "the plain pair must actually use one retained native shaped run, not independent scalar draws");
        AssertPlainNativePens(actual, native);
        AssertPlainSavedGlyphsAndPens(fixture, actual, page, pdf, savedPens);
        if (url is not null)
            view.BuildPdfContent().Pages[0].LinkOverlays.Should().NotBeNull().And.ContainSingle(link => link.Uri == url);
        AssertAuthoredState(fixture, Capture(context => view.Render(context)));
        fixture.Run.HyperlinkUrl.Should().Be(url);
    }, CancellationToken.None);

    private sealed record PlainPen(double Left, double Right, double Y, double Width);
    private sealed record PlainDecorationPaint(PaintSnapshot Paint, PlainPen[] Pens, Rect[] Paper);

    private static PlainDecorationPaint CapturePlainDecoration(Action<DrawingContext> draw)
    {
        var pens = new List<PlainPen>(); var paper = new List<Rect>();
        // One Render invocation: the existing synchronous event observer copies live glyph
        // storage, then this inspector copies only geometry from that same recording.
        var painted = Capture(draw, InspectGeometry);
        return new(painted, pens.ToArray(), paper.ToArray());

        void InspectGeometry(DrawingGroup group)
        {
            foreach (var (drawing, transform) in Drawings(group, Matrix.Identity))
            {
                if (drawing is not GeometryDrawing { Geometry: { } geometry } shape) continue;
                if (shape.Brush is ISolidColorBrush background && background.Color == Colors.White)
                    paper.Add(geometry.Bounds.TransformToAABB(transform));
                var pen = shape.Pen;
                if (shape.Brush is not null || pen?.Brush is not ISolidColorBrush brush || brush.Color != Ink) continue;
                geometry.Bounds.Height.Should().Be(0);
                double.IsFinite(geometry.Bounds.Width).Should().BeTrue();
                geometry.Bounds.Width.Should().BeGreaterThanOrEqualTo(0);
                pen.LineCap.Should().Be(PenLineCap.Flat);
                (pen.DashStyle?.Dashes?.Count ?? 0).Should().Be(0);
                (pen.DashStyle?.Offset ?? 0).Should().Be(0);
                brush.Opacity.Should().Be(1);
                double.IsFinite(pen.Thickness).Should().BeTrue(); pen.Thickness.Should().BeGreaterThan(0);
                transform.M11.Should().Be(1); transform.M22.Should().Be(1); transform.M33.Should().Be(1);
                transform.M12.Should().Be(0); transform.M21.Should().Be(0);
                transform.M13.Should().Be(0); transform.M23.Should().Be(0);
                var left = geometry.Bounds.TopLeft.Transform(transform);
                var right = geometry.Bounds.TopRight.Transform(transform);
                double.IsFinite(left.X).Should().BeTrue(); double.IsFinite(left.Y).Should().BeTrue();
                double.IsFinite(right.X).Should().BeTrue(); double.IsFinite(right.Y).Should().BeTrue();
                if (geometry.Bounds.Width == 0) continue; // validated flat-cap no-op; no epsilon/minimum
                pens.Add(new(left.X, right.X, left.Y, pen.Thickness));
            }
        }
    }

    private static PlainDecorationPaint CapturePlainNativeReference(Fixture fixture, string decoration, bool calt)
    {
        // Independent public typed features and decorations on the identical physical source
        // face. Neither Build nor the production optional-feature planner supplies this oracle.
        var typeface = new Typeface(new FontFamily("avares://FreeW/Assets/Fonts/Carlito#Carlito"));
        FontManager.Current.TryGetGlyphTypeface(typeface, out var selected).Should().BeTrue();
        DocumentEmbeddedFontTests.FontHash(selected!).Should().Be(DocumentEmbeddedFontTests.Hash(fixture.FontBytes));
        var decorations = new TextDecorationCollection();
        foreach (var item in decoration == "strike" ? TextDecorations.Strikethrough : TextDecorations.Underline)
            decorations.Add(item);
        var properties = new GenericTextRunProperties(typeface, EmDip, textDecorations: decorations,
            foregroundBrush: new SolidColorBrush(Ink), cultureInfo: CultureInfo.CurrentCulture,
            fontFeatures: new FontFeatureCollection([
                Feature("kern", calt ? 0 : 1), Feature("calt", calt ? 1 : 0),
                Feature("liga", 0), Feature("clig", 0), Feature("hlig", 0), Feature("dlig", 0)]));
        using var cache = new TextRunCache();
        using var layout = new TextLayout(new TypedFeatureTextSource(fixture.Text, fixture.Text.Length, properties, properties),
            new GenericTextParagraphProperties(properties, textWrapping: TextWrapping.NoWrap), textRunCache: cache);
        return CapturePlainDecoration(context => layout.Draw(context, new Point()));
    }

    private static void AssertPlainNativePens(PlainDecorationPaint actual, PlainDecorationPaint reference)
    {
        var baseline = actual.Paint.Runs[0].Baseline;
        var expectedBaseline = reference.Paint.Runs[0].Baseline;
        reference.Pens.Should().NotBeEmpty("the positive typed reference must actually paint its decoration");
        actual.Pens.Should().HaveCount(reference.Pens.Length);
        foreach (var (paint, expected) in actual.Pens.Zip(reference.Pens))
        {
            (paint.Left - baseline.X).Should().BeApproximately(expected.Left - expectedBaseline.X, 0.001);
            (paint.Right - baseline.X).Should().BeApproximately(expected.Right - expectedBaseline.X, 0.001);
            (paint.Y - baseline.Y).Should().BeApproximately(expected.Y - expectedBaseline.Y, 0.001);
            paint.Width.Should().BeApproximately(expected.Width, 0.001);
        }
    }

    private static IEnumerable<PlainPen> PlainSavedPens(Page page)
    {
        foreach (var path in page.ExperimentalAccess.Paths.Where(path => path.IsStroked))
        {
            if (path.StrokeColor is not { } color) continue;
            var (red, green, blue) = color.ToRGBValues();
            if (Math.Abs(red - Ink.R / 255d) > 0.002 || Math.Abs(green - Ink.G / 255d) > 0.002
                || Math.Abs(blue - Ink.B / 255d) > 0.002) continue;
            path.IsFilled.Should().BeFalse();
            path.LineCapStyle.Should().Be(UglyToad.PdfPig.Graphics.Core.LineCapStyle.Butt);
            (path.LineDashPattern?.Array.Count ?? 0).Should().Be(0);
            foreach (var command in path.SelectMany(subpath => subpath.Commands))
            {
                if (command is PdfSubpath.Move) continue;
                var line = command.Should().BeOfType<PdfSubpath.Line>().Which;
                line.From.Y.Should().BeApproximately(line.To.Y, 0.001);
                yield return new(Math.Min(line.From.X, line.To.X), Math.Max(line.From.X, line.To.X),
                    line.From.Y, (double)path.LineWidth);
            }
        }
    }

    private static void AssertPlainSavedGlyphsAndPens(Fixture fixture, PlainDecorationPaint actual,
        Page page, PdfDocument pdf, PlainPen[] savedPens)
    {
        const double dipPerPoint = 4d / 3;
        var paper = actual.Paper.Should().ContainSingle(rect =>
            Math.Abs(rect.Width - fixture.Document.Page.WidthPt * dipPerPoint) < 0.001
            && Math.Abs(rect.Height - fixture.Document.Page.HeightPt * dipPerPoint) < 0.001).Which;
        var physical = PhysicalGlyphs(actual.Paint);
        var saved = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        saved.Should().HaveCount(physical.Length);
        page.Letters.Should().HaveCount(physical.Length);
        PlainSelectableText(page).Should().Be(fixture.Text);
        using var sourceData = SKData.CreateCopy(fixture.FontBytes);
        using var sourceFace = SKTypeface.FromData(sourceData);
        using var sourceFont = new SKFont(sourceFace, (float)EmDip);
        for (var index = 0; index < physical.Length; index++)
        {
            page.Letters[index].StartBaseLine.X.Should().BeApproximately((physical[index].X - paper.X) / dipPerPoint, 0.02);
            page.Letters[index].StartBaseLine.Y.Should().BeApproximately(
                fixture.Document.Page.HeightPt - (physical[index].Y - paper.Y) / dipPerPoint, 0.02);
            saved[index].Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var subsetData = SKData.CreateCopy(saved[index].Font.EmbeddedTrueTypeProgram!);
            using var subsetFace = SKTypeface.FromData(subsetData);
            using var subsetFont = new SKFont(subsetFace, (float)EmDip);
            using var expected = sourceFont.GetGlyphPath(physical[index].Gid);
            using var observed = subsetFont.GetGlyphPath(saved[index].Gid);
            expected.Should().NotBeNull(); observed.Should().NotBeNull();
            observed!.ToSvgPathData().Should().Be(expected!.ToSvgPathData());
        }
        actual.Pens.Should().NotBeEmpty();
        savedPens.Should().HaveCount(actual.Pens.Length);
        foreach (var (paint, savedPen) in actual.Pens.Zip(savedPens))
        {
            savedPen.Left.Should().BeApproximately((paint.Left - paper.X) / dipPerPoint, 0.02);
            savedPen.Right.Should().BeApproximately((paint.Right - paper.X) / dipPerPoint, 0.02);
            savedPen.Y.Should().BeApproximately(fixture.Document.Page.HeightPt - (paint.Y - paper.Y) / dipPerPoint, 0.02);
            savedPen.Width.Should().BeApproximately(paint.Width / dipPerPoint, 0.02);
        }
    }

    private static string PlainSelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var item in PlainOutermostReplacements(page.GetMarkedContents()))
        {
            var letters = item.Letters.ToArray(); letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++)
                replacements[letters[index]] = index == 0 ? item.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
    }

    private static IEnumerable<MarkedContentElement> PlainOutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var item in elements)
            if (item.ActualText is not null) yield return item;
            else foreach (var child in PlainOutermostReplacements(item.Children)) yield return child;
    }

    private static void SavePlainDecorationEvidence(string name, Fixture fixture, PlainDecorationPaint actual,
        PlainDecorationPaint reference, PlainPen[] savedPens, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WORD_FEATURE_EVIDENCE") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        File.WriteAllBytes(Path.Combine(directory, name + "-pens.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            fixture.Text, sourceFontSHA256 = DocumentEmbeddedFontTests.Hash(fixture.FontBytes),
            sourceUrl = fixture.Run.HyperlinkUrl, sourceStyle = fixture.Paragraph.StyleId,
            actualGlyphs = PhysicalGlyphs(actual.Paint), typedOnGlyphs = PhysicalGlyphs(reference.Paint),
            actualPensDip = actual.Pens, typedOnPensDip = reference.Pens, savedPensPt = savedPens,
            actualRunTexts = actual.Paint.Runs.Select(run => run.Text).ToArray(),
            qualification = "Observations saved before desired app assertions; scalar paint copied by Save is insufficient without matching the independent positive ON references.",
        }));
    }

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
