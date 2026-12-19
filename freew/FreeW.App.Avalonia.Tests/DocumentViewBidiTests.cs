using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewBidiTests
{
    [Fact]
    public async Task Bidi_layout_preserves_direction_across_formatting_runs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph { Formatting = ParagraphFormatting.Default with { Rtl = true } };
            paragraph.Runs.Add(new Run("\u05d0\u05d1 "));
            paragraph.Runs.Add(new Run("ABC") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run(" \u05d2\u05d3"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(9);
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[3].X.Should().BeLessThan(glyphs[4].X);
            glyphs[7].X.Should().BeGreaterThan(glyphs[8].X);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Rtl_paragraph_places_mixed_direction_text_and_hits_logical_offsets()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph("\u05d0\u05d1\u05d2 ABC \u05d3\u05d4")
            {
                Formatting = ParagraphFormatting.Default with { Rtl = true }
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 2000));
            var glyphs = view.BidiPlacementsForTest().ToDictionary(p => p.Offset);
            glyphs.Count.Should().Be(10);
            glyphs[0].Rtl.Should().BeTrue();
            glyphs[0].X.Should().BeGreaterThan(glyphs[1].X);
            glyphs[1].X.Should().BeGreaterThan(glyphs[2].X);
            glyphs[4].Rtl.Should().BeFalse();
            glyphs[4].X.Should().BeLessThan(glyphs[5].X);
            view.MoveCaretToBlockForTest(0, 0);
            var caret = view.CaretRectForTest!.Value;
            caret.X.Should().BeApproximately(glyphs[0].X + glyphs[0].Width, 0.1);
            var hit = view.HitTextOffsetForTest(new Point(glyphs[0].X + glyphs[0].Width * 0.2,
                caret.Y + caret.Height / 2))!.Value;
            hit.Offset.Should().Be(1);
        });
        ran.Should().BeTrue();
    }
}
