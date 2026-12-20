using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class ShapeTextStyleResolverTests
{
    [Fact]
    public void WordArtLineDirectionsRetainParagraphDefaultsAcrossBreaks()
    {
        var document = new DrawingShapeTextDocument([
            new DrawingShapeTextParagraph([
                new(DrawingShapeTextInlineKind.Run, "First"),
                new(DrawingShapeTextInlineKind.Break),
                new(DrawingShapeTextInlineKind.Run, "Second")
            ], rightToLeft: true),
            new DrawingShapeTextParagraph([new(DrawingShapeTextInlineKind.Run, "Third")], rightToLeft: false)
        ], new DrawingShapeTextParagraphDefaults(RightToLeft: true));

        ShapeTextStyleResolver.WordArtLineDirections(document, WorkbookTheme.Office)
            .Should().Equal(true, true, false);
    }

    [Fact]
    public void VisualRunsSplitStylesAtBidiBoundariesAndRetainFormatting()
    {
        var measurer = new BidiMeasurer();
        var font = new FreeX.App.Presentation.PageLayout.PageTextFont("Arial", 12, false, false, new(0, 0, 0));
        var runs = new ShapeTextLayoutRun[]
        {
            new("abc שלום ", font with { Bold = true }, 54, 0, false, true),
            new("123", font with { Italic = true }, 18, 0, true, true)
        };
        var line = new ShapeTextLayoutLine(DrawingShapeTextHAlign.Left, 15, 12, 72, runs);
        var visual = ShapeRichTextLayout.VisualRuns(line, measurer);
        visual.Select(v => v.Run.Text).Should().Equal("abc ", "123", "שלום ");
        visual.Select(v => v.RightToLeft).Should().Equal(false, false, true);
        visual[1].Run.Font.Italic.Should().BeTrue();
        visual[2].Run.Font.Bold.Should().BeTrue();
    }

    private sealed class BidiMeasurer : FreeX.App.Presentation.Text.IBidirectionalTextMeasurer
    {
        public IReadOnlyList<FreeX.App.Presentation.Text.TextBidiRun>? GetBidiRuns(string text, bool rightToLeft) =>
            text == "abc שלום 123" ? [new(0, 4, false), new(9, 3, false), new(4, 5, true)] : null;
        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 0) * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData("tint", 30, 80, 160)]
    [InlineData("shade", 240, 160, 80)]
    public void DrawingMlRgbTransformsRemainOpaqueAcrossNativeAndXlsx(string transform, byte red, byte green, byte blue)
    {
        var color = new CellColor(red, green, blue);
        var theme = WorkbookTheme.Office.WithColor(WorkbookThemeColorSlot.Accent1, color);
        var rgb = new DrawingMlRgbColor(red, green, blue);
        var transformed = transform == "tint" ? DrawingMlColorTransform.ApplyTint(rgb, 0.5) : DrawingMlColorTransform.ApplyShade(rgb, 0.5);
        var hsl = theme.ResolveColor(WorkbookThemeColorSlot.Accent1, transform == "tint" ? 0.5 : -0.5);
        new CellColor(transformed.R, transformed.G, transformed.B).Should().NotBe(hsl);

        var fillXml = $"<a:solidFill xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:schemeClr val=\"accent1\"><a:{transform} val=\"50000\"/></a:schemeClr></a:solidFill>";
        var fill = new DrawingShapeTextFillOverride(DrawingShapeTextFillKind.Unsupported, fillXml);
        var document = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph([new(DrawingShapeTextInlineKind.Run, "Text", style: new DrawingShapeTextRunStyle { FillOverride = fill })])],
            new DrawingShapeTextParagraphDefaults(RunStyle: new DrawingShapeTextRunStyle(Color: new CellColor(1, 2, 3))));
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DrawingShapes.Add(new DrawingShapeModel { Name = "Shape", Anchor = new CellAddress(sheet.Id, 1, 1), ShapeTextDocument = document });
        using var nativeStream = new MemoryStream();
        var native = new NativeJsonAdapter();
        native.Save(workbook, nativeStream);
        nativeStream.Position = 0;
        using var xlsxStream = new MemoryStream();
        var xlsx = new XlsxFileAdapter();
        xlsx.Save(native.Load(nativeStream), xlsxStream);
        xlsxStream.Position = 0;
        var result = xlsx.Load(xlsxStream).Sheets.Single().DrawingShapes.Single().ShapeTextDocument!;
        var style = ShapeTextStyleResolver.Resolve(result, theme).Single().Inlines.Single().Style;
        style.Color.Should().BeNull();
        style.ThemeColor.Should().BeNull();
        style.FillOverride!.Kind.Should().Be(DrawingShapeTextFillKind.Unsupported);
        style.FillOverride.SourceXml.Should().Contain(transform).And.Contain("50000");
    }

    [Fact]
    public void ReadingDirection_ResolvesParagraphThenLevelThenDocumentDefaults()
    {
        var doc = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph([], rightToLeft: false),
             new DrawingShapeTextParagraph([], level: 1),
             new DrawingShapeTextParagraph([], level: 2)],
            new DrawingShapeTextParagraphDefaults(RightToLeft: true),
            [new DrawingShapeTextListLevel(1, new DrawingShapeTextParagraphDefaults(RightToLeft: false))]);
        ShapeTextStyleResolver.Resolve(doc, WorkbookTheme.Office).Select(p => p.RightToLeft)
            .Should().Equal(false, false, true);
    }

    [Fact]
    public void XlsxDefaults_AreResolvedAfterReload()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var document = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph([new(DrawingShapeTextInlineKind.Run, "Bold", style: new DrawingShapeTextRunStyle(Bold: true)),
                new(DrawingShapeTextInlineKind.Run, "Plain")], defaultRunStyle: new DrawingShapeTextRunStyle(Italic: true))],
            new DrawingShapeTextParagraphDefaults(RunStyle: new DrawingShapeTextRunStyle(Bold: false, ThemeFont: "+mn-lt")));
        sheet.DrawingShapes.Add(new DrawingShapeModel { Name = "Shape", Anchor = new CellAddress(sheet.Id, 1, 1), ShapeTextDocument = document });
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var runs = ShapeTextStyleResolver.Resolve(loaded.Sheets.Single().DrawingShapes.Single().ShapeTextDocument!,
            loaded.Theme.WithFonts("Major", "Minor")).Single().Inlines;
        runs[0].Style.Bold.Should().BeTrue();
        runs[1].Style.Bold.Should().BeFalse();
        runs[1].Style.Italic.Should().BeTrue();
        runs[1].Style.FontFamily.Should().Be("Minor");
    }

    [Fact]
    public void ResolvesEachScopeAndRunIndependently_WithoutFirstRunBleed()
    {
        var doc = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph(
                [new(DrawingShapeTextInlineKind.Run, "First", style: new DrawingShapeTextRunStyle(Bold: true, Color: new CellColor(3, 4, 5))),
                 new(DrawingShapeTextInlineKind.Run, "Second", style: new DrawingShapeTextRunStyle(Bold: false)),
                 new(DrawingShapeTextInlineKind.Run, "Third")],
                defaultRunStyle: new DrawingShapeTextRunStyle(Italic: true), level: 1)],
            new DrawingShapeTextParagraphDefaults(DrawingShapeTextHAlign.Center, new DrawingShapeTextRunStyle(Bold: true, FontSizePoints: 18)),
            [new DrawingShapeTextListLevel(1, new DrawingShapeTextParagraphDefaults(DrawingShapeTextHAlign.Right, new DrawingShapeTextRunStyle(Bold: false)))]);
        var result = ShapeTextStyleResolver.Resolve(doc, WorkbookTheme.Office,
            new DrawingShapeTextRunStyle(FontFamily: "Base", FontSizePoints: 10, Color: new CellColor(1, 2, 3)));
        var paragraph = result.Single();
        paragraph.Alignment.Should().Be(DrawingShapeTextHAlign.Right);
        paragraph.Level.Should().Be(1);
        paragraph.DefaultStyle.Bold.Should().BeFalse();
        paragraph.DefaultStyle.Italic.Should().BeTrue();
        paragraph.DefaultStyle.FontSizePoints.Should().Be(18);
        paragraph.Inlines[0].Style.Bold.Should().BeTrue();
        paragraph.Inlines[0].Style.Color.Should().Be(new CellColor(3, 4, 5));
        paragraph.Inlines[1].Style.Bold.Should().BeFalse();
        paragraph.Inlines[2].Style.Bold.Should().BeFalse();
        paragraph.Inlines[2].Style.Color.Should().Be(new CellColor(1, 2, 3));
        paragraph.Inlines[2].Style.FontFamily.Should().Be("Base");
    }

    [Fact]
    public void FontAndColorChoicesOverrideAsUnits_AndResolveAgainstCurrentTheme()
    {
        var accent = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1);
        var doc = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph(
                [new(DrawingShapeTextInlineKind.Run, "Theme"),
                 new(DrawingShapeTextInlineKind.Run, "Explicit", style: new DrawingShapeTextRunStyle(FontFamily: "Explicit", Color: new CellColor(3, 4, 5))),
                 new(DrawingShapeTextInlineKind.Run, "Unknown", style: new DrawingShapeTextRunStyle(ThemeFont: "+mn-ea")),
                 new(DrawingShapeTextInlineKind.Run, "Major", style: new DrawingShapeTextRunStyle(ThemeFont: "+mj-lt"))])],
            new DrawingShapeTextParagraphDefaults(RunStyle: new DrawingShapeTextRunStyle(ThemeFont: "+mn-lt", ThemeColor: accent)));
        var theme = WorkbookTheme.Office.WithFonts("Major", "Minor").WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(10, 20, 30));
        var runs = ShapeTextStyleResolver.Resolve(doc, theme).Single().Inlines;
        runs[0].Style.FontFamily.Should().Be("Minor");
        runs[0].Style.ThemeFont.Should().Be("+mn-lt");
        runs[0].Style.Color.Should().Be(new CellColor(10, 20, 30));
        runs[1].Style.FontFamily.Should().Be("Explicit");
        runs[1].Style.ThemeFont.Should().BeNull();
        runs[1].Style.Color.Should().Be(new CellColor(3, 4, 5));
        runs[1].Style.ThemeColor.Should().BeNull();
        runs[2].Style.FontFamily.Should().BeNull();
        runs[2].Style.ThemeFont.Should().Be("+mn-ea");
        runs[3].Style.FontFamily.Should().Be("Major");
        var changedTheme = theme.WithFonts("New Major", "New Minor").WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(40, 50, 60));
        var changed = ShapeTextStyleResolver.Resolve(doc, changedTheme).Single().Inlines;
        changed[0].Style.FontFamily.Should().Be("New Minor");
        changed[0].Style.Color.Should().Be(new CellColor(40, 50, 60));
        changed[1].Style.FontFamily.Should().Be("Explicit");
        changed[1].Style.Color.Should().Be(new CellColor(3, 4, 5));
        changed[3].Style.FontFamily.Should().Be("New Major");
    }

    [Fact]
    public void KeepsEmptyParagraphsBreaksFieldsAndUnspecifiedDefaults()
    {
        var doc = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph([]),
             new DrawingShapeTextParagraph([new(DrawingShapeTextInlineKind.Run, "a"),
                 new(DrawingShapeTextInlineKind.Break, style: new DrawingShapeTextRunStyle(Underline: "none")),
                 new(DrawingShapeTextInlineKind.Field, "2", "field", "slidenum", new DrawingShapeTextRunStyle(Baseline: 30000))],
                 alignment: DrawingShapeTextHAlign.Left)]);
        var paragraphs = ShapeTextStyleResolver.Resolve(doc, WorkbookTheme.Office, baseAlignment: DrawingShapeTextHAlign.Center);
        paragraphs.Should().HaveCount(2);
        paragraphs[0].Inlines.Should().BeEmpty();
        paragraphs[0].Alignment.Should().Be(DrawingShapeTextHAlign.Center);
        paragraphs[0].DefaultStyle.Bold.Should().BeNull();
        paragraphs[1].Alignment.Should().Be(DrawingShapeTextHAlign.Left);
        paragraphs[1].Inlines.Select(inline => inline.Kind).Should().Equal(DrawingShapeTextInlineKind.Run, DrawingShapeTextInlineKind.Break, DrawingShapeTextInlineKind.Field);
        paragraphs[1].Inlines[1].Style.Underline.Should().Be("none");
        paragraphs[1].Inlines[2].FieldId.Should().Be("field");
        paragraphs[1].Inlines[2].FieldType.Should().Be("slidenum");
        paragraphs[1].Inlines[2].Style.Baseline.Should().Be(30000);
    }

    [Fact]
    public void ExplicitNoFillAndUnsupportedGradientBlockInheritedSolidColor()
    {
        var gradient = new DrawingShapeTextFillOverride(DrawingShapeTextFillKind.Unsupported,
            "<a:gradFill xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"/>");
        var doc = new DrawingShapeTextDocument(
            [new DrawingShapeTextParagraph([new(DrawingShapeTextInlineKind.Run, "Inherited none"),
                new(DrawingShapeTextInlineKind.Run, "Gradient", style: new DrawingShapeTextRunStyle { FillOverride = gradient }),
                new(DrawingShapeTextInlineKind.Run, "Solid", style: new DrawingShapeTextRunStyle(Color: new CellColor(4, 5, 6)))],
                defaultRunStyle: new DrawingShapeTextRunStyle { FillOverride = new(DrawingShapeTextFillKind.NoFill) })],
            new DrawingShapeTextParagraphDefaults(RunStyle: new DrawingShapeTextRunStyle(ThemeColor: new(WorkbookThemeColorSlot.Accent1))));
        var paragraph = ShapeTextStyleResolver.Resolve(doc, WorkbookTheme.Office).Single();
        paragraph.DefaultStyle.FillOverride!.Kind.Should().Be(DrawingShapeTextFillKind.NoFill);
        paragraph.DefaultStyle.Color.Should().BeNull();
        paragraph.Inlines[0].Style.FillOverride!.Kind.Should().Be(DrawingShapeTextFillKind.NoFill);
        paragraph.Inlines[0].Style.ThemeColor.Should().BeNull();
        paragraph.Inlines[1].Style.FillOverride.Should().Be(gradient);
        paragraph.Inlines[1].Style.Color.Should().BeNull();
        paragraph.Inlines[2].Style.FillOverride.Should().BeNull();
        paragraph.Inlines[2].Style.Color.Should().Be(new CellColor(4, 5, 6));
    }
}
