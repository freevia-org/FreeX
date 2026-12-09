using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Additive public-route controls. Existing lifecycle/recovery fixture and drawing recorder are
// reused unchanged through their partial test class. No production case-projection oracle.
public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    [Fact]
    public Task BodyAllCapsTurkishDottedIHasLiteralGlyphsAndUnchangedNativeSource() => Run(() =>
    {
        Paint.PaintSnapshot expected;
        using (var literal = new Fixture("İ I", "İ", document => BodyCapsTypography(document, false, "tr-TR")))
        {
            expected = Capture(literal.View);
            expected.Text.Should().Be("İ I");
            Paint.PhysicalGlyphs(expected).Should().HaveCount(3);
            literal.AssertUntouched();
        }
        using var fixture = new Fixture("i I", "i", document => BodyCapsTypography(document, true, "tr-TR"));
        AssertPaint(fixture.View, expected);
        var client = Client(fixture.View); client.SurroundingText.Should().Be("i I");
        fixture.View.SelectedText.Should().Be("i");
        var native = BodyCapsNative(fixture.View); var snapshot = native.GetCompositionSnapshot();
        snapshot.Should().NotBeNull(); snapshot!.Text.Should().Be("i I");
        snapshot.Selection.Should().Be(new TextCompositionRange(0, 1));
        BodyCapsPdfOutlines(fixture.View).Should().Equal(
            Paint.PhysicalGlyphs(expected).Select(glyph => glyph.OutlineSHA256));
        fixture.AssertUntouched();
    });

    [Fact]
    public Task BodyAllCapsWrapPointerNativeRangeAndLineAffinityMatchLiteralLayout() => Run(() =>
    {
        const string source = "iiii mmmm iiii mmmm target iiii mmmm";
        const string visible = "IIII MMMM IIII MMMM TARGET IIII MMMM";
        var start = source.IndexOf("target", StringComparison.Ordinal);
        BodyCapsWrapReference expected;
        using (var literal = new Fixture(visible, "TARGET", document => BodyCapsTypography(document, false, wrapped: true)))
        {
            var paint = Capture(literal.View); paint.Text.Should().Be(visible);
            paint.Runs.Select(run => run.Baseline.Y).Distinct().Count().Should().BeGreaterThan(1);
            var native = BodyCapsNative(literal.View); var snapshot = native.GetCompositionSnapshot()!;
            snapshot.Text.Should().Be(visible);
            var geometry = native.GetCompositionGeometry(snapshot.LeaseId, snapshot.Revision, new(start, 6));
            geometry.Should().NotBeNull(); geometry!.ActualRange.Should().Be(new TextCompositionRange(start, 6));
            var caret = native.GetCompositionGeometry(snapshot.LeaseId, snapshot.Revision, new(start + 2, 0));
            caret.Should().NotBeNull();
            var point = new Point(caret!.Rect.Left + .01, caret.Rect.Center.Y);
            native.GetCompositionIndex(snapshot.LeaseId, snapshot.Revision, point).Should().Be(start + 2);
            BodyCapsPointer(literal, point); var pointer = BodyCapsCaret(literal.View);
            BodyCapsKey(literal.View, Key.Home); var home = BodyCapsCaret(literal.View);
            BodyCapsKey(literal.View, Key.End); var end = BodyCapsCaret(literal.View);
            home.Selection.Start.Should().BeLessThan(end.Selection.Start);
            home.Rectangle.Y.Should().BeApproximately(end.Rectangle.Y, .001,
                "Home and End must retain this actual visual line, not choose another wrapped occurrence");
            expected = new(paint, geometry.ActualRange, geometry.Rect, point, pointer, home, end);
            literal.AssertUntouched();
        }
        using var fixture = new Fixture(source, "target", document => BodyCapsTypography(document, true, wrapped: true));
        AssertPaint(fixture.View, expected.Paint);
        var current = BodyCapsNative(fixture.View); var initial = current.GetCompositionSnapshot()!;
        initial.Text.Should().Be(source);
        var actual = current.GetCompositionGeometry(initial.LeaseId, initial.Revision, new(start, 6));
        actual.Should().NotBeNull(); actual!.ActualRange.Should().Be(expected.Range);
        AssertRectangle(actual.Rect, expected.RangeRectangle);
        current.GetCompositionIndex(initial.LeaseId, initial.Revision, expected.Pointer).Should().Be(start + 2);
        BodyCapsPointer(fixture, expected.Pointer); AssertBodyCapsCaret(BodyCapsCaret(fixture.View), expected.PointerCaret);
        BodyCapsKey(fixture.View, Key.Home); AssertBodyCapsCaret(BodyCapsCaret(fixture.View), expected.Home);
        BodyCapsKey(fixture.View, Key.End); AssertBodyCapsCaret(BodyCapsCaret(fixture.View), expected.End);
        var selection = Client(fixture.View).Selection;
        fixture.View.SelectedText.Should().Be(source[Math.Min(selection.Start, selection.End)..Math.Max(selection.Start, selection.End)]);
        BodyCapsNative(fixture.View).GetCompositionSnapshot()!.Text.Should().Be(source);
        fixture.AssertUntouched();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BodyAllCapsMarkedDraftIsVisualOnlyAndPdfRemainsCanonical(bool wrapped) => Run(() =>
    {
        var draft = wrapped ? new string('m', 24) : "mix";
        var visibleDraft = wrapped ? new string('M', 24) : "MIX";
        var expected = BodyCapsMarkedReference(visibleDraft, wrapped);
        expected.CanonicalDrawing.Strokes.Should().BeEmpty();
        if (wrapped) expected.Spans.Length.Should().BeGreaterThan(1);
        else expected.Spans.Should().ContainSingle();
        Paint.PaintSnapshot canonical;
        using (var literal = new Fixture("LEFTTARGETRIGHT", "TARGET", document => BodyCapsTypography(document, false, wrapped: wrapped)))
        {
            canonical = Capture(literal.View); canonical.Text.Should().Be("LEFTTARGETRIGHT");
            literal.AssertUntouched();
        }
        using var fixture = new Fixture(configure: document => BodyCapsTypography(document, true, wrapped: wrapped));
        var native = BodyCapsNative(fixture.View); var initial = native.GetCompositionSnapshot();
        initial.Should().NotBeNull(); initial!.Text.Should().Be(SourceText);
        initial.Selection.Should().Be(new TextCompositionRange(4, 6));
        var marked = native.ApplyComposition(new(initial.LeaseId, initial.Revision, 1,
            TextCompositionOperation.SetMarked, draft, null, new(draft.Length, 0)));
        marked.Status.Should().Be(TextCompositionStatus.Handled); marked.Effect.Should().Be(TextCompositionEffect.Draft);
        marked.Snapshot.Should().NotBeNull(); marked.Snapshot!.LeaseId.Should().Be(initial.LeaseId);
        marked.Snapshot.Text.Should().Be("LEFT" + draft + "RIGHT");
        marked.Snapshot.MarkedRange.Should().Be(new TextCompositionRange(4, draft.Length));
        Layout(fixture.View);
        // Establish genuine transformed draft paint/caret/underline before testing nonpublication.
        AssertPaint(fixture.View, expected.Paint); AssertRectangle(Client(fixture.View).CursorRectangle, expected.Caret);
        var drawing = CaptureDecorationDrawing(fixture.View);
        AssertMarkedSpanCoverage(drawing.Strokes, expected.Spans);
        drawing.BlackFills.Should().Contain(rect => SameDecorationRect(rect, expected.Caret));
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();
        BodyCapsPdfOutlines(fixture.View).Should().Equal(
            Paint.PhysicalGlyphs(canonical).Select(glyph => glyph.OutlineSHA256),
            "PDF must use canonical uppercase source glyphs, never the transient draft's glyphs");
        AssertPaint(fixture.View, expected.Paint); fixture.AssertUntouched();
        var canceled = native.ApplyComposition(new(initial.LeaseId, marked.Snapshot.Revision, 2,
            TextCompositionOperation.Cancel, "", null, null));
        canceled.Status.Should().Be(TextCompositionStatus.Handled); canceled.Effect.Should().Be(TextCompositionEffect.Canceled);
        Layout(fixture.View); AssertPaint(fixture.View, canonical);
        CaptureDecorationDrawing(fixture.View).Strokes.Should().BeEmpty();
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();
    });

    private static void BodyCapsTypography(TextDocument document, bool caps, string language = "en-US", bool wrapped = false)
    {
        // Explicit existing optional-kerning admission puts the independently authored literal
        // and caps fixtures through the same physical shaping policy. Case expectations are
        // literal strings; they never come from the case projection or a casing library.
        var format = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 11, ColorHex = "#602B80", LanguageTag = language, AllCaps = caps,
            SmallCaps = false, KerningMinSizePt = 8, Ligatures = LigatureMode.NoneExplicit };
        RunOptionalFontFeaturePlanner.Build(format, 11).Kerning.Should().BeTrue("the literal reference must independently use the existing optional-feature shaping route");
        document.DefaultRun = format;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = format };
        foreach (var run in document.Paragraphs.Single().Runs) run.Formatting = format;
        if (wrapped) document.Page.MarginRightPt = 420;
    }

    private sealed record BodyCapsCaretState(TextSelection Selection, Rect Rectangle);
    private sealed record BodyCapsWrapReference(Paint.PaintSnapshot Paint, TextCompositionRange Range,
        Rect RangeRectangle, Point Pointer, BodyCapsCaretState PointerCaret, BodyCapsCaretState Home, BodyCapsCaretState End);

    private static BodyCapsCaretState BodyCapsCaret(DocumentView view)
    { var client = Client(view); return new(client.Selection, client.CursorRectangle); }
    private static void AssertBodyCapsCaret(BodyCapsCaretState actual, BodyCapsCaretState expected)
    { actual.Selection.Should().Be(expected.Selection); AssertRectangle(actual.Rectangle, expected.Rectangle); }
    private static ITextCompositionClient BodyCapsNative(DocumentView view)
    { var client = Client(view); client.Should().BeAssignableTo<ITextCompositionClient>(); return (ITextCompositionClient)client; }
    private static void BodyCapsKey(DocumentView view, Key key)
    {
        var input = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        view.RaiseEvent(input); input.Handled.Should().BeTrue();
    }
    private static void BodyCapsPointer(Fixture fixture, Point point)
    {
        var windowPoint = fixture.View.TranslatePoint(point, fixture.Window); windowPoint.Should().NotBeNull();
        fixture.Window.MouseDown(windowPoint!.Value, MouseButton.Left); fixture.Window.MouseUp(windowPoint.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static DecorationExpectation BodyCapsMarkedReference(string visibleDraft, bool wrapped)
    {
        var text = "LEFT" + visibleDraft + "RIGHT";
        using var literal = new Fixture(text, visibleDraft, document => BodyCapsTypography(document, false, wrapped: wrapped));
        var paint = Capture(literal.View); paint.Text.Should().Be(text);
        var glyphs = Paint.PhysicalGlyphs(paint); glyphs.Should().HaveCount(text.Length);
        var selected = glyphs.Select((glyph, index) => (Glyph: glyph, Index: index))
            .Where(item => item.Index >= 4 && item.Index < 4 + visibleDraft.Length).ToArray();
        var client = Client(literal.View); var spans = new List<MarkedSpan>();
        foreach (var line in selected.GroupBy(item => item.Glyph.YDip))
        {
            var values = line.ToArray(); var interior = values[values.Length / 2].Index;
            client.Selection = new TextSelection(interior, interior); Layout(literal.View);
            var caret = client.CursorRectangle;
            caret.Top.Should().BeLessThan(line.Key); caret.Bottom.Should().BeGreaterThan(line.Key);
            spans.Add(new(values.Min(item => item.Glyph.XDip),
                values.Max(item => item.Glyph.XDip + item.Glyph.AdvanceDip), line.Key, caret.Bottom));
        }
        client.Selection = new TextSelection(4 + visibleDraft.Length, 4 + visibleDraft.Length); Layout(literal.View);
        literal.AssertUntouched();
        return new(paint, client.CursorRectangle, spans.ToArray(), CaptureDecorationDrawing(literal.View));
    }

    private static string[] BodyCapsPdfOutlines(DocumentView view)
    {
        using var stream = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, stream).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(stream.ToArray()); pdf.NumberOfPages.Should().Be(1);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        encoded.Should().NotBeEmpty();
        return encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!);
            using var face = SKTypeface.FromData(data); face.Should().NotBeNull();
            using var font = new SKFont(face, 16); using var path = font.GetGlyphPath(item.Gid);
            return path is null ? "no-outline" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
        }).ToArray();
    }
}
