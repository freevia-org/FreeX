using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class CellLiteralLayoutFoundationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("ordinary ASCII words wrap across the cell")]
    [InlineData("é é é é é é é é")]
    public Task AsciiAndNfcWrapKeepPaintedClustersAndLegalCellStops(string text) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Paint.Document(text, wordDefaultOff: true);
        var table = (Table)document.Blocks[0];
        table.PreferredWidthPt = 36; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(36);
        table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
        using var view = Paint.Layout(document);
        var window = new Window { Width = 816, Height = 1200, Content = view };
        try
        {
            window.Show(); view.Focus().Should().BeTrue();
            view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
            view.IsEffectivelyVisible.Should().BeTrue(); TopLevel.GetTopLevel(view).Should().BeSameAs(window);
            var painted = Paint.Capture(context => view.Render(context));
            painted.Text.Should().Be(text);
            var actual = Paint.PhysicalGlyphs(painted);
            actual.Should().OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
            var reference = ShapeReference(painted, text, kerning: false);
            var expected = Paint.PhysicalGlyphs(reference);
            actual.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)).Should()
                .Equal(expected.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)));
            for (var index = 0; index < actual.Length; index++)
                actual[index].AdvanceDip.Should().BeApproximately(expected[index].AdvanceDip, 0.001);
            var stops = StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
            var rows = new List<double>();
            foreach (var stop in stops)
            {
                view.PlaceCaretInCell(0, 0, 0, 0, stop);
                rows.Add(view.CaretTop);
            }
            rows.Distinct().Should().HaveCountGreaterThan(1, "this positive control must actually wrap");
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            for (var index = 1; index < stops.Length; index++)
            {
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
                view.CellCaretInfo.Should().Be((0, 0, 0, 0, stops[index]));
            }
            paragraph.PlainText.Should().Be(text);
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Theory]
    [InlineData("AV")]
    [InlineData("To")]
    public Task AuthoredKerningEnabledCellMatchesIndependentNativePair(string text) => Session.Dispatch(() =>
    {
        var (source, paragraph) = Paint.Document(text, wordDefaultOff: true);
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { KerningMinSizePt = 1d };
        var document = DocumentEmbeddedFontTests.Reopen(source);
        var cell = ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs.Single();
        cell.Runs.Single().Formatting.KerningMinSizePt.Should().Be(1d);
        using var view = Paint.Layout(document);
        var observed = Paint.Capture(context => view.Render(context));
        Paint.PhysicalGlyphs(observed).Should().OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false)));
        var on = Paint.PhysicalGlyphs(ShapeReference(observed, text, kerning: true));
        var off = Paint.PhysicalGlyphs(ShapeReference(observed, text, kerning: false));
        Math.Abs(on.Sum(glyph => glyph.AdvanceDip) - off.Sum(glyph => glyph.AdvanceDip)).Should().BeGreaterThan(0.001,
            "the exact source font must demonstrate the enabled kerning reference before testing the cell");
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(observed), on);
        cell.PlainText.Should().Be(text);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GreekCellContextualAlternatesMatchIndependentNativeChoice(bool enabled) => Session.Dispatch(() =>
    {
        const string text = "\u0386\u0399";
        var (source, paragraph) = Paint.Document(text, wordDefaultOff: true);
        if (enabled)
            paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with
            {
                TextEffects = new RunTextEffects
                {
                    ContextualAlternates = $"<w14:cntxtAlts w14:val=\"1\" xmlns:w14=\"{RunTextEffects.Namespace}\" />",
                },
            };
        var document = DocumentEmbeddedFontTests.Reopen(source);
        var run = ((Table)document.Blocks[0]).Rows[0].Cells[0].Paragraphs.Single().Runs.Single();
        if (!enabled) (run.Formatting.TextEffects?.ContextualAlternates).Should().BeNull();
        else run.Formatting.TextEffects!.ContextualAlternates.Should().NotBeNull();
        var font = DocumentEmbeddedFontTests.FontBytes(document, false);
        DocumentEmbeddedFontTests.Hash(font).Should().Be("f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595");
        using var view = Paint.Layout(document);
        var observed = Paint.Capture(context => view.Render(context));
        Paint.PhysicalGlyphs(observed).Should().OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(font));
        var off = ShapeReference(observed, text, kerning: false, contextualAlternates: false);
        var on = ShapeReference(observed, text, kerning: false, contextualAlternates: true);
        on.Runs.SelectMany(item => item.Glyphs).Should().OnlyContain(glyph => glyph.GlyphIndex != 0);
        off.Runs.SelectMany(item => item.Glyphs).Should().OnlyContain(glyph => glyph.GlyphIndex != 0);
        on.Runs.SelectMany(item => item.Glyphs).Select(glyph => glyph.GlyphIndex).Should()
            .NotEqual(off.Runs.SelectMany(item => item.Glyphs).Select(glyph => glyph.GlyphIndex),
                "the exact source-font calt0/calt1 reference must demonstrate a real substitution");
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(observed), Paint.PhysicalGlyphs(enabled ? on : off));
        run.Text.Should().Be(text);
    }, CancellationToken.None);

    [Fact]
    public Task ReloadingSourceFontAndWidthDoesNotReuseDisposedCellLines() => Session.Dispatch(() =>
    {
        var (first, _) = Paint.Document("e\u0301", wordDefaultOff: true);
        using var view = Paint.Layout(first);
        var before = Paint.Capture(context => view.Render(context));
        var frozen = Paint.PhysicalGlyphs(before);
        var (second, paragraph) = Paint.Document("e\u0301 e\u0301 e\u0301 e\u0301", bold: true, wordDefaultOff: true);
        var table = (Table)second.Blocks[0];
        table.PreferredWidthPt = 24; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(24);
        view.LoadDocument(second); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
        var after = Paint.Capture(context => view.Render(context));
        after.Text.Should().Be(paragraph.PlainText);
        var font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(second, true));
        Paint.PhysicalGlyphs(after).Should().OnlyContain(glyph => glyph.FontSHA256 == font);
        Paint.PhysicalGlyphs(before).Should().Equal(frozen, "the earlier snapshots own their glyph/font data");
        paragraph.PlainText.Should().Be("e\u0301 e\u0301 e\u0301 e\u0301");
    }, CancellationToken.None);

    [Fact]
    public Task RepeatingHeaderKeepsWholeParagraphOnLegacyPath() => Session.Dispatch(() =>
    {
        var (document, paragraph) = Paint.Document("e\u0301", wordDefaultOff: true);
        ((Table)document.Blocks[0]).Rows[0].IsRepeatingHeader = true;
        using var view = Paint.Layout(document);
        var observed = Paint.Capture(context => view.Render(context));
        observed.Runs.Select(run => run.Text).Should().Equal(new[] { "e", "\u0301" },
            "the unsupported repeated-row owner must retain the whole legacy paragraph path");
        paragraph.PlainText.Should().Be("e\u0301");
    }, CancellationToken.None);

    [Theory]
    [InlineData("vertical")]
    [InlineData("left-indent")]
    [InlineData("right-indent")]
    [InlineData("first-indent")]
    [InlineData("fit-text")]
    [InlineData("no-wrap")]
    [InlineData("underline-vertical")]
    [InlineData("strike-indent")]
    public Task UnsupportedCellFormattingKeepsWholeParagraphOnLegacyPath(string unsupported) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Paint.Document("e\u0301", wordDefaultOff: true);
        var cell = ((Table)document.Blocks[0]).Rows[0].Cells[0];
        switch (unsupported)
        {
            case "vertical": cell.TextDirection = CellTextDirection.Rotate90; break;
            case "left-indent": paragraph.Formatting = paragraph.Formatting with { IndentLeftPt = 6 }; break;
            case "right-indent": paragraph.Formatting = paragraph.Formatting with { IndentRightPt = 6 }; break;
            case "first-indent": paragraph.Formatting = paragraph.Formatting with { FirstLineIndentPt = 6 }; break;
            case "fit-text": cell.FitText = true; break;
            case "no-wrap": cell.WrapText = false; break;
            case "underline-vertical":
                cell.TextDirection = CellTextDirection.Rotate90;
                paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Underline = true };
                break;
            case "strike-indent":
                paragraph.Formatting = paragraph.Formatting with { IndentLeftPt = 6 };
                paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Strikethrough = true };
                break;
            default: throw new ArgumentOutOfRangeException(nameof(unsupported));
        }
        var beforeParagraph = paragraph.Formatting;
        var beforeRun = paragraph.Runs[0].Formatting;
        using var view = Paint.Layout(document);
        var observed = Paint.Capture(context => view.Render(context));
        observed.Runs.Select(run => run.Text).Should().Equal(new[] { "e", "\u0301" },
            "unsupported geometry or decoration must decline the entire new formatter path");
        paragraph.PlainText.Should().Be("e\u0301");
        paragraph.Formatting.Should().Be(beforeParagraph);
        paragraph.Runs[0].Formatting.Should().Be(beforeRun);
    }, CancellationToken.None);

    [Fact]
    public Task MultiGraphemeLigatureKeepsWholeParagraphOnLegacyPath() => Session.Dispatch(() =>
    {
        const string text = "ffi";
        var (document, paragraph) = Paint.Document(text, wordDefaultOff: true);
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Ligatures = LigatureMode.Standard };
        using var view = Paint.Layout(document);
        var observed = Paint.Capture(context => view.Render(context));
        var reference = ShapeReference(observed, text, kerning: false, ligatures: true);
        var referenceGlyphs = reference.Runs.SelectMany(run => run.Glyphs).ToArray();
        referenceGlyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        referenceGlyphs.Length.Should().BeLessThan(text.Length,
            "the exact source-font reference must first prove a real multi-grapheme ligature");
        referenceGlyphs.Select(glyph => glyph.GlyphCluster).Distinct().Count().Should().BeLessThan(text.Length);
        observed.Runs.Select(run => run.Text).Should().Equal(new[] { "f", "f", "i" },
            "the retained-line owner has no interior caret contract for a multi-grapheme cluster");
        paragraph.Runs[0].Formatting.Ligatures.Should().Be(LigatureMode.Standard);
        paragraph.PlainText.Should().Be(text);
    }, CancellationToken.None);

    private static Paint.PaintSnapshot ShapeReference(Paint.PaintSnapshot painted, string text, bool kerning, bool contextualAlternates = false, bool ligatures = false)
    {
        var first = painted.Runs.First();
        FontFeature[] features =
        [
            Feature("kern", kerning ? 1 : 0), Feature("liga", ligatures ? 1 : 0), Feature("clig", 0),
            Feature("hlig", 0), Feature("dlig", 0), Feature("calt", contextualAlternates ? 1 : 0),
        ];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            first.Typeface, first.EmSizeDip, 0, CultureInfo.CurrentCulture, 0, 0, features));
        return new([new(text, shaped.ToArray(), first.EmSizeDip, new Point(), first.FontBytes, first.Typeface)], null);
        static FontFeature Feature(string tag, int value) => new() { Tag = tag, Value = value, Start = 0, End = -1 };
    }
}
