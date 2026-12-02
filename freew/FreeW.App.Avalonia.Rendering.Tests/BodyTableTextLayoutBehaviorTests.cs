using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyTableTextLayoutBehaviorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NfdAndNfcPaintTheSameAuthoredFontGlyphsAndAdvances(bool bold) => Session.Dispatch(() =>
    {
        using var nfd = new Fixture("e\u0301", bold);
        using var nfc = new Fixture("\u00e9", bold);
        var actual = Paint.PhysicalGlyphs(Paint.Capture(context => nfd.View.Render(context)));
        var control = Paint.PhysicalGlyphs(Paint.Capture(context => nfc.View.Render(context)));
        var font = DocumentEmbeddedFontTests.Hash(nfc.Font);
        control.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontSHA256 == font);
        Write("canonical-" + bold, new { actual, control, sourceFontSHA256 = font });
        nfd.AssertSource("e\u0301"); nfc.AssertSource("\u00e9");
        Paint.AssertPhysicalEquivalent(actual, control);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SameFormatAdjacentRunsKeepTheCombiningClusterIntact(bool bold) => Session.Dispatch(() =>
    {
        using var split = new Fixture("e\u0301", bold, splitRuns: true);
        using var intact = new Fixture("e\u0301", bold);
        var observed = Paint.Capture(context => split.View.Render(context));
        var reference = Paint.TypedDefaultReference(Paint.Capture(context => intact.View.Render(context)), "e\u0301");
        var actual = Paint.PhysicalGlyphs(observed); var expected = Paint.PhysicalGlyphs(reference);
        expected.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.FontSHA256 == DocumentEmbeddedFontTests.Hash(split.Font));
        Write("split-run-" + bold, new { actual, expected });
        split.Paragraph.Runs.Select(run => run.Text).Should().Equal("e", "\u0301");
        split.AssertSource("e\u0301"); intact.AssertSource("e\u0301");
        Paint.AssertPhysicalEquivalent(actual, expected);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WrappedCellPointerAndKeyboardUseLegalTextElementStops(bool bold) => Session.Dispatch(() =>
    {
        const string nfdText = "e\u0301 e\u0301 e\u0301 e\u0301 e\u0301 e\u0301 e\u0301 e\u0301";
        const string nfcText = "\u00e9 \u00e9 \u00e9 \u00e9 \u00e9 \u00e9 \u00e9 \u00e9";
        using var nfc = new Fixture(nfcText, bold, widthPt: 36);
        var control = nfc.CaretStops();
        control.Select(stop => stop.Y).Distinct().Should().HaveCountGreaterThan(1,
            "the independent NFC positive control must actually wrap before testing wrap behavior");
        using var nfd = new Fixture(nfdText, bold, widthPt: 36);
        var actual = nfd.CaretStops();
        Write("wrap-" + bold, new { actual, control, rowAfterNfd = nfd.View.GetBlockTop(2), rowAfterNfc = nfc.View.GetBlockTop(2) });
        var legal = Boundaries(nfdText);
        for (var index = 0; index + 1 < actual.Length; index++)
        {
            var start = actual[index]; var end = actual[index + 1];
            // A wrapped edge has two affinities; probe only positive-width spans on one row.
            if (Math.Abs(start.Y - end.Y) > 0.01 || end.X <= start.X + 0.01) continue;
            foreach (var fraction in new[] { 0.25, 0.75 })
            {
                nfd.Click(new Point(start.X + (end.X - start.X) * fraction, start.Y + 2));
                nfd.AssertOwner();
                legal.Should().Contain(nfd.View.CellCaretInfo!.Value.Offset,
                    "a pointer trailing edge must not stop between a base and its combining mark");
            }
        }
        nfd.Place(0);
        for (var index = 1; index < legal.Length; index++)
        {
            SendKey(nfd.View, Key.Right);
            nfd.AssertOwner();
            nfd.View.CellCaretInfo!.Value.Offset.Should().Be(legal[index]);
        }
        SendKey(nfd.View, Key.Home); legal.Should().Contain(nfd.View.CellCaretInfo!.Value.Offset);
        SendKey(nfd.View, Key.End); legal.Should().Contain(nfd.View.CellCaretInfo!.Value.Offset);
        actual.Should().HaveCount(control.Length);
        for (var index = 0; index < actual.Length; index++)
        {
            (actual[index].X - actual[0].X).Should().BeApproximately(control[index].X - control[0].X, 0.01);
            (actual[index].Y - actual[0].Y).Should().BeApproximately(control[index].Y - control[0].Y, 0.01);
        }
        nfd.View.GetBlockTop(2).Should().BeApproximately(nfc.View.GetBlockTop(2), 0.01,
            "equivalent shaped lines must reserve the same row height");
        nfd.AssertSource(nfdText); nfc.AssertSource(nfcText);
    }, CancellationToken.None);

    [Fact]
    public Task SelectedCombiningClusterReplacementRestoresCellOwnerTextAndCaretThroughUndoRedo() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture("ae\u0301z");
        fixture.Place(1);
        SendKey(fixture.View, Key.Right, KeyModifiers.Shift);
        fixture.AssertOwner();
        fixture.View.CellCaretInfo!.Value.Offset.Should().Be(3);
        fixture.View.SelectedText.Should().Be("e\u0301");
        fixture.View.InsertText("X");
        fixture.AssertSource("aXz"); fixture.View.CellCaretInfo!.Value.Offset.Should().Be(2);
        fixture.View.Undo(); fixture.Layout();
        fixture.AssertSource("ae\u0301z"); fixture.AssertOwner();
        fixture.View.SelectedText.Should().Be("e\u0301");
        fixture.View.CellCaretInfo!.Value.Offset.Should().Be(3);
        fixture.View.Redo(); fixture.Layout();
        fixture.AssertSource("aXz"); fixture.AssertOwner();
        fixture.View.CellCaretInfo!.Value.Offset.Should().Be(2);
    }, CancellationToken.None);

    [Fact]
    public Task OrdinaryAsciiCellPointerNavigationAndHistoryRemainCompatible() => Session.Dispatch(() =>
    {
        using var fixture = new Fixture("abcd");
        fixture.Place(0); var start = new Point(fixture.View.CaretLeft, fixture.View.CaretTop);
        fixture.Place(1); var end = new Point(fixture.View.CaretLeft, fixture.View.CaretTop);
        (end.X - start.X).Should().BeGreaterThan(0);
        fixture.Click(new Point(start.X + (end.X - start.X) * 0.75, start.Y + 2));
        fixture.AssertOwner(); fixture.View.CellCaretInfo!.Value.Offset.Should().Be(1);
        SendKey(fixture.View, Key.Right, KeyModifiers.Shift);
        fixture.View.SelectedText.Should().Be("b");
        fixture.View.InsertText("X"); fixture.AssertSource("aXcd");
        fixture.View.Undo(); fixture.Layout(); fixture.AssertSource("abcd");
        fixture.View.SelectedText.Should().Be("b"); fixture.AssertOwner();
        fixture.View.Redo(); fixture.Layout(); fixture.AssertSource("aXcd"); fixture.AssertOwner();
    }, CancellationToken.None);

    [Theory]
    [InlineData("e\u0301")]
    [InlineData("\u00e9")]
    [InlineData("ordinary ASCII")]
    public Task ActualPdfSaveReadbackPreservesAuthoredCellUtf16(string text) => Session.Dispatch(() =>
    {
        // No surrounding-body sentinels in this single-cell Unicode transport fixture.
        var (document, paragraph) = Paint.Document(text, wordDefaultOff: true);
        using var view = Paint.Layout(document);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        Paint.SaveEvidence("readback-" + Convert.ToHexStringLower(System.Text.Encoding.UTF8.GetBytes(text)) + ".pdf", output.ToArray());
        output.Position = 0;
        var readback = PdfTextReader.Read(output);
        readback.Paragraphs.Select(item => item.PlainText).Should().Equal(text);
        paragraph.PlainText.Should().Be(text);
    }, CancellationToken.None);

    private static int[] Boundaries(string text) => [.. StringInfo.ParseCombiningCharacters(text), text.Length];
    private static void SendKey(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
        view.RaiseEvent(args);
        args.Handled.Should().BeTrue("the routed input must reach the production editor handler");
    }
    private static void Write(string name, object value) =>
        Paint.SaveEvidence("behavior-" + name + ".json", JsonSerializer.SerializeToUtf8Bytes(value));
    private sealed record Stop(int Offset, double X, double Y);

    private sealed class Fixture : IDisposable
    {
        public DocumentView View { get; }
        public Window Window { get; }
        public byte[] Font { get; }
        private readonly bool _bold;
        public Paragraph Paragraph => ((Table)View.Document.Blocks[1]).Rows[0].Cells[0].Paragraphs.Single();
        public Fixture(string text, bool bold = false, double widthPt = 180, bool splitRuns = false)
        {
            _bold = bold;
            var (document, paragraph) = Paint.Document(text, bold, wordDefaultOff: true);
            var table = (Table)document.Blocks[0];
            table.PreferredWidthPt = widthPt; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(widthPt);
            table.DefaultCellMargins = new TableCellMargins(0, 0, 0, 0);
            if (splitRuns)
            {
                var format = paragraph.Runs.Single().Formatting;
                paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("e", format)); paragraph.Runs.Add(new Run("\u0301", format));
            }
            document.Blocks.Insert(0, new Paragraph("preceding body untouched"));
            document.Blocks.Add(new Paragraph("following body untouched"));
            Font = DocumentEmbeddedFontTests.FontBytes(document, bold).ToArray();
            View = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            View.LoadDocument(document);
            Window = new Window { Width = 816, Height = 1200, Content = View };
            try
            {
                Window.Show(); View.Focus().Should().BeTrue();
                Layout(); Place(0);
                View.IsEffectivelyVisible.Should().BeTrue(); View.IsFocused.Should().BeTrue();
                TopLevel.GetTopLevel(View).Should().BeSameAs(Window);
                AssertOwner();
            }
            catch { Window.Close(); View.Dispose(); throw; }
        }
        public void Layout()
        {
            View.Measure(new Size(816, 1200)); View.Arrange(new Rect(0, 0, 816, 1200));
        }
        public void Place(int offset) { View.PlaceCaretInCell(1, 0, 0, 0, offset); AssertOwner(); }
        public Stop[] CaretStops() => Boundaries(Paragraph.PlainText).Select(offset =>
        {
            Place(offset); return new Stop(offset, View.CaretLeft, View.CaretTop);
        }).ToArray();
        public void Click(Point point)
        {
            var windowPoint = View.TranslatePoint(point, Window);
            windowPoint.Should().NotBeNull();
            Window.MouseDown(windowPoint!.Value, MouseButton.Left);
            Window.MouseUp(windowPoint.Value, MouseButton.Left);
            View.IsFocused.Should().BeTrue();
        }
        public void AssertOwner()
        {
            View.CellCaretInfo.Should().NotBeNull();
            var owner = View.CellCaretInfo!.Value;
            (owner.TableBlock, owner.Row, owner.Col, owner.ParaIdx).Should().Be((1, 0, 0, 0));
        }
        public void AssertSource(string expected)
        {
            Paragraph.PlainText.Should().Be(expected);
            ((Paragraph)View.Document.Blocks[0]).PlainText.Should().Be("preceding body untouched");
            ((Paragraph)View.Document.Blocks[2]).PlainText.Should().Be("following body untouched");
            DocumentEmbeddedFontTests.FontBytes(View.Document, _bold).Should().Equal(Font);
        }
        public void Dispose() { Window.Close(); View.Dispose(); }
    }
}
