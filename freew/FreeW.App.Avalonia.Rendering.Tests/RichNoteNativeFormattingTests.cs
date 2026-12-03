using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;
using SkiaSharp;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RichNoteNativeFormattingTests
{
    private const string BlueTag = "BLUE_NOTE_A";
    private const string PurpleTag = "PURPLE_NOTE_B";
    private const string HiddenTag = "HIDDEN_RAW_NOTE";
    private const string CachedTag = "CACHED_RAW_NOTE";
    private static readonly Color Blue = Color.Parse("#235F91");
    private static readonly Color Purple = Color.Parse("#602B80");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AuthoredNoteRunFormattingReachesNativeGlyphsAndPixels(bool endnote) => Session.Dispatch(() =>
    {
        var fixture = Document(endnote);
        var source = fixture.Document;
        var roots = source.Blocks.ToArray();
        var paragraphs = source.Blocks.OfType<Paragraph>().Append(fixture.Note).Select(paragraph =>
            new ParagraphSource(paragraph, paragraph.Formatting, paragraph.MarkFormatting,
                paragraph.Runs.Select(run => new RunSource(run, run.Text, run.Formatting,
                    run.FieldKind, run.FieldCodeVisible, run.FootnoteId, run.EndnoteId)).ToArray())).ToArray();
        var font = source.EmbeddedFonts.Single();
        var regular = DocumentEmbeddedFontTests.FontBytes(source, false);
        var bold = DocumentEmbeddedFontTests.FontBytes(source, true);
        var regularHash = DocumentEmbeddedFontTests.Hash(regular);
        var boldHash = DocumentEmbeddedFontTests.Hash(bold);
        using var view = BodyTableGlyphPdfSaveTests.Layout(source);
        var glyphs = Glyphs(view);
        var png = NativePixels(view);
        using var image = SKBitmap.Decode(png);
        var characters = glyphs.SelectMany(run => run.Text.Select(character => (Character: character, Run: run))).ToArray();
        var text = new string(characters.Select(item => item.Character).ToArray());
        var blueRuns = TagRuns(BlueTag);
        var purpleRuns = TagRuns(PurpleTag);
        var noteBounds = Bounds(blueRuns.Concat(purpleRuns));
        var nativeNoteInk = CountPixels(image, noteBounds.Inflate(2), IsDark);
        var nativeBlue = CountPixels(image, noteBounds.Inflate(2), IsBlue);
        var nativePurple = CountPixels(image, noteBounds.Inflate(2), IsPurple);
        Observe(endnote, png, new { glyphs, text, noteBounds, nativeNoteInk, nativeBlue, nativePurple, regularHash, boldHash });

        // Establish unchanged rich source ownership before testing the rendering defect.
        source.Blocks.Should().Equal(roots);
        if (endnote)
        {
            source.Endnotes.Should().ContainSingle(); source.Footnotes.Should().BeEmpty();
            source.Endnotes[1].Should().BeSameAs(fixture.Owner);
            source.Endnotes[1].Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Note);
        }
        else
        {
            source.Footnotes.Should().ContainSingle(); source.Endnotes.Should().BeEmpty();
            source.Footnotes[1].Should().BeSameAs(fixture.Owner);
            source.Footnotes[1].Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Note);
        }
        foreach (var paragraph in paragraphs)
        {
            paragraph.Source.Formatting.Should().BeSameAs(paragraph.Formatting);
            paragraph.Source.MarkFormatting.Should().BeSameAs(paragraph.Mark);
            paragraph.Source.Runs.Should().Equal(paragraph.Runs.Select(item => item.Source));
            foreach (var run in paragraph.Runs)
            {
                run.Source.Text.Should().Be(run.Text); run.Source.Formatting.Should().BeSameAs(run.Formatting);
                run.Source.FieldKind.Should().Be(run.Field); run.Source.FieldCodeVisible.Should().Be(run.CodeVisible);
                run.Source.FootnoteId.Should().Be(run.Footnote); run.Source.EndnoteId.Should().Be(run.Endnote);
            }
        }
        source.EmbeddedFonts.Should().ContainSingle().Which.Should().BeSameAs(font);
        DocumentEmbeddedFontTests.FontBytes(source, false).Should().BeSameAs(regular);
        DocumentEmbeddedFontTests.FontBytes(source, true).Should().BeSameAs(bold);
        DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash);
        DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);

        // These guards identify real note text independently of its current (possibly black)
        // pigment. Losing authored color must be a target RED, not a missing-note fixture error.
        blueRuns.Should().NotBeEmpty(); purpleRuns.Should().NotBeEmpty();
        text.Split(BlueTag, StringSplitOptions.None).Should().HaveCount(2);
        text.Split(PurpleTag, StringSplitOptions.None).Should().HaveCount(2);
        blueRuns.Concat(purpleRuns).Should().OnlyContain(run => run.NonzeroGlyphs && run.Ink.Height > 0);
        nativeNoteInk.Should().BeGreaterThan(20, "the identified note glyphs must actually paint native pixels");
        var code = DocumentFieldDisplayPlanner.ResolveCode(RunFieldKind.PageNumber);
        string.Concat(text.Where(character => !char.IsWhiteSpace(character))).Should().Contain(
            string.Concat(code.Where(character => !char.IsWhiteSpace(character))),
            "the source-defined code-visible field must retain its displayed code");
        text.Should().NotContain(CachedTag).And.NotContain(HiddenTag,
            "note field-code and hidden-run projection must survive a rich layout path");

        blueRuns.Should().OnlyContain(run => run.Color == Blue && run.FontHash == regularHash
            && Math.Abs(run.EmSizeDip - 10 * 4d / 3) < .0001);
        purpleRuns.Should().OnlyContain(run => run.Color == Purple && run.FontHash == boldHash
            && Math.Abs(run.EmSizeDip - 16 * 4d / 3) < .0001);
        nativeBlue.Should().BeGreaterThan(5, "the authored regular blue run must paint blue ink");
        nativePurple.Should().BeGreaterThan(5, "the authored bold purple run must paint purple ink");

        PaintedRun[] TagRuns(string tag)
        {
            var start = text.IndexOf(tag, StringComparison.Ordinal);
            return start < 0 ? [] : characters.Skip(start).Take(tag.Length).Select(item => item.Run).Distinct().ToArray();
        }
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Note, object Owner);
    private sealed record RunSource(Run Source, string Text, RunFormatting Formatting, RunFieldKind Field,
        bool CodeVisible, int? Footnote, int? Endnote);
    private sealed record ParagraphSource(Paragraph Source, ParagraphFormatting Formatting, RunFormatting? Mark, RunSource[] Runs);

    private static Fixture Document(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        var body = new Paragraph(); body.Runs.Clear();
        body.Runs.Add(new Run("BODY_ANCHOR ", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#16713D" }));
        body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
        document.Blocks.Add(body);
        var note = new Paragraph(); note.Runs.Clear();
        note.Runs.Add(new Run(BlueTag + " ", DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 10, ColorHex = "#235F91" }));
        note.Runs.Add(new Run(PurpleTag + " ", DocumentEmbeddedFontTests.Formatting(true) with { FontSizePt = 16, ColorHex = "#602B80" }));
        note.Runs.Add(new Run(HiddenTag + " ", DocumentEmbeddedFontTests.Formatting() with { Hidden = true }));
        var field = Run.PageNumberField(DocumentEmbeddedFontTests.Formatting());
        field.Text = CachedTag; field.FieldCodeVisible = true; note.Runs.Add(field);
        if (endnote)
        {
            var owner = new Endnote(1); owner.Content.Add(note); document.Endnotes.Add(1, owner);
            return new(document, note, owner);
        }
        else
        {
            var owner = new Footnote(1); owner.Content.Add(note); document.Footnotes.Add(1, owner);
            return new(document, note, owner);
        }
    }

    private sealed record PaintedRun(string Text, Color Color, Rect Ink, double EmSizeDip, string FontHash, bool NonzeroGlyphs);

    private static PaintedRun[] Glyphs(DocumentView view)
    {
        var copied = new Dictionary<GlyphRunDrawing, PaintedRun>(ReferenceEqualityComparer.Instance);
        var fonts = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        // Copy borrowed glyph data during the public notification; hash each actual face once.
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush
                || string.IsNullOrWhiteSpace(glyph.Characters.Span.ToString())) return;
            if (!fonts.TryGetValue(glyph.GlyphTypeface, out var hash))
                fonts.Add(glyph.GlyphTypeface, hash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            copied[node] = new(glyph.Characters.Span.ToString(), brush.Color, glyph.InkBounds,
                glyph.FontRenderingEmSize, hash, glyph.GlyphInfos.All(info => info.GlyphIndex != 0));
        }))
        { using var context = drawing.Open(); view.Render(context); }
        return Visit(drawing, Matrix.Identity).ToArray();

        IEnumerable<PaintedRun> Visit(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var nestedRun in Visit(nested, transform)) yield return nestedRun;
                else if (child is GlyphRunDrawing glyph && copied.TryGetValue(glyph, out var run))
                    yield return run with { Ink = run.Ink.TransformToAABB(transform) };
        }
    }

    private static Rect Bounds(IEnumerable<PaintedRun> source)
    {
        var runs = source.ToArray(); if (runs.Length == 0) return default;
        var left = runs.Min(run => run.Ink.Left); var top = runs.Min(run => run.Ink.Top);
        return new Rect(left, top, runs.Max(run => run.Ink.Right) - left, runs.Max(run => run.Ink.Bottom) - top);
    }

    private static byte[] NativePixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1200), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream(); bitmap.Save(output); return output.ToArray();
    }

    private static bool IsDark(SKColor p) => p.Alpha == 255 && Math.Min(p.Red, Math.Min(p.Green, p.Blue)) < 180;
    private static bool IsBlue(SKColor p) => p.Alpha == 255 && p.Blue > p.Green + 15 && p.Green > p.Red + 15;
    private static bool IsPurple(SKColor p) => p.Alpha == 255 && p.Blue > p.Red + 15 && p.Red > p.Green + 15;
    private static int CountPixels(SKBitmap image, Rect bounds, Func<SKColor, bool> matches)
    {
        var count = 0;
        for (var y = Math.Max(0, (int)Math.Floor(bounds.Top)); y < Math.Min(image.Height, (int)Math.Ceiling(bounds.Bottom)); y++)
        for (var x = Math.Max(0, (int)Math.Floor(bounds.Left)); x < Math.Min(image.Width, (int)Math.Ceiling(bounds.Right)); x++)
            if (matches(image.GetPixel(x, y))) count++;
        return count;
    }

    private static void Observe(bool endnote, byte[] png, object scalar)
    {
        if (Environment.GetEnvironmentVariable("FREEX_RICH_NOTE_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var name = endnote ? "endnote" : "footnote";
        File.WriteAllBytes(Path.Combine(directory, name + "-native1x.png"), png);
        File.WriteAllText(Path.Combine(directory, name + "-observations.json"),
            JsonSerializer.Serialize(scalar, new JsonSerializerOptions { WriteIndented = true }));
    }
}
