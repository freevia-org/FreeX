using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteMixedCharacterSpacingTests
{
    private const double TrackingPt = 1.5;
    private const double DipPerPoint = 4d / 3;
    private static readonly Color FirstColor = Color.Parse("#235F91");
    private static readonly Color SecondColor = Color.Parse("#602B80");
    private static readonly HashSet<Color> NoteColors = [FirstColor, SecondColor];
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoteTextRetainsCharacterSpacingIndependentlyForEachAuthoredRun(bool endnote) => Session.Dispatch(() =>
    {
        var baseline = CaptureWidth(endnote, firstTrackingPt: 0, secondTrackingPt: 0);
        var uniformControl = CaptureWidth(endnote, firstTrackingPt: TrackingPt, secondTrackingPt: TrackingPt);
        var mixed = CaptureWidth(endnote, firstTrackingPt: TrackingPt, secondTrackingPt: 0);
        var condensed = CaptureWidth(endnote, firstTrackingPt: TrackingPt, secondTrackingPt: -0.75);

        // Uniform tracking proves the retained glyph-run probe observes Avalonia's manual
        // tracking path. The mixed fixture uses the same authored text, font, colors and run
        // boundaries; only the second run's character-spacing value differs.
        uniformControl.Should().BeApproximately(baseline + 4 * TrackingPt * DipPerPoint, .01);
        mixed.Should().BeApproximately(baseline + 2 * TrackingPt * DipPerPoint, .01,
            "Word's run spacing applies to the two text elements in the first note run only");
        condensed.Should().BeApproximately(baseline + 2 * (TrackingPt - 0.75) * DipPerPoint, .01,
            "positive tracking in one run and negative tracking in another remain independent");
    }, CancellationToken.None);

    private static double CaptureWidth(bool endnote, double firstTrackingPt, double secondTrackingPt)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        var body = new Paragraph("BODY");
        body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        document.Blocks.Add(body);

        var firstFormatting = DocumentEmbeddedFontTests.Formatting() with
        {
            FontSizePt = 12,
            ColorHex = "#235F91",
            CharacterSpacingPt = firstTrackingPt,
        };
        var secondFormatting = DocumentEmbeddedFontTests.Formatting() with
        {
            FontSizePt = 12,
            ColorHex = "#602B80",
            CharacterSpacingPt = secondTrackingPt,
        };
        var note = new Paragraph();
        note.Runs.Clear();
        note.Runs.Add(new Run("AA", firstFormatting));
        note.Runs.Add(new Run("BB", secondFormatting));
        if (endnote)
        {
            var owner = new Endnote(1);
            owner.Content.Add(note);
            document.Endnotes.Add(1, owner);
        }
        else
        {
            var owner = new Footnote(1);
            owner.Content.Add(note);
            document.Footnotes.Add(1, owner);
        }

        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var painted = BodyTableGlyphPdfSaveTests.Capture(
            context => view.Render(context), sourceColors: NoteColors);
        painted.Text.Should().Be("AABB", "the measured glyph runs must belong to this note only");
        painted.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty();

        // Preserve the model as the reference fixture: rendering must not normalize the two
        // authored run spacings to the single value currently accepted by the note text source.
        note.Runs.Select(run => run.Formatting.CharacterSpacingPt).Should()
            .Equal(firstTrackingPt, secondTrackingPt);

        var glyphs = BodyTableGlyphPdfSaveTests.PhysicalGlyphs(painted);
        return glyphs.Max(glyph => glyph.XDip + glyph.AdvanceDip) - glyphs.Min(glyph => glyph.XDip);
    }
}
