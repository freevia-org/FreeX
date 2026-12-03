using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceMarkPaintingTests
{
    private const int Id = 47;
    private const string Before = "MARK_BEFORE";
    private const string After = "MARK_AFTER";
    private static readonly Color Purple = Color.Parse("#602B80");
    private static readonly PdfColor PdfPurple = new(0x60, 0x2B, 0x80);
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ExplicitDirectOrStyledMarkerPaintsAtItsAuthoredPositionAndSurvivesPublicPdfSave(bool endnote, bool styled) =>
        Session.Dispatch(() =>
        {
            var fixture = Create(endnote, styled);
            var document = fixture.Document;
            var originalRuns = fixture.Note.Runs.ToArray();
            var originalParagraphs = fixture.Content.ToArray();
            var sourceStates = document.Blocks.OfType<Paragraph>().Concat(fixture.Content).Select(paragraph => new
            {
                Source = paragraph, paragraph.Formatting, paragraph.MarkFormatting,
                Runs = paragraph.Runs.Select(run => new { Source = run, run.Text, run.Formatting,
                    run.StyleId, run.NoteReferenceMark, run.FootnoteId, run.EndnoteId }).ToArray(),
            }).ToArray();
            var raw = fixture.Marker.Formatting;
            var font = document.EmbeddedFonts.Single();
            var regular = DocumentEmbeddedFontTests.FontBytes(document, false);
            var bold = DocumentEmbeddedFontTests.FontBytes(document, true);
            var regularHash = DocumentEmbeddedFontTests.Hash(regular);
            var boldHash = DocumentEmbeddedFontTests.Hash(bold);
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            view.ShowRuler = false; // Document digit counts exclude optional ruler chrome, not note text.

            // Independent, real bundled-font positive control before asserting marker policy.
            // The font must actually draw the requested digit at the explicit authored size.
            var reference = Glyphs(context => context.DrawText(view.Build("3", fixture.Effective), new Point(20, 20)));
            var native = Glyphs(view.Render);
            var nativeText = string.Concat(native.Select(run => run.Text));
            var marked = native.Where(run => run.Color == Purple).ToArray();
            var before = TagRuns(native, Before); var after = TagRuns(native, After);
            var png = Pixels(view);
            using var bitmap = SKBitmap.Decode(png);
            var purplePixels = marked.Sum(run => CountPurple(bitmap, run.Ink.Inflate(2)));
            using var fonts = view.AcquireEmbeddedFontExport();
            using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var content = view.BuildPdfContentForSave(shapedFonts);
            var textOps = content.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>().ToArray();
            using var output = new MemoryStream();
            var report = FreeWAvaloniaPdfExport.Save(view, output);
            var bytes = output.ToArray();
            using var pdf = PdfDocument.Open(bytes);
            var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(page => pdf.GetPage(page).Letters).ToArray();
            var savedText = string.Concat(letters.Select(letter => letter.Value));
            var modelText = string.Concat(textOps.Select(text => text.Text));
            var markerOps = textOps.Where(text => text.Color == PdfPurple).ToArray();
            var markerLetters = letters.Where(letter => letter.Color?.ToRGBValues() is { } rgb
                && Math.Round(rgb.Item1 * 255) == 0x60 && Math.Round(rgb.Item2 * 255) == 0x2B
                && Math.Round(rgb.Item3 * 255) == 0x80).ToArray();
            Observe(endnote, styled, png, bytes, new
            {
                reference, native, nativeText, marked, before, after, purplePixels, regularHash, boldHash,
                modelText, savedText,
                markerOps = markerOps.Select(text => new { text.Text, text.X, text.Y, text.FontSize,
                    text.Face, text.Color, fontHash = text.Shaping?.FontSha256, glyphs = text.Shaping?.Glyphs }),
                markerLetters = markerLetters.Select(letter => new { letter.Value, letter.PointSize,
                    fontName = letter.Font.Name, letter.Font.IsBold, left = letter.GlyphRectangle.Left,
                    bottom = letter.GlyphRectangle.Bottom }),
            });

            // Rendering and Save must not rewrite empty marker text, its raw style, or font bytes.
            fixture.Content.Should().Equal(originalParagraphs);
            fixture.Note.Runs.Should().Equal(originalRuns);
            fixture.Marker.Text.Should().BeEmpty(); fixture.Marker.Formatting.Should().BeSameAs(raw);
            fixture.Marker.StyleId.Should().Be(styled ? "marker-style" : null);
            fixture.Marker.NoteReferenceMark.Should().Be(endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote);
            (endnote ? document.Endnotes[Id].Content : document.Footnotes[Id].Content).Should().BeSameAs(fixture.Content);
            foreach (var paragraph in sourceStates)
            {
                paragraph.Source.Formatting.Should().BeSameAs(paragraph.Formatting);
                paragraph.Source.MarkFormatting.Should().BeSameAs(paragraph.MarkFormatting);
                paragraph.Source.Runs.Should().Equal(paragraph.Runs.Select(run => run.Source));
                foreach (var run in paragraph.Runs)
                {
                    run.Source.Text.Should().Be(run.Text); run.Source.Formatting.Should().BeSameAs(run.Formatting);
                    run.Source.StyleId.Should().Be(run.StyleId); run.Source.NoteReferenceMark.Should().Be(run.NoteReferenceMark);
                    run.Source.FootnoteId.Should().Be(run.FootnoteId); run.Source.EndnoteId.Should().Be(run.EndnoteId);
                }
            }
            document.EmbeddedFonts.Should().ContainSingle().Which.Should().BeSameAs(font);
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().BeSameAs(regular);
            DocumentEmbeddedFontTests.FontBytes(document, true).Should().BeSameAs(bold);
            DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash);
            DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);
            DocumentRunFormattingResolver.Resolve(document, fixture.Note, fixture.Marker).Should().Be(fixture.Effective);
            reference.Should().ContainSingle(); reference[0].Text.Should().Be("3");
            reference[0].FontHash.Should().Be(boldHash);
            reference[0].EmSizeDip.Should().BeApproximately(16 * 4d / 3, .0001);
            reference[0].NonzeroGlyphs.Should().BeTrue(); reference[0].Ink.Width.Should().BeGreaterThan(0);
            before.Should().NotBeEmpty(); after.Should().NotBeEmpty();
            before.Concat(after).Should().OnlyContain(run => run.NonzeroGlyphs && run.FontHash == regularHash);

            // Target policy starts here; all diagnostics are already durable if these are RED.
            string.Concat(marked.Select(run => run.Text)).Should().Be("3");
            marked.Should().OnlyContain(run => run.NonzeroGlyphs && run.FontHash == boldHash
                && Math.Abs(run.EmSizeDip - 16 * 4d / 3) < .0001);
            nativeText.Should().Contain(Before + "3" + After);
            nativeText.Count(character => character == '3').Should().Be(2,
                "the body reference and one authored note-side marker must not gain a synthesized third label");
            marked.Min(run => run.Ink.Left).Should().BeGreaterThan(before.Max(run => run.Ink.Right));
            marked.Max(run => run.Ink.Right).Should().BeLessThan(after.Min(run => run.Ink.Left));
            purplePixels.Should().BeGreaterThan(3, "the authored marker must reach actual native pixels");
            report.Backend.Should().Be(PdfExportBackend.Skia);
            string.Concat(markerOps.Select(text => text.Text)).Should().Be("3");
            markerOps.Should().OnlyContain(text => text.FontSize == 16 && text.Face == PdfFontFace.Bold);
            markerOps.All(text => text.Shaping is { } shaping && shaping.FontSha256 == boldHash
                && shaping.Glyphs.Count > 0 && shaping.Glyphs.All(glyph => glyph.GlyphId != 0)).Should().BeTrue();
            modelText.Should().Contain(Before + "3" + After);
            modelText.Count(character => character == '3').Should().Be(2);
            savedText.Should().Contain(Before + "3" + After);
            savedText.Count(character => character == '3').Should().Be(2);
            string.Concat(markerLetters.Select(letter => letter.Value)).Should().Be("3");
            markerLetters.Should().OnlyContain(letter => Math.Abs(letter.PointSize - 16) < .0001
                && letter.Font.IsBold && letter.Font.Name.Contains("Carlito", StringComparison.OrdinalIgnoreCase));
        }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, List<Paragraph> Content, Paragraph Note,
        Run Marker, RunFormatting Effective);

    private static Fixture Create(bool endnote, bool styled)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting(); document.Styles.Clear();
        var body = new Paragraph(); body.Runs.Add(new Run("BODY_ANCHOR ", document.DefaultRun));
        body.Runs.Add(endnote ? Run.EndnoteReference(Id) : Run.FootnoteReference(Id)); document.Blocks.Add(body);
        var numbering = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        numbering.StartAt = 3; numbering.NumberFormat = NoteNumberFormat.Decimal;
        var effective = DocumentEmbeddedFontTests.Formatting(true) with
        {
            FontSizePt = 16, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Baseline,
        };
        if (styled) document.Styles["marker-style"] = new DocumentStyle
        { Id = "marker-style", Name = "Explicit marker", Type = StyleType.Character, Run = effective };
        var marker = new Run(string.Empty, styled ? RunFormatting.Default : effective)
        {
            StyleId = styled ? "marker-style" : null,
            NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote,
        };
        var note = new Paragraph(); note.Runs.AddRange([
            new Run(Before, document.DefaultRun), marker, new Run(After, document.DefaultRun)]);
        List<Paragraph> paragraphs;
        if (endnote)
        {
            var owner = new Endnote(Id); paragraphs = owner.Content;
            paragraphs.Add(new Paragraph("EARLIER_PARAGRAPH")); paragraphs.Add(note); document.Endnotes.Add(Id, owner);
        }
        else
        {
            var owner = new Footnote(Id); paragraphs = owner.Content;
            paragraphs.Add(note); document.Footnotes.Add(Id, owner);
        }
        return new(document, paragraphs, note, marker, effective);
    }

    internal sealed record Painted(string Text, Color Color, Rect Ink, double EmSizeDip, string FontHash, bool NonzeroGlyphs);

    internal static Painted[] Glyphs(Action<DrawingContext> paint)
    {
        var copied = new Dictionary<GlyphRunDrawing, Painted>(ReferenceEqualityComparer.Instance);
        var faces = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush
                || string.IsNullOrEmpty(glyph.Characters.Span.ToString())) return;
            if (!faces.TryGetValue(glyph.GlyphTypeface, out var hash))
                faces.Add(glyph.GlyphTypeface, hash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            copied[node] = new(glyph.Characters.Span.ToString(), brush.Color, glyph.InkBounds,
                glyph.FontRenderingEmSize, hash, glyph.GlyphInfos.All(info => info.GlyphIndex != 0));
        }))
        { using var context = drawing.Open(); paint(context); }
        return Visit(drawing, Matrix.Identity).ToArray();

        IEnumerable<Painted> Visit(DrawingGroup group, Matrix parent)
        {
            var matrix = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var nestedRun in Visit(nested, matrix)) yield return nestedRun;
                else if (child is GlyphRunDrawing glyph && copied.TryGetValue(glyph, out var run))
                    yield return run with { Ink = run.Ink.TransformToAABB(matrix) };
        }
    }

    private static Painted[] TagRuns(Painted[] runs, string tag)
    {
        var characters = runs.SelectMany(run => run.Text.Select(character => (Character: character, Run: run))).ToArray();
        var start = new string(characters.Select(item => item.Character).ToArray()).IndexOf(tag, StringComparison.Ordinal);
        return start < 0 ? [] : characters.Skip(start).Take(tag.Length).Select(item => item.Run).Distinct().ToArray();
    }

    private static byte[] Pixels(DocumentView view)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1200), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream(); bitmap.Save(output); return output.ToArray();
    }

    private static int CountPurple(SKBitmap image, Rect bounds)
    {
        var count = 0;
        for (var y = Math.Max(0, (int)Math.Floor(bounds.Top)); y < Math.Min(image.Height, (int)Math.Ceiling(bounds.Bottom)); y++)
        for (var x = Math.Max(0, (int)Math.Floor(bounds.Left)); x < Math.Min(image.Width, (int)Math.Ceiling(bounds.Right)); x++)
        {
            var pixel = image.GetPixel(x, y);
            if (pixel.Alpha == 255 && pixel.Blue > pixel.Red + 15 && pixel.Red > pixel.Green + 15) count++;
        }
        return count;
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> source)
    {
        foreach (var operation in source)
        {
            var children = operation switch
            { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }

    private static void Observe(bool endnote, bool styled, byte[] png, byte[] pdf, object scalar)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var stem = (endnote ? "endnote" : "footnote") + (styled ? "-style" : "-direct");
        File.WriteAllBytes(Path.Combine(directory, stem + ".png"), png);
        File.WriteAllBytes(Path.Combine(directory, stem + ".pdf"), pdf);
        File.WriteAllText(Path.Combine(directory, stem + ".json"), JsonSerializer.Serialize(scalar,
            new JsonSerializerOptions { WriteIndented = true, Converters = { new EvidenceRectConverter() } }));
    }

    // Rect exposes computed Size/AspectRatio members, including NaN for zero-ink whitespace.
    // Record only actual geometry; WriteNumber still rejects non-finite coordinates or extents.
    private sealed class EvidenceRectConverter : JsonConverter<Rect>
    {
        public override Rect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => throw new NotSupportedException("Evidence rectangles are write-only.");

        public override void Write(Utf8JsonWriter writer, Rect value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber(nameof(Rect.X), value.X);
            writer.WriteNumber(nameof(Rect.Y), value.Y);
            writer.WriteNumber(nameof(Rect.Width), value.Width);
            writer.WriteNumber(nameof(Rect.Height), value.Height);
            writer.WriteEndObject();
        }
    }
}
