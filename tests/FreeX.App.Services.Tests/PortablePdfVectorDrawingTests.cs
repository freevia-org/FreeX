using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Services.Tests;

public sealed class PortablePdfVectorDrawingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PlainShapeTextPdfHonorsUnderlineAndPrintColor(bool underline, bool blackAndWhite)
    {
        var workbook = new Workbook { Name = "ShapeUnderline.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.PrintBlackAndWhite = blackAndWhite;
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 220, Height = 100,
            Kind = DrawingShapeKind.Rectangle, ShapeText = "Underlined shape", ShapeTextUnderline = underline,
            ShapeTextColor = new CellColor(12, 34, 56), ShapeTextHAlign = DrawingShapeTextHAlign.Center,
            RotationDegrees = 30
        });
        var clip = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfClipGroup>().SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>()).Single(c => c.Ops.OfType<PdfText>().Any(t => t.Text == "Underlined shape"));
        var text = clip.Ops.OfType<PdfText>().Single();
        var lines = clip.Ops.OfType<PdfLine>().ToArray();
        lines.Should().HaveCount(underline ? 1 : 0);
        if (underline)
        {
            lines[0].Color.Should().Be(blackAndWhite ? PdfColor.Black : new PdfColor(12, 34, 56));
            lines[0].X1.Should().Be(text.X);
            lines[0].X2.Should().BeGreaterThan(text.X);
            lines[0].Y1.Should().BeLessThan(text.Y);
        }
    }

    [Theory]
    [InlineData(DrawingShapeEffectPreset.Shadow, PdfEffectKind.Shadow)]
    [InlineData(DrawingShapeEffectPreset.Glow, PdfEffectKind.Glow)]
    [InlineData(DrawingShapeEffectPreset.SoftEdges, PdfEffectKind.SoftEdge)]
    [InlineData(DrawingShapeEffectPreset.Reflection, PdfEffectKind.Reflection)]
    [InlineData(DrawingShapeEffectPreset.Bevel, PdfEffectKind.Bevel)]
    [InlineData(DrawingShapeEffectPreset.ThreeDRotation, PdfEffectKind.Shadow)]
    public void ShapePdfIncludesAuthoredEffects(DrawingShapeEffectPreset preset, PdfEffectKind expected)
    {
        var workbook = new Workbook { Name = "Effects.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 160, Height = 80,
            Kind = DrawingShapeKind.Rectangle, FillColor = new CellColor(210, 40, 30), EffectPreset = preset
        };
        sheet.DrawingShapes.Add(shape);
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var effects = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfEffectGroup>()).ToArray();
        effects.Should().ContainSingle(effect => effect.Kind == expected);
        effects.Single().Ops.Should().NotBeEmpty();
        var portable = PortablePdfWriter.WriteToBytes(document);
        portable.Should().NotBeEmpty();

        using var rendered = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        rendered.Should().NotBeNull();
        shape.EffectPreset = DrawingShapeEffectPreset.None;
        var plain = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        PortablePdfWriter.WriteToBytes(plain).SequenceEqual(portable).Should().BeFalse();
        using var plainBitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(plain, dpi: 72).Single());
        rendered!.Pixels.Zip(plainBitmap!.Pixels).Count(pair => pair.First != pair.Second)
            .Should().BeGreaterThan(0, "the effect should be visible in the rasterized page");
    }

    [Fact]
    public void WordArtPdfUsesShapedArabicClusters()
    {
        const string arabic = "سلام";
        // The Linux no-dependencies Skia build does not necessarily enumerate system
        // fonts. Load the CI-provisioned face directly there.
        using var typeface = (OperatingSystem.IsLinux()
            ? SKTypeface.FromFile("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")
            : SKFontManager.Default.MatchCharacter("Arial", 'س'))
            ?? throw new InvalidOperationException("An Arabic-capable system font is required for this shaping test.");
        using var font = new SKFont(typeface, 24);
        var nominalGlyphs = font.GetGlyphs(arabic);
        nominalGlyphs.Should().HaveCount(arabic.Length);
        nominalGlyphs.Should().OnlyContain(glyph => glyph != 0,
            "the selected font must cover every Arabic character");
        var clusters = SkiaTextClusterShaper.Shape(arabic, typeface, 24);
        clusters.Should().NotBeEmpty();
        var shaped = clusters.SelectMany(cluster => cluster.Glyphs).Select(glyph => glyph.GlyphId).ToArray();
        shaped.Should().NotBeEmpty();
        shaped.SequenceEqual(nominalGlyphs.Reverse()).Should().BeFalse(
            "Arabic joining requires contextual glyphs");
        clusters.Sum(cluster => cluster.Width).Should().BeGreaterThan(0);

        var workbook = new Workbook { Name = "Shaping.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = arabic,
            WarpPreset = "textWave1", ShapeTextColor = new CellColor(230, 0, 0),
            ShapeTextDocument = new DrawingShapeTextDocument([
                new DrawingShapeTextParagraph([
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, arabic,
                        style: new DrawingShapeTextRunStyle(FontFamily: typeface.FamilyName))
                ])
            ])
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new ShapingMeasurer(typeface));
        var glyphs = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfText>())
            .Where(text => text.Glyphs is { Count: > 0 }).ToArray();
        glyphs.Should().NotBeEmpty();
        glyphs.SelectMany(text => text.Glyphs!).Select(glyph => glyph.GlyphId).Should().Equal(shaped);
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap!.Pixels.Count(pixel => pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100).Should().BeGreaterThan(30);
    }

    private sealed class ShapingMeasurer(SKTypeface typeface) :
        FreeX.App.Presentation.Text.ITextMeasurer, IPdfTextClusterShaper
    {
        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? family, double size, bool bold, bool italic)
        {
            using var font = new SKFont(typeface, (float)size);
            return new(font.MeasureText(text ?? string.Empty), size * 1.2);
        }

        public IReadOnlyList<PdfTextCluster> ShapeClusters(string text, string? family, PdfFontFace face, double size) =>
            SkiaTextClusterShaper.Shape(text, typeface, size);
    }

    [Theory]
    [InlineData(10000)]
    [InlineData(-10000)]
    public void BuildWithPageSetup_WordArtWaveHorizontalGuideReachesPdf(int offset)
    {
        var workbook = new Workbook { Name = "Wave.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = "   H   ",
            WarpPreset = "textWave1", ShapeTextColor = new CellColor(230, 0, 0),
            WarpAdjustValues = [new DrawingShapeAdjustValue("adj1", "val 0"),
                new DrawingShapeAdjustValue("adj2", $"val {offset}")]
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var glyph = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfText>()).Single(text => text.Text == "H");
        Math.Sign(glyph.HorizontalShear).Should().Be(-Math.Sign(offset));
        glyph.HorizontalScale.Should().BeGreaterThan(0);
        var pdf = System.Text.Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(document));
        pdf.Should().Contain(" Tm");
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        var plain = new PdfContentDocument([new PdfContentPage(document.Pages.Single().WidthPoints,
            document.Pages.Single().HeightPoints, [glyph with { HorizontalShear = 0 }])]);
        using var plainBitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(plain, dpi: 72).Single());
        double Center(SKBitmap image, int top, int bottom)
        {
            var xs = new List<int>();
            for (var y = top; y < bottom; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100) xs.Add(x);
            }
            return xs.Average();
        }
        // Compare upper and lower portions of the printed shape, using its baseline and font size.
        var baseline = (int)Math.Round(document.Pages.Single().HeightPoints - glyph.Y);
        var size = (int)Math.Round(glyph.FontSize);
        double Shift(SKBitmap image) => Center(image, baseline - size / 4, baseline - size / 8) -
                    Center(image, baseline - 3 * size / 4, baseline - 5 * size / 8);
        var shift = Shift(bitmap!) - Shift(plainBitmap!);
        (shift * Math.Sign(offset)).Should().BeGreaterThan(1);
    }

    [Fact]
    public void SkiaWordArtTextRendersGradientAcrossGlyphs()
    {
        var text = new PdfText(20, 20, 36, PdfFontFace.Bold, new PdfColor(255, 0, 0), "MMMM")
        {
            FillGradient = new PdfLinearGradient(20, 20, 150, 20,
                [new PdfGradientStop(0, new PdfColor(255, 0, 0)), new PdfGradientStop(1, new PdfColor(0, 0, 255))]),
            StrokeColor = new PdfColor(0, 0, 0), StrokeWidth = 0.5
        };
        var document = new PdfContentDocument([new PdfContentPage(200, 80, [text])]);
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap.Should().NotBeNull();
        var red = 0;
        var blue = 0;
        for (var y = 0; y < bitmap!.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (x < 55 && pixel.Red > 150 && pixel.Red > pixel.Blue + 60 && pixel.Green < 100) red++;
            if (x > 110 && pixel.Blue > 150 && pixel.Blue > pixel.Red + 60 && pixel.Green < 100) blue++;
        }
        red.Should().BeGreaterThan(20);
        blue.Should().BeGreaterThan(20);
    }

    [Theory]
    [InlineData("textSlantUp")]
    [InlineData("textSlantDown")]
    [InlineData("textInflate")]
    [InlineData("textDeflate")]
    [InlineData("textInflateTop")]
    [InlineData("textInflateBottom")]
    [InlineData("textDeflateTop")]
    [InlineData("textDeflateBottom")]
    [InlineData("textTriangle")]
    [InlineData("textTriangleInverted")]
    [InlineData("textChevron")]
    [InlineData("textChevronInverted")]
    [InlineData("textFadeRight")]
    [InlineData("textFadeLeft")]
    [InlineData("textFadeUp")]
    [InlineData("textFadeDown")]
    [InlineData("textCurveUp")]
    [InlineData("textCurveDown")]
    [InlineData("textCanUp")]
    [InlineData("textCanDown")]
    [InlineData("textCascadeUp")]
    [InlineData("textCascadeDown")]
    [InlineData("textStop")]
    [InlineData("textWave1")]
    [InlineData("textWave2")]
    [InlineData("textDoubleWave1")]
    [InlineData("textWave4")]
    [InlineData("textInflateCustom")]
    [InlineData("textWaveCustom")]
    [InlineData("textFadeUpCustom")]
    public void BuildWithPageSetup_WordArtEnvelopeVariesGlyphHeightOrPosition(string preset)
    {
        var customGuide = preset is "textInflateCustom" or "textWaveCustom" or "textFadeUpCustom";
        var customWave = preset == "textWaveCustom";
        var customFade = preset == "textFadeUpCustom";
        if (customGuide) preset = customWave ? "textWave1" : customFade ? "textFadeUp" : "textInflate";
        var workbook = new Workbook { Name = "Envelope.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = "MMMMMMMMMM",
            WarpPreset = preset, ShapeTextColor = new CellColor(230, 0, 0),
            WarpAdjustValues = customGuide
                ? [new DrawingShapeAdjustValue(customWave ? "adj1" : "adj", "val 0")] : null
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var groups = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .Where(group => group.Ops.OfType<PdfText>().Any()).ToArray();
        groups.Should().HaveCount(10);
        var glyphs = groups.SelectMany(group => group.Ops.OfType<PdfText>()).ToArray();
        if (!customGuide && preset is not ("textFadeUp" or "textFadeDown"))
            glyphs.Select(glyph => glyph.Y).Distinct().Count().Should().BeGreaterThan(2);
        if (customGuide)
            glyphs.Select(glyph => glyph.FontSize).Distinct().Should().ContainSingle();
        else if (preset.StartsWith("textInflate", StringComparison.Ordinal) || preset.StartsWith("textDeflate", StringComparison.Ordinal))
        {
            var edge = glyphs[0].FontSize;
            var center = glyphs[4].FontSize;
            if (preset.StartsWith("textInflate", StringComparison.Ordinal)) center.Should().BeGreaterThan(edge);
            else center.Should().BeLessThan(edge);
        }
        else if (preset.StartsWith("textTriangle", StringComparison.Ordinal))
            glyphs[4].FontSize.Should().BeGreaterThan(glyphs[0].FontSize);
        else if (preset == "textChevron") glyphs[4].Y.Should().BeGreaterThan(glyphs[0].Y);
        else if (preset == "textChevronInverted") glyphs[4].Y.Should().BeLessThan(glyphs[0].Y);
        else if (preset == "textFadeRight") glyphs[0].FontSize.Should().BeGreaterThan(glyphs[^1].FontSize);
        else if (preset == "textFadeLeft") glyphs[0].FontSize.Should().BeLessThan(glyphs[^1].FontSize);
        else if (preset == "textFadeUp")
        {
            glyphs[0].HorizontalShear.Should().BeGreaterThan(0);
            glyphs[^1].HorizontalShear.Should().BeLessThan(0);
        }
        else if (preset == "textFadeDown")
        {
            glyphs[0].HorizontalShear.Should().BeLessThan(0);
            glyphs[^1].HorizontalShear.Should().BeGreaterThan(0);
        }
        else if (preset == "textStop") glyphs[4].FontSize.Should().BeGreaterThan(glyphs[0].FontSize);
        else if (preset == "textCanUp") glyphs[4].Y.Should().BeGreaterThan(glyphs[0].Y);
        else if (preset == "textCanDown") glyphs[4].Y.Should().BeLessThan(glyphs[0].Y);
        else if (preset == "textCascadeUp") glyphs[0].FontSize.Should().BeGreaterThan(glyphs[^1].FontSize);
        else if (preset == "textCascadeDown") glyphs[0].FontSize.Should().BeLessThan(glyphs[^1].FontSize);
        else if (preset == "textCurveUp") glyphs[0].FontSize.Should().BeLessThan(glyphs[^1].FontSize);
        else if (preset == "textCurveDown") glyphs[0].FontSize.Should().BeGreaterThan(glyphs[^1].FontSize);
        else if (preset is "textWave1" or "textWave2" or "textDoubleWave1" or "textWave4")
            (glyphs.Max(glyph => glyph.FontSize) - glyphs.Min(glyph => glyph.FontSize)).Should().BeLessThan(0.000001);
        else if (preset == "textSlantUp") glyphs[0].Y.Should().BeLessThan(glyphs[^1].Y);
        else glyphs[0].Y.Should().BeGreaterThan(glyphs[^1].Y);
        if (customWave)
            (glyphs.Max(glyph => glyph.Y) - glyphs.Min(glyph => glyph.Y)).Should().BeLessThan(0.000001);
        if (customFade)
            glyphs.Should().OnlyContain(glyph => glyph.HorizontalShear == 0);
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap!.Pixels.Count(pixel => pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100).Should().BeGreaterThan(50);
    }

    [Theory]
    [InlineData("textArchUp")]
    [InlineData("textCirclePour")]
    [InlineData("textRingInside")]
    public void BuildWithPageSetup_WordArtMultilineUsesCircularPaths(string preset)
    {
        var workbook = new Workbook { Name = "Multiline.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 120,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true,
            ShapeText = "MMMMMM\nMMMMMM\nMMMMMM",
            WarpPreset = preset, ShapeTextColor = new CellColor(230, 0, 0)
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var glyphs = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .Where(group => group.Ops.OfType<PdfText>().Any()).ToArray();
        glyphs.Should().HaveCount(18);
        glyphs.Select(group => group.RotationDegrees).Distinct().Count().Should().BeGreaterThan(2);
        glyphs.Take(6).Zip(glyphs.Skip(6).Take(6))
            .Should().Contain(pair => Math.Abs(pair.First.CenterY - pair.Second.CenterY) > 1);
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap!.Pixels.Count(pixel => pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100).Should().BeGreaterThan(50);
    }

    [Theory]
    [InlineData("textDeflateInflate", 3)]
    [InlineData("textDeflateInflateDeflate", 5)]
    public void BuildWithPageSetup_WordArtMultilineUsesInteriorEnvelopePaths(string preset, int lineCount)
    {
        var workbook = new Workbook { Name = "Multiline.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true,
            ShapeText = string.Join("\n", Enumerable.Repeat("MMMMMMMM", lineCount)),
            WarpPreset = preset, ShapeTextColor = new CellColor(230, 0, 0)
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var glyphs = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfText>()).ToArray();
        glyphs.Should().HaveCount(8 * lineCount);
        glyphs.Select(glyph => Math.Round(glyph.Y, 1)).Distinct().Count().Should().BeGreaterThan(lineCount);
        glyphs.Select(glyph => Math.Round(glyph.FontSize, 2)).Distinct().Count().Should().BeGreaterThan(1);
        PortablePdfWriter.WriteToBytes(document).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("textArchUp")]
    [InlineData("textArchDown")]
    [InlineData("textCircle")]
    [InlineData("textArchUpPour")]
    [InlineData("textArchDownPour")]
    [InlineData("textCirclePour")]
    [InlineData("textRingInside")]
    [InlineData("textRingOutside")]
    [InlineData("textButton")]
    [InlineData("textButtonPour")]
    [InlineData("textWave1")]
    public void BuildWithPageSetup_WordArtWarpEmitsCurvedScaledText(string preset)
    {
        var workbook = new Workbook { Name = "Warp.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = "FreeX Warp",
            WarpPreset = preset, ShapeTextColor = new CellColor(230, 0, 0)
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var glyphs = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .Where(group => group.Ops.OfType<PdfText>().Any()).ToArray();
        glyphs.Should().HaveCount(9);
        glyphs.SelectMany(group => group.Ops.OfType<PdfText>()).Should().OnlyContain(text => text.HorizontalScale > 0);
        if (FreeX.App.Presentation.Text.WordArtWarpPlanner.IsCircular(preset) ||
            FreeX.App.Presentation.Text.WordArtWarpPlanner.IsButton(preset))
            glyphs.Select(group => group.RotationDegrees).Distinct().Count().Should().BeGreaterThan(2);
        else
            glyphs.Select(group => group.RotationDegrees).Should().OnlyContain(angle => angle == 0);
        glyphs.Select(group => group.CenterY).Distinct().Count().Should().BeGreaterThan(2);
        var pdf = System.Text.Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(document));
        pdf.Should().Contain(" Tm");
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        bitmap.Should().NotBeNull();
        bitmap!.Pixels.Count(pixel => pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100).Should().BeGreaterThan(50);
    }

    [Fact]
    public void BuildWithPageSetup_WordArtPreservesOutlineAndNoFill()
    {
        var workbook = new Workbook { Name = "WordArt.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = "Outline",
            ShapeTextHasNoFill = true, ShapeTextOutlineColor = new CellColor(12, 34, 56),
            ShapeTextOutlineWidthPoints = 1
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var text = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfText>()).Single(t => t.Text == "Outline");
        text.FillText.Should().BeFalse();
        text.StrokeColor.Should().Be(new PdfColor(12, 34, 56));
        text.StrokeWidth.Should().BeGreaterThan(0);
        var pdf = System.Text.Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(document));
        pdf.Should().Contain("1 Tr");

        var shape = sheet.DrawingShapes[0];
        shape.ShapeTextOutlineWidthPoints = 8;
        var thickText = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfText>()).Single(t => t.Text == "Outline");
        thickText.StrokeWidth.Should().BeApproximately(text.StrokeWidth * 8, 0.001);
        shape.ShapeTextHasNoFill = false;
        shape.ShapeTextColor = new CellColor(20, 40, 60);
        shape.ShapeTextGradientEndColor = new CellColor(100, 120, 140);
        shape.ShapeTextGradientAngle = 0;
        var gradientDocument = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var gradientText = gradientDocument.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfText>()).Single(t => t.Text == "Outline");
        gradientText.FillGradient.Should().NotBeNull();
        gradientText.FillGradient!.StartY.Should().BeApproximately(gradientText.FillGradient.EndY, 0.001);
        var gradientPdf = System.Text.Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(gradientDocument));
        gradientPdf.Should().Contain("/Pattern cs").And.Contain("/ShadingType 2");
    }

    [Fact]
    public void BuildWithPageSetup_ShapeTextPreservesRunStyles()
    {
        var workbook = new Workbook { Name = "ShapeText.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100, Kind = DrawingShapeKind.Rectangle,
            ShapeTextDocument = new DrawingShapeTextDocument(
            [
                new DrawingShapeTextParagraph(
                [
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ",
                        style: new DrawingShapeTextRunStyle(FontFamily: "Cambria", FontSizePoints: 18, Bold: true)),
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic",
                        style: new DrawingShapeTextRunStyle(Italic: true, Color: new CellColor(12, 34, 56)))
                ], DrawingShapeTextHAlign.Right)
            ])
        });
        var groups = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfClipGroup>().SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>());
        var texts = groups.SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfText>()).ToArray();
        texts.Should().Contain(t => t.Text.Trim() == "Bold" && t.FontFamily == "Cambria" && t.Face == PdfFontFace.Bold);
        texts.Should().Contain(t => t.Text == "italic" && t.Color == new PdfColor(12, 34, 56) && t.Face == PdfFontFace.Italic);
    }

    [Fact]
    public void BuildWithPageSetup_WordUnderlineLeavesSpacesUnmarked()
    {
        var workbook = new Workbook { Name = "WordUnderline.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "One Two", style: new(Underline: "words"))
        ])]);
        var box = new TextBoxModel { Anchor = new(sheet.Id, 3, 2), Width = 180, Height = 80, RotationDegrees = 45, Text = document.PlainText };
        typeof(TextBoxModel).GetProperty("SourceTextDocument", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(box, document);
        sheet.TextBoxes.Add(box);
        var lines = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfClipGroup>().SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>())
            .SelectMany(c => c.Ops.OfType<PdfLine>()).ToArray();
        lines.Should().HaveCount(2);
        lines[0].X2.Should().BeLessThan(lines[1].X1);
    }

    [Fact]
    public void BuildWithPageSetup_TextBoxPreservesIndependentRichRuns()
    {
        var workbook = new Workbook { Name = "RichTextBox.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ", style: new(Bold: true)),
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic", style: new(Italic: true, Underline: "dbl", Color: new(12, 34, 56)))
        ])]);
        var box = new TextBoxModel { Anchor = new(sheet.Id, 3, 2), Width = 180, Height = 80, Text = document.PlainText, RotationDegrees = 45 };
        typeof(TextBoxModel).GetProperty("SourceTextDocument", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(box, document);
        sheet.TextBoxes.Add(box);
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook)).Pages.Single().Ops;
        var texts = ops.OfType<PdfClipGroup>().SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>()).SelectMany(c => c.Ops.OfType<PdfText>()).ToArray();
        texts.Should().Contain(t => t.Text.Trim() == "Bold" && t.Face == PdfFontFace.Bold);
        texts.Should().Contain(t => t.Text == "italic" && t.Face == PdfFontFace.Italic && t.Color == new PdfColor(12, 34, 56));
        var lines = ops.OfType<PdfClipGroup>().SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>()).SelectMany(c => c.Ops.OfType<PdfLine>()).ToArray();
        lines.Should().HaveCount(2);
        lines[0].Y1.Should().NotBe(lines[1].Y1);
        lines[0].X1.Should().Be(lines[1].X1);
        lines[0].X2.Should().Be(lines[1].X2);
    }

    [Fact]
    public void DirectionalShapingRetainsArabicJoiningAndLatinNumberOrder()
    {
        using var typeface = (OperatingSystem.IsLinux()
            ? SKTypeface.FromFile("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")
            : SKFontManager.Default.MatchCharacter("Arial", 'س'))
            ?? throw new InvalidOperationException("An Arabic-capable system font is required.");
        var arabic = SkiaTextClusterShaper.ShapeDirectional("سلام", typeface, 24, true);
        var ordinary = SkiaTextClusterShaper.Shape("سلام", typeface, 24);
        arabic.SelectMany(c => c.Glyphs).Should().Equal(ordinary.SelectMany(c => c.Glyphs));
        arabic.Should().NotBeEmpty();
        var numbers = SkiaTextClusterShaper.ShapeDirectional("123", typeface, 24, false);
        string.Concat(numbers.Select(c => c.Text)).Should().Be("123");
        numbers.Sum(c => c.Width).Should().BeGreaterThan(0);
    }

    [Fact]
    public void BuildWithPageSetup_MixedDirectionCellUsesVisualRuns()
    {
        var workbook = new Workbook { Name = "MixedDirection.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("abc שלום 123"));
        sheet.PrintArea = GridRange.Parse("A1:C5", sheet.Id);
        var measurer = new TestDirectionalMeasurer();
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: measurer).Pages.Single();

        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch { PdfClipGroup clip => clip.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }

        var runs = Texts(page.Ops).Where(t => t.Text is "abc " or "123" or "שלום ").ToArray();
        runs.Select(t => t.Text).Should().Equal("abc ", "123", "שלום ");
        runs.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
        runs[0].X.Should().BeLessThan(runs[1].X);
        runs[1].X.Should().BeLessThan(runs[2].X);
        measurer.Directions.Should().Equal(false, false, true);
    }

    [Theory]
    [InlineData(HorizontalAlignment.Left)]
    [InlineData(HorizontalAlignment.Center)]
    [InlineData(HorizontalAlignment.Right)]
    public void BuildWithPageSetup_MixedDirectionPictureCellsUsePositionedVisualRuns(HorizontalAlignment alignment)
    {
        var workbook = new Workbook { Name = "PictureDirection.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 180, Height = 60, SourceRowCount = 1, SourceColumnCount = 1,
            Cells = { new PictureCellSnapshot(0, 0, "abc שלום 123", new CellStyle { HorizontalAlignment = alignment }) }
        });
        var measurer = new TestDirectionalMeasurer();
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: measurer).Pages.Single().Ops;
        var group = ops.OfType<PdfClipGroup>().Single(g => g.Ops.OfType<PdfText>().Any(t => t.Text == "abc "));
        var runs = group.Ops.OfType<PdfText>().ToArray();
        runs.Select(t => t.Text).Should().Equal("abc ", "123", "שלום ");
        runs.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
        runs[0].X.Should().BeLessThan(runs[1].X);
        runs[1].X.Should().BeLessThan(runs[2].X);
        runs[0].X.Should().BeGreaterThan(group.X);
        runs[2].X.Should().BeLessThan(group.X + group.Width);
        measurer.Directions.Should().Equal(false, false, true);
    }

    [Fact]
    public void BuildWithPageSetup_MixedDirectionWordArtWarpsVisualClusters()
    {
        const string text = "abc שלום 123";
        var workbook = new Workbook { Name = "MixedWordArt.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = text, WarpPreset = "textWave1",
            ShapeTextDocument = new DrawingShapeTextDocument([
                new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, text)])
            ])
        });
        var measurer = new TestDirectionalMeasurer();
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: measurer);
        var glyphs = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfText>())
            .Where(item => item.Glyphs is { Count: > 0 }).ToArray();
        measurer.Directions.Should().Equal(false, false, true);
        string.Concat(glyphs.Select(g => g.Text)).Should().Be("abc123םולש");
    }

    [Fact]
    public void BuildWithPageSetup_UnwarpedWordArtShapesMixedDirectionText()
    {
        const string text = "abc שלום 123";
        var workbook = new Workbook { Name = "FlatWordArt.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 260, Height = 100,
            Kind = DrawingShapeKind.Rectangle, IsWordArt = true, ShapeText = text,
            ShapeTextOutlineColor = new CellColor(255, 0, 0),
            ShapeTextDocument = new DrawingShapeTextDocument([
                new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, text)])
            ])
        });
        var measurer = new TestDirectionalMeasurer();
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: measurer);
        var glyph = document.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(clip => clip.Ops.OfType<PdfRotationGroup>())
            .SelectMany(group => group.Ops.OfType<PdfClipGroup>())
            .SelectMany(clip => clip.Ops.OfType<PdfText>())
            .Single(item => item.Text == text);
        measurer.Directions.Should().Equal(false, false, true);
        glyph.Glyphs!.Select(g => (char)g.GlyphId).Should().Equal("abc 123 םולש".ToCharArray());
        glyph.StrokeColor.Should().NotBeNull();
    }

    private sealed class TestDirectionalMeasurer : FreeX.App.Presentation.Text.IBidirectionalTextMeasurer, IPdfBidirectionalTextShaper
    {
        public List<bool> Directions { get; } = [];
        public IReadOnlyList<FreeX.App.Presentation.Text.TextBidiRun>? GetBidiRuns(string text, bool rightToLeft) =>
            GetVisualRuns(text, rightToLeft)?.Select(r => new FreeX.App.Presentation.Text.TextBidiRun(r.Start, r.Length, r.RightToLeft)).ToArray();
        public IReadOnlyList<PdfBidiRun>? GetVisualRuns(string text, bool rightToLeft) =>
            text == "abc שלום 123" ? [new(0, 4, false), new(9, 3, false), new(4, 5, true)] : null;

        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 0) * fontSize / 2, fontSize * 1.2);
        public IReadOnlyList<PdfTextCluster> ShapeClusters(string text, string? family, PdfFontFace face, double size)
            => ShapeDirectionalClusters(text, family, face, size, true);
        public IReadOnlyList<PdfTextCluster> ShapeDirectionalClusters(string text, string? family, PdfFontFace face, double size, bool rightToLeft)
        {
            Directions.Add(rightToLeft);
            var chars = rightToLeft ? text.Reverse() : text.AsEnumerable();
            return chars.Select(c => new PdfTextCluster(c.ToString(), size / 2, [new PdfGlyphPlacement((ushort)c, 0, 0)])).ToArray();
        }
    }

    [Fact]
    public void BuildWithPageSetup_MixedDirectionRichCellPreservesStylesAndShapesRuns()
    {
        var workbook = new Workbook { Name = "MixedRich.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("abc שלום 123"));
        sheet.RichTextRuns[address] = [
            new("abc ", true, null, null, null, "Arial", 12, null),
            new("שלום ", null, true, null, null, "Arial", 12, null),
            new("123", null, null, null, null, "Arial", 12, null)
        ];
        sheet.PrintArea = GridRange.Parse("A1:C5", sheet.Id);
        var measurer = new TestDirectionalMeasurer();
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: measurer).Pages.Single();
        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch { PdfClipGroup clip => clip.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }
        var spans = Texts(page.Ops).Where(t => t.Text is "abc " or "שלום " or "123").ToArray();
        spans.Select(t => t.Text).Should().Equal("abc ", "שלום ", "123");
        spans[0].Face.Should().Be(PdfFontFace.Bold);
        spans[1].Face.Should().Be(PdfFontFace.Italic);
        spans[0].X.Should().BeLessThan(spans[2].X);
        spans[2].X.Should().BeLessThan(spans[1].X);
        spans.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_DistributedMixedCellUsesVisualPositions(bool rich)
    {
        var workbook = new Workbook { Name = "DistributedRich.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 40;
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("abc שלום 123"));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            FontSize = 12, HorizontalAlignment = HorizontalAlignment.Distributed
        });
        sheet.SetCell(address, cell);
        if (rich) sheet.RichTextRuns[address] = [
            new("abc ", true, null, null, null, "Arial", 12, null),
            new("שלום ", null, true, null, null, "Arial", 12, null),
            new("123", null, null, null, null, "Arial", 12, null)
        ];
        sheet.PrintArea = GridRange.Parse("A1:C5", sheet.Id);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new TestDirectionalMeasurer()).Pages.Single();

        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch { PdfClipGroup clip => clip.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }

        var spans = Texts(page.Ops).Where(text => text.Text is "abc" or "שלום" or "123").ToArray();
        spans.Should().HaveCount(3);
        spans.Single(text => text.Text == "abc").X.Should().BeLessThan(spans.Single(text => text.Text == "123").X);
        spans.Single(text => text.Text == "123").X.Should().BeLessThan(spans.Single(text => text.Text == "שלום").X);
        spans.Should().OnlyContain(text => text.Glyphs != null && text.Glyphs.Count > 0);
    }

    [Fact]
    public void BuildWithPageSetup_RightToLeftRichCellTextUsesShapedGlyphs()
    {
        var workbook = new Workbook { Name = "RtlRichCell.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("שלום עולם"));
        sheet.RichTextRuns[address] = [
            new("שלום ", true, null, null, null, "Arial", 12, null),
            new("עולם", null, true, null, null, "Arial", 12, null)
        ];
        sheet.PrintArea = GridRange.Parse("A1:C5", sheet.Id);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new TestClusterMeasurer()).Pages.Single();

        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch { PdfClipGroup clip => clip.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }

        var texts = Texts(page.Ops).Where(t => t.Text is "שלום " or "עולם").ToArray();
        texts.Should().HaveCount(2);
        texts[0].X.Should().BeGreaterThan(texts[1].X);
        texts.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
    }

    [Fact]
    public void BuildWithPageSetup_RightToLeftCellTextUsesShapedGlyphs()
    {
        var workbook = new Workbook { Name = "RtlCells.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("שלום"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Hello"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("שלום 123"));
        sheet.PrintArea = GridRange.Parse("A1:C5", sheet.Id);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new TestClusterMeasurer()).Pages.Single();

        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch
                {
                    PdfClipGroup clip => clip.Ops,
                    PdfRotationGroup rotation => rotation.Ops,
                    _ => null
                };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }

        var texts = Texts(page.Ops).ToArray();
        texts.Single(t => t.Text == "שלום").Glyphs.Should().HaveCount(4);
        texts.Single(t => t.Text == "Hello").Glyphs.Should().BeNull();
        texts.Single(t => t.Text == "שלום 123").Glyphs.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildWithPageSetup_MixedDirectionDrawingTextPreservesFormatting(bool textBox)
    {
        var workbook = new Workbook { Name = "MixedDrawing.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "abc ", style: new(Bold: true)),
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "שלום ", style: new(Italic: true, Underline: "sng")),
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "123")
        ])]);
        if (textBox)
        {
            var box = new TextBoxModel { Anchor = new(sheet.Id, 3, 2), Width = 260, Height = 100, Text = document.PlainText, RotationDegrees = 45 };
            typeof(TextBoxModel).GetProperty("SourceTextDocument", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(box, document);
            sheet.TextBoxes.Add(box);
        }
        else
            sheet.DrawingShapes.Add(new DrawingShapeModel
            {
                Anchor = new(sheet.Id, 3, 2), Width = 260, Height = 100, Kind = DrawingShapeKind.Rectangle,
                ShapeTextDocument = document
            });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new TestDirectionalMeasurer()).Pages.Single();
        static IEnumerable<PdfText> Texts(IEnumerable<PdfDrawOp> ops)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return text;
                var children = op switch { PdfClipGroup clip => clip.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
                if (children is not null)
                    foreach (var child in Texts(children)) yield return child;
            }
        }
        var runs = Texts(page.Ops).Where(t => t.Text is "abc " or "שלום " or "123").ToArray();
        runs.Select(t => t.Text).Should().Equal("abc ", "123", "שלום ");
        runs[0].Face.Should().Be(PdfFontFace.Bold);
        runs[2].Face.Should().Be(PdfFontFace.Italic);
        runs.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
        runs[0].X.Should().BeLessThan(runs[1].X);
        runs[1].X.Should().BeLessThan(runs[2].X);
    }

    [Fact]
    public void BuildWithPageSetup_RightToLeftShapeTextPositionsStyledRunsInVisualOrder()
    {
        var workbook = new Workbook { Name = "RtlShape.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new(sheet.Id, 3, 2), Width = 260, Height = 100, Kind = DrawingShapeKind.Rectangle,
            ShapeTextDocument = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "שלום ", style: new(Bold: true)),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "עולם", style: new(Italic: true, Underline: "sng"))
            ], rightToLeft: true)])
        });
        var texts = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
                textMeasurer: new TestClusterMeasurer())
            .Pages.Single().Ops.OfType<PdfClipGroup>().SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>()).SelectMany(c => c.Ops.OfType<PdfText>()).ToArray();
        texts.Should().HaveCount(2);
        texts[0].Text.Should().Be("עולם");
        texts[0].Face.Should().Be(PdfFontFace.Italic);
        texts[1].Text.Should().Be("שלום ");
        texts[1].Face.Should().Be(PdfFontFace.Bold);
        texts[0].X.Should().BeLessThan(texts[1].X);
        texts.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildWithPageSetup_RightToLeftRichTextPositionsStyledRunsInVisualOrder(bool rightToLeftOnly)
    {
        var workbook = new Workbook { Name = "RtlTextBox.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "שלום ", style: new(Bold: true)),
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, rightToLeftOnly ? "עולם" : "world", style: new(Italic: true))
        ], rightToLeft: true)]);
        var box = new TextBoxModel { Anchor = new(sheet.Id, 3, 2), Width = 180, Height = 80, Text = document.PlainText, RotationDegrees = 45 };
        typeof(TextBoxModel).GetProperty("SourceTextDocument", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(box, document);
        sheet.TextBoxes.Add(box);
        var pdf = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook),
            textMeasurer: new TestClusterMeasurer());
        var texts = pdf.Pages.Single().Ops.OfType<PdfClipGroup>()
            .SelectMany(c => c.Ops.OfType<PdfRotationGroup>())
            .SelectMany(g => g.Ops.OfType<PdfClipGroup>())
            .SelectMany(c => c.Ops.OfType<PdfText>()).ToArray();
        texts.Should().HaveCount(2);
        if (rightToLeftOnly)
        {
            texts[0].Text.Should().Be("עולם");
            texts[0].Face.Should().Be(PdfFontFace.Italic);
            texts[1].Text.Should().Be("שלום ");
            texts.Should().OnlyContain(t => t.Glyphs != null && t.Glyphs.Count > 0);
        }
        else
        {
            texts[0].Text.Should().Be("שלום ");
            texts[1].Text.Should().Be("world");
            texts.Should().OnlyContain(t => t.Glyphs == null);
        }
        texts[0].X.Should().BeLessThan(texts[1].X);
    }

    private sealed class TestClusterMeasurer : FreeX.App.Presentation.Text.ITextMeasurer, IPdfTextClusterShaper
    {
        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 0) * fontSize / 2, fontSize * 1.2);

        public IReadOnlyList<PdfTextCluster> ShapeClusters(string text, string? family, PdfFontFace face, double size)
            => text.Reverse().Select(c => new PdfTextCluster(c.ToString(), size / 2,
                [new PdfGlyphPlacement((ushort)c, 0, 0)])).ToArray();
    }

    [Fact]
    public void BuildWithPageSetup_TextBoxPreservesFormattingAndRotation()
    {
        var workbook = new Workbook { Name = "TextBoxFormatting.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 180, Height = 80,
            Text = "Formatted note", TextFontFamily = "Cambria", TextFontSizePoints = 18,
            TextBold = true, TextItalic = true, TextColor = new CellColor(12, 34, 56),
            TextHAlign = DrawingShapeTextHAlign.Right, TextVAnchor = DrawingShapeTextVAnchor.Bottom,
            RotationDegrees = 45, FlipHorizontal = true
        });
        var pageOps = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        var ops = pageOps.SelectMany(op => op is PdfClipGroup clip ? clip.Ops : new[] { op })
            .OfType<PdfRotationGroup>().Where(g => g.RotationDegrees == 45).ToArray();
        ops.Should().Contain(g => g.FlipH);
        var texts = ops.SelectMany(g => g.Ops.OfType<PdfClipGroup>()).SelectMany(g => g.Ops.OfType<PdfText>()).ToArray();
        string.Join(" ", texts.Select(t => t.Text)).Should().Be("Formatted note");
        var text = texts[0];
        text.FontFamily.Should().Be("Cambria");
        text.Color.Should().Be(new PdfColor(12, 34, 56));
        text.Face.Should().Be(PdfFontFace.BoldItalic);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_TextBoxHonorsBlackAndWhitePrinting(bool blackAndWhite)
    {
        var workbook = new Workbook { Name = "TextBoxPrintColor.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.PrintBlackAndWhite = blackAndWhite;
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 180, Height = 80,
            Text = "Printed box", TextBold = true, TextColor = new CellColor(12, 34, 56)
        });
        var text = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfText>().Single(t => t.Text == "Printed box");
        text.Color.Should().Be(blackAndWhite ? PdfColor.Black : new PdfColor(12, 34, 56));
        text.Face.Should().Be(PdfFontFace.Bold);
    }

    [Fact]
    public void BuildWithPageSetup_ThreeDBarFacetsFollowNegativeValues()
    {
        var workbook = new Workbook("ThreeD.xlsx");
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(-8));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.ThreeDBar, ShowLegend = false, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(91, 155, 213))]
        });
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        var fronts = ops.OfType<PdfFillRect>().Where(rect => rect.Color == new PdfColor(91, 155, 213)).ToArray();
        var sides = ops.OfType<PdfPath>().Where(path => path.FillColor == new PdfColor(60, 102, 140)).ToArray();
        fronts.Should().HaveCount(3);
        sides.Should().HaveCount(3);
        var negative = fronts.OrderBy(rect => rect.X).First();
        var points = sides.SelectMany(path => path.Contours).SelectMany(contour =>
            contour.Segments.Select(segment => segment.End).Prepend(contour.Start));
        points.Min(point => point.X).Should().BeLessThan(negative.X);
    }

    [Fact]
    public void BuildWithPageSetup_EmitsChartAndTextBoxVectorOpsFromSharedPrintLayout()
    {
        var workbook = new Workbook { Name = "VectorEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            ShowLegend = false,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Title = "Vector chart title",
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
            ChartAreaFillColor = new CellColor(230, 242, 255),
            ChartAreaBorderColor = new CellColor(30, 90, 160),
            ChartAreaBorderThickness = 2,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    FillColor: new CellColor(91, 155, 213),
                    StrokeColor: new CellColor(47, 84, 150),
                    StrokeThickness: 0.75)
            ]
        });
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 6, 4),
            Text = "Vector text box",
            Width = 140,
            Height = 48,
            FillColor = new CellColor(255, 244, 204),
            OutlineColor = new CellColor(160, 110, 20)
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        ops.OfType<PdfFillRect>().Should().Contain(rect => rect.Color == new PdfColor(230, 242, 255));
        ops.OfType<PdfStrokeRect>().Should().Contain(rect =>
            rect.Color == new PdfColor(30, 90, 160) &&
            rect.LineWidth > 0);
        ops.OfType<PdfOpacityGroup>()
            .SelectMany(group => group.Ops.OfType<PdfFillRect>())
            .Should()
            .Contain(rect => rect.Color == new PdfColor(255, 244, 204));
        ops.OfType<PdfStrokeRect>().Should().Contain(rect => rect.Color == new PdfColor(160, 110, 20));
        ops.OfType<PdfText>().Should().Contain(text => text.Text == "Vector chart title");
        ops.OfType<PdfText>().Should().Contain(text => text.Text == "Vector text box");
        ops.OfType<PdfFillRect>()
            .Where(rect => rect.Color == new PdfColor(91, 155, 213))
            .Should()
            .HaveCount(3, "the simple column chart should emit one vector plot rectangle per data point");
    }

    [Fact]
    public void BuildWithPageSetup_EmitsLineChartPlotSegmentsFromSharedChartLayout()
    {
        var workbook = new Workbook { Name = "VectorEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line,
            ShowLegend = false,
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Title = "Line vector chart",
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    StrokeColor: new CellColor(192, 0, 0),
                    StrokeThickness: 2)
            ]
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        ops.OfType<PdfPath>()
            .Where(path => path.StrokeColor == new PdfColor(192, 0, 0))
            .SelectMany(path => path.Contours)
            .Sum(contour => contour.Segments.Count)
            .Should()
            .Be(2, "three source values should produce two connected vector line plot segments");
    }

    [Fact]
    public void AddVectorDrawingOps_ResolvesPaletteOnceAndAccessorPerChart()
    {
        var source = File.ReadAllText(RepositoryFileLocator.Find(
            "src", "FreeX.App.Services", "WorkbookPdfContentBuilder.cs"));
        var vectorStart = source.IndexOf("private static void AddVectorDrawingOps(", StringComparison.Ordinal);
        var plotStart = source.IndexOf("private static bool AddChartPlotOps(", StringComparison.Ordinal);
        var barStart = source.IndexOf("private static void AddChartPlotAreaBackgroundOps(", StringComparison.Ordinal);

        vectorStart.Should().BeGreaterThanOrEqualTo(0);
        plotStart.Should().BeGreaterThan(vectorStart);
        barStart.Should().BeGreaterThan(plotStart);

        var vectorBlock = source[vectorStart..plotStart];
        var plotBlock = source[plotStart..barStart];
        vectorBlock.Should().Contain("if (layout.Charts.Count > 0)",
            "pages without charts must not allocate chart-only rendering dependencies");
        vectorBlock.Should().NotContain("BuildChartCellAccessor(",
            "the accessor depends on each chart's data range");
        vectorBlock.Split("BuildExcelSeriesPalette(workbook.Theme)").Should().HaveCount(2,
            "one page should resolve one theme palette even when it renders multiple charts");
        plotBlock.Split("BuildChartCellAccessor(workbook, chart)").Should().HaveCount(2,
            "each chart needs an accessor for its own data range");
        plotBlock.Should().NotContain("BuildExcelSeriesPalette(");
    }

    private static PortablePdfExportPlan CreatePageSetupPdfPlan(Workbook workbook)
    {
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0));

        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        return PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
    }

    private static void PopulateChartSource(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Feb"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(14));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Mar"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(11));
    }
}
