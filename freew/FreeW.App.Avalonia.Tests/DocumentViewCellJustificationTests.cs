using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellJustificationTests
{
    [Fact]
    public async Task WrappedCellText_JustifiesNonFinalLinesInLayoutAndPdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "alpha bravo charlie delta echo foxtrot golf hotel india juliet kilo lima "
                + "mango nectar olive pepper quartz river silver tender umber velvet willow yellow";

            DocumentView Create(TextAlignment alignment)
            {
                var doc = TextDocument.CreateEmpty();
                doc.Page.WidthPt = 320;
                doc.Page.HeightPt = 600;
                doc.Page.MarginLeftPt = 36;
                doc.Page.MarginRightPt = 36;
                doc.Blocks.Clear();
                var table = Table.Create(1, 1);
                var paragraphs = table.Rows[0].Cells[0].Paragraphs;
                paragraphs.Clear();
                paragraphs.Add(new Paragraph(text)
                {
                    Formatting = ParagraphFormatting.Default with { Alignment = alignment }
                });
                doc.Blocks.Add(table);
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(900, 1000));
                return view;
            }

            var left = Create(TextAlignment.Left);
            var justified = Create(TextAlignment.Justify);
            var leftGlyphs = left.GetPlacedForBlock(0).Where(g => g.Ch != '\0').ToArray();
            var justifiedGlyphs = justified.GetPlacedForBlock(0).Where(g => g.Ch != '\0').ToArray();
            var lines = justifiedGlyphs.GroupBy(g => g.Y).OrderBy(g => g.Key).ToArray();
            lines.Length.Should().BeGreaterThan(1);
            var first = lines[0].Where(g => g.Ch != ' ').ToArray();
            var leftFirst = leftGlyphs.Where(g => Math.Abs(g.Y - leftGlyphs[0].Y) < 0.1 && g.Ch != ' ').ToArray();
            first.Max(g => g.X + g.W).Should().BeGreaterThan(leftFirst.Max(g => g.X + g.W) + 1);

            // The final line remains at natural spacing, including its internal words.
            var last = lines[^1].ToArray();
            var leftLast = leftGlyphs.Where(g => Math.Abs(g.Y - leftGlyphs[^1].Y) < 0.1).ToArray();
            last.Length.Should().Be(leftLast.Length);
            for (var i = 0; i < last.Length; i++)
            {
                last[i].Ch.Should().Be(leftLast[i].Ch);
                last[i].X.Should().BeApproximately(leftLast[i].X, 0.1);
            }

            var pdfText = justified.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var alpha = pdfText.Single(op => op.Text.StartsWith("alpha", StringComparison.Ordinal));
            var bravo = pdfText.Single(op => op.Text.StartsWith("bravo", StringComparison.Ordinal));
            var alphaGlyph = justifiedGlyphs[0];
            var bravoGlyph = justifiedGlyphs.First(g => g.Ch == 'b');
            (bravo.X - alpha.X).Should().BeApproximately((bravoGlyph.X - alphaGlyph.X) * 0.75, 0.1);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task JustifiedSpace_UsesItsExpandedAdvanceForCaretAndSelection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Page.WidthPt = 320;
            doc.Page.HeightPt = 600;
            doc.Page.MarginLeftPt = 36;
            doc.Page.MarginRightPt = 36;
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            var paragraphs = table.Rows[0].Cells[0].Paragraphs;
            paragraphs.Clear();
            paragraphs.Add(new Paragraph("alpha bravo charlie delta echo foxtrot golf hotel india juliet kilo lima "
                + "mango nectar olive pepper quartz river silver tender umber velvet willow yellow")
            {
                Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Justify }
            });
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            var window = new Window { Width = 900, Height = 1000, Content = view };
            window.Show();
            try
            {
                window.Measure(new Size(900, 1000));
                window.Arrange(new Rect(0, 0, 900, 1000));
                var glyphs = view.GetPlacedForBlock(0).Where(g => g.Ch != '\0').ToArray();
                var space = glyphs[5];
                var next = glyphs[6];
                Assert.Equal(' ', space.Ch);
                Assert.Equal('b', next.Ch);
                Assert.True(space.W > 5);
                Assert.Equal(next.X - space.X, space.W, precision: 3);

                void Click(double fraction)
                {
                    view.PlaceCaretInCell(0, 0, 0, 0, 0);
                    var point = new Point(space.X + space.W * fraction, space.Y + space.LineHeight / 2);
                    var rootPoint = view.TranslatePoint(point, window)!.Value;
                    var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
                    view.RaiseEvent(new PointerPressedEventArgs(view, pointer, window, rootPoint, 0,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                        KeyModifiers.None));
                }

                Click(0.25);
                Assert.Equal(5, view.CellCaretInfo!.Value.Offset);
                Click(0.75);
                Assert.Equal(6, view.CellCaretInfo!.Value.Offset);

                view.SetCellTextSelectionForTest(0, 0, 0, 0, 5, 0, 0, 0, 6);
                Assert.Equal(" ", view.SelectedText);
                // Selection painting uses the placed glyph width, including the expanded gap.
                var start = view.CaretRectForTest!.Value;
                view.PlaceCaretInCell(0, 0, 0, 0, 5);
                var other = view.CaretRectForTest!.Value;
                Assert.Equal(space.W, Math.Abs(start.X - other.X), precision: 3);
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
}
