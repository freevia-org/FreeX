using System.Text.Json;
using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Graphics.Colors;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RichNotePdfFormattingTests
{
    private const string BlueTag = "BLUE_é_NOTE";
    private const string PurpleTag = "PURPLE_Ω_NOTE";
    private static readonly PdfColor Blue = new(0x23, 0x5F, 0x91);
    private static readonly PdfColor Purple = new(0x60, 0x2B, 0x80);
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicSavePreservesRichNoteUnicodeAndPerRunFontSources(bool endnote) => Session.Dispatch(() =>
    {
        var fixture = Document(endnote);
        var document = fixture.Document;
        var roots = document.Blocks.ToArray();
        var paragraphs = document.Blocks.OfType<Paragraph>().Append(fixture.Note).Select(paragraph =>
            new ParagraphSource(paragraph, paragraph.Formatting, paragraph.MarkFormatting,
                paragraph.Runs.Select(run => new RunSource(run, run.Text, run.Formatting,
                    run.FootnoteId, run.EndnoteId)).ToArray())).ToArray();
        var font = document.EmbeddedFonts.Single();
        var regular = DocumentEmbeddedFontTests.FontBytes(document, false);
        var bold = DocumentEmbeddedFontTests.FontBytes(document, true);
        var regularHash = DocumentEmbeddedFontTests.Hash(regular);
        var boldHash = DocumentEmbeddedFontTests.Hash(bold);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        using var fonts = view.AcquireEmbeddedFontExport();
        using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
        // This is the normal Save content path, not the unshaped compatibility snapshot.
        var content = view.BuildPdfContentForSave(shapedFonts);
        var operations = content.Pages.SelectMany(page => Flatten(page.Ops)).ToArray();
        var modelText = operations.OfType<PdfText>().ToArray();
        using var output = new MemoryStream();
        var report = FreeWAvaloniaPdfExport.Save(view, output);
        var bytes = output.ToArray(); Save(endnote, ".pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        var letters = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => pdf.GetPage(number).Letters).ToArray();
        var savedText = string.Concat(letters.Select(letter => letter.Value));
        var encodedFonts = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => GeneratedPdfGlyphUse.Read(pdf, number))
            .Select(run => run.Font).Distinct().ToArray();
        Save(endnote, "-observations.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            savedText, regularHash, boldHash,
            content = modelText.Select(text => new
            {
                text.Text, text.FontSize, text.Face, text.Color, text.FontFamily,
                sourceFontSHA256 = text.Shaping?.FontSha256,
                glyphs = text.Shaping?.Glyphs,
            }),
            letters = letters.Select(letter => new
            {
                letter.Value, letter.FontSize, letter.PointSize,
                fontName = letter.Font.Name, letter.Font.IsBold,
                color = Rgb(letter.Color),
            }),
            encodedFonts = encodedFonts.Select(item => new
            { item.ResourceName, item.BaseFont, embeddedBytes = item.EmbeddedTrueTypeProgram?.Length }),
            paths = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => pdf.GetPage(number).ExperimentalAccess.Paths)
                .Select(path => new { path.IsStroked, path.IsFilled, path.LineWidth,
                    stroke = Rgb(path.StrokeColor), fill = Rgb(path.FillColor) }),
        }, new JsonSerializerOptions { WriteIndented = true }));

        // Freeze source ownership and raw formatting before the intended export assertions.
        document.Blocks.Should().Equal(roots);
        if (endnote)
        {
            document.Endnotes.Should().ContainSingle(); document.Footnotes.Should().BeEmpty();
            document.Endnotes[1].Should().BeSameAs(fixture.Owner);
            document.Endnotes[1].Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Note);
        }
        else
        {
            document.Footnotes.Should().ContainSingle(); document.Endnotes.Should().BeEmpty();
            document.Footnotes[1].Should().BeSameAs(fixture.Owner);
            document.Footnotes[1].Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Note);
        }
        foreach (var paragraph in paragraphs)
        {
            paragraph.Source.Formatting.Should().BeSameAs(paragraph.Formatting);
            paragraph.Source.MarkFormatting.Should().BeSameAs(paragraph.Mark);
            paragraph.Source.Runs.Should().Equal(paragraph.Runs.Select(run => run.Source));
            foreach (var run in paragraph.Runs)
            {
                run.Source.Text.Should().Be(run.Text); run.Source.Formatting.Should().BeSameAs(run.Formatting);
                run.Source.FootnoteId.Should().Be(run.Footnote); run.Source.EndnoteId.Should().Be(run.Endnote);
            }
        }
        document.EmbeddedFonts.Should().ContainSingle().Which.Should().BeSameAs(font);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().BeSameAs(regular);
        DocumentEmbeddedFontTests.FontBytes(document, true).Should().BeSameAs(bold);
        DocumentEmbeddedFontTests.Hash(regular).Should().Be(regularHash);
        DocumentEmbeddedFontTests.Hash(bold).Should().Be(boldHash);
        report.Backend.Should().Be(PdfExportBackend.Skia);
        AssertOnce(savedText, BlueTag); AssertOnce(savedText, PurpleTag);
        AssertOnce(string.Concat(modelText.Select(text => text.Text)), BlueTag);
        AssertOnce(string.Concat(modelText.Select(text => text.Text)), PurpleTag);

        // Do not accept a uniform line font, or source Unicode paired with unrelated glyph IDs.
        AssertModelTag(BlueTag, Blue, 10, PdfFontFace.Regular, regularHash);
        AssertModelTag(PurpleTag, Purple, 16, PdfFontFace.Bold, boldHash);
        AssertSavedTag(BlueTag, Blue, 10, false);
        AssertSavedTag(PurpleTag, Purple, 16, true);
        encodedFonts.Should().NotBeEmpty().And.OnlyContain(item => item.EmbeddedTrueTypeProgram != null
            && item.EmbeddedTrueTypeProgram.Length > 0);
        // A PDF subset has different bytes/GIDs. Its actual font details establish face/weight;
        // the shaped content above binds those shown runs to original embedded source bytes.
        encodedFonts.Should().Contain(item => item.BaseFont.Contains("Carlito", StringComparison.OrdinalIgnoreCase));

        if (endnote)
        {
            // These colors occur nowhere outside their note text/decoration owners. Compare
            // visible non-text ink without prescribing an arbitrary PDF operator realization.
            AssertDecoration(Blue); AssertDecoration(Purple);
        }

        void AssertModelTag(string tag, PdfColor color, double size, PdfFontFace face, string hash)
        {
            var characters = modelText.SelectMany(text => text.Text.Select(character => (Character: character, Text: text))).ToArray();
            var all = new string(characters.Select(item => item.Character).ToArray());
            var start = all.IndexOf(tag, StringComparison.Ordinal); start.Should().BeGreaterThanOrEqualTo(0);
            var spans = characters.Skip(start).Take(tag.Length).Select(item => item.Text).Distinct().ToArray();
            spans.Should().NotBeEmpty();
            foreach (var span in spans)
            {
                span.Color.Should().Be(color); span.FontSize.Should().BeApproximately(size, .0001);
                span.Face.Should().Be(face); span.Shaping.Should().NotBeNull();
                span.Shaping!.FontSha256.Should().Be(hash);
                span.Shaping.Glyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphId != 0);
            }
        }

        void AssertSavedTag(string tag, PdfColor color, double size, bool isBold)
        {
            var characters = letters.SelectMany(letter => letter.Value.Select(character => (Character: character, Letter: letter))).ToArray();
            var start = savedText.IndexOf(tag, StringComparison.Ordinal); start.Should().BeGreaterThanOrEqualTo(0);
            var selected = characters.Skip(start).Take(tag.Length).Select(item => item.Letter).Distinct().ToArray();
            selected.Should().NotBeEmpty();
            foreach (var letter in selected)
            {
                Matches(letter.Color, color).Should().BeTrue("the saved note letter must keep its authored pigment");
                letter.PointSize.Should().BeApproximately(size, .0001);
                letter.Font.Name.Should().Contain("Carlito"); letter.Font.IsBold.Should().Be(isBold);
            }
        }

        void AssertDecoration(PdfColor color)
        {
            operations.OfType<PdfLine>().Should().Contain(line => line.Color == color && line.LineWidth > 0
                && Math.Abs(line.Y1 - line.Y2) < .0001 && Math.Abs(line.X2 - line.X1) > 0,
                "the authored underline/strike must have its own nonzero note ink");
            Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => pdf.GetPage(number).ExperimentalAccess.Paths)
                .Should().Contain(path => path.Any() && (path.IsStroked && Matches(path.StrokeColor, color)
                    || path.IsFilled && Matches(path.FillColor, color)),
                    "normal Save must retain the note decoration as actual non-text PDF ink");
        }
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Note, object Owner);
    private sealed record RunSource(Run Source, string Text, RunFormatting Formatting, int? Footnote, int? Endnote);
    private sealed record ParagraphSource(Paragraph Source, ParagraphFormatting Formatting, RunFormatting? Mark, RunSource[] Runs);

    private static Fixture Document(bool endnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting();
        var body = new Paragraph(); body.Runs.Clear();
        body.Runs.Add(new Run("BODY_ANCHOR ", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#16713D" }));
        body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1)); document.Blocks.Add(body);
        var note = new Paragraph(); note.Runs.Clear();
        note.Runs.Add(new Run(BlueTag + " ", DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 10, ColorHex = "#235F91", Underline = endnote }));
        note.Runs.Add(new Run(PurpleTag, DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 16, ColorHex = "#602B80", Strikethrough = endnote }));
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

    private static void AssertOnce(string text, string tag) => text.Split(tag, StringSplitOptions.None).Should().HaveCount(2,
        "every authored Unicode note tag must survive exactly once");

    private static double[] Rgb(IColor? color)
    {
        if (color is null) return [];
        var (red, green, blue) = color.ToRGBValues(); return [red, green, blue];
    }

    private static bool Matches(IColor? actual, PdfColor expected)
    {
        if (actual is null) return false;
        var (red, green, blue) = actual.ToRGBValues();
        // PDF color operands are decimal fractions. Compare their recovered authored
        // eight-bit channels; decimal serialization can round by more than .01 of a byte.
        return Math.Round(red * 255) == expected.R && Math.Round(green * 255) == expected.G
            && Math.Round(blue * 255) == expected.B;
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            var children = operation switch
            { PdfClipGroup clip => clip.Ops, PdfOpacityGroup opacity => opacity.Ops, PdfRotationGroup rotation => rotation.Ops, _ => null };
            if (children is null) yield return operation;
            else foreach (var child in Flatten(children)) yield return child;
        }
    }

    private static void Save(bool endnote, string suffix, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_RICH_NOTE_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, (endnote ? "endnote" : "footnote") + "-public-save" + suffix), bytes);
    }
}
