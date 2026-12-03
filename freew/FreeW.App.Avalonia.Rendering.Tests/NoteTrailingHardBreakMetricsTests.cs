using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteTrailingHardBreakMetricsTests
{
    private const string FirstTag = "ZXQNOTE_A";
    private const string LastTag = "ZXQNOTE_B";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AutomaticHyphenationPreservesTheAuthoredTrailingEmptyLineStrut(bool endnote) => Session.Dispatch(() =>
    {
        var off = Capture(endnote, automatic: false, hardBreak: true, emptyMarkSize: 20);
        var on = Capture(endnote, automatic: true, hardBreak: true, emptyMarkSize: 20);
        var paragraphControl = Capture(endnote, automatic: true, hardBreak: false, emptyMarkSize: 20);
        var smallerMarkControl = Capture(endnote, automatic: true, hardBreak: false, emptyMarkSize: 10);

        // The independent authored empty-paragraph control establishes that the mark contributes
        // real font metrics. No fitted font-size/line-height constant is used as the geometry oracle.
        paragraphControl.Should().BeGreaterThan(smallerMarkControl);
        on.Should().BeApproximately(off, .0001);
        on.Should().BeApproximately(paragraphControl, .0001);
    }, CancellationToken.None);

    private static double Capture(bool endnote, bool automatic, bool hardBreak, double emptyMarkSize)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        document.Page.AutoHyphenation = automatic;
        document.Page.DoNotHyphenateCaps = true;
        var body = new Paragraph("BODY");
        body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        document.Blocks.Add(body);
        var formatting = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 10, ColorHex = "#235F91" };
        var mark = formatting with { FontSizePt = emptyMarkSize };
        var paragraphFormatting = ParagraphFormatting.Default with
        {
            LineRule = LineSpacingRule.Multiple, LineSpacing = 1, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
        };
        var first = new Paragraph { Formatting = paragraphFormatting, MarkFormatting = mark };
        first.Runs.Add(new Run(FirstTag + (hardBreak ? "\n" : string.Empty), formatting));
        var last = new Paragraph { Formatting = paragraphFormatting, MarkFormatting = formatting };
        last.Runs.Add(new Run(LastTag, formatting));
        var content = new List<Paragraph> { first };
        if (!hardBreak) content.Add(new Paragraph { Formatting = paragraphFormatting, MarkFormatting = mark });
        content.Add(last);
        if (endnote)
        {
            var note = new Endnote(1); note.Content.AddRange(content); document.Endnotes.Add(1, note);
        }
        else
        {
            var note = new Footnote(1); note.Content.AddRange(content); document.Footnotes.Add(1, note);
        }
        var runs = content.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
        var texts = runs.Select(group => group.Select(run => run.Text).ToArray()).ToArray();
        var rawFormatting = runs.Select(group => group.Select(run => run.Formatting).ToArray()).ToArray();
        var fontHash = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false));
        first.MarkFormatting!.FontSizePt.Should().Be(emptyMarkSize);
        first.Runs.Single().Formatting.FontSizePt.Should().Be(10);
        AutomaticHyphenationDisplayPlanner.BuildBreakOffsets(FirstTag, document.Page, paragraphFormatting).Should().BeEmpty();
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var painted = CaptureGlyphs(view);
        var characters = painted.SelectMany(run => run.Text.Select(character => (Character: character, Run: run))).ToArray();
        var text = new string(characters.Select(item => item.Character).ToArray());
        var firstRuns = Tag(FirstTag);
        var lastRuns = Tag(LastTag);
        foreach (var run in firstRuns.Concat(lastRuns))
        {
            run.FontHash.Should().Be(fontHash);
            run.EmSize.Should().BeApproximately(10 * 4d / 3d, .0001);
            run.NonzeroGlyphs.Should().BeTrue();
        }
        for (var index = 0; index < content.Count; index++)
        {
            var paragraph = content[index];
            paragraph.Formatting.Should().BeSameAs(paragraphFormatting);
            paragraph.MarkFormatting.Should().BeSameAs(index + 1 == content.Count ? formatting : mark);
            paragraph.Runs.Should().Equal(runs[index]);
            for (var run = 0; run < runs[index].Length; run++)
            {
                paragraph.Runs[run].Text.Should().Be(texts[index][run]);
                paragraph.Runs[run].Formatting.Should().BeSameAs(rawFormatting[index][run]);
            }
        }
        if (!hardBreak) content[1].Runs.Should().BeEmpty();
        view.NoteTextDiagnostics.Should().BeEmpty();
        return lastRuns.Min(run => run.Baseline.Y) - firstRuns.Min(run => run.Baseline.Y);

        PaintedRun[] Tag(string tag)
        {
            var start = text.IndexOf(tag, StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0);
            text.IndexOf(tag, start + tag.Length, StringComparison.Ordinal).Should().Be(-1);
            return characters.Skip(start).Take(tag.Length).Select(item => item.Run).Distinct().ToArray();
        }
    }

    private sealed record PaintedRun(string Text, Point Baseline, double EmSize, string FontHash, bool NonzeroGlyphs);

    private static PaintedRun[] CaptureGlyphs(DocumentView view)
    {
        var copied = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var hashes = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || glyph.Characters.IsEmpty) return;
            if (!hashes.TryGetValue(glyph.GlyphTypeface, out var hash))
                hashes.Add(glyph.GlyphTypeface, hash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            copied[node] = new(glyph.Characters.Span.ToString(), glyph.BaselineOrigin,
                glyph.FontRenderingEmSize, hash, glyph.GlyphInfos.All(info => info.GlyphIndex != 0));
        }))
        { using var context = drawing.Open(); view.Render(context); }
        return Visit(drawing, Matrix.Identity).ToArray();

        IEnumerable<PaintedRun> Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var run in Visit(nested, transform)) yield return run;
                else if (child is GlyphRunDrawing glyph && copied.TryGetValue(glyph, out var run))
                    yield return run with { Baseline = run.Baseline.Transform(transform) };
        }
    }
}
