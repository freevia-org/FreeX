using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Platform;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ComplexScriptBoldTransportTests
{
    private const string RegularHash = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private const string BoldHash = "bb5d20f79b82599ec72983597437373a80f2d2085fa91fc144fd74e876a594db";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", "direct")]
    [InlineData("cell", "direct")]
    [InlineData("body", "inherited")]
    [InlineData("cell", "inherited")]
    [InlineData("body", "latin")]
    [InlineData("cell", "latin")]
    public Task ShippingPaintAndPublicPdfCarryTheEstablishedComplexBoldProjection(string surface, string declaration) => Session.Dispatch(() =>
    {
        // Weak numeric/separator text follows the existing script-face fixture. Strongly Latin+rtl
        // is not a Word classification oracle. The negative is ordinary Latin with rtl omitted.
        var text = declaration == "latin" ? "Latin" : "12,34";
        var complex = declaration != "latin";
        var regular = Asset("Regular"); var bold = Asset("Bold");
        Hash(regular).Should().Be(RegularHash); Hash(bold).Should().Be(BoldHash);
        var (document, paragraph, source) = Document(surface, declaration, text, rawBold: false, regular, bold);
        var (referenceDocument, _, _) = Document(surface, declaration, text, rawBold: complex, regular, bold);
        var raw = source.Formatting; var defaults = document.DefaultRun;
        var style = source.StyleId is { } id ? document.Styles[id].Run : null;
        var resolved = DocumentRunFormattingResolver.Resolve(document, paragraph, source);
        resolved.Bold.Should().BeFalse(); resolved.ComplexScriptBold.Should().BeTrue();
        DocumentRunFormattingResolver.ProjectForScript(resolved, text).Bold.Should().Be(complex);
        source.Formatting.Bold.Should().BeFalse("the admitted authored Latin flag must remain independently false");

        using var view = Paint.Layout(document); using var referenceView = Paint.Layout(referenceDocument);
        foreach (var editor in new[] { view, referenceView })
        {
            if (surface == "cell") editor.PlaceCaretInCell(0, 0, 0, 0, 0);
            editor.FindNext(text[..2]).Should().BeTrue(); editor.SelectedText.Should().Be(text[..2]);
        }
        var caret = view.AutomationSnapshot(); var cellCaret = view.CellCaretInfo; var selection = view.SelectedText;
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        var observed = Paint.Capture(context => view.Render(context));
        var reference = Paint.Capture(context => referenceView.Render(context));
        var actualGlyphs = Paint.PhysicalGlyphs(observed); var referenceGlyphs = Paint.PhysicalGlyphs(reference);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var pdfBytes = output.ToArray(); using var pdf = PdfDocument.Open(pdfBytes);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        var pdfOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            return Outline(item.Font.EmbeddedTrueTypeProgram!, item.Gid);
        }).ToArray();
        var expectedBytes = complex ? bold : regular; var expectedHash = complex ? BoldHash : RegularHash;
        using var data = SKData.CreateCopy(expectedBytes); using var face = SKTypeface.FromData(data); using var font = new SKFont(face, 16);
        var expectedOutlines = font.GetGlyphs(text).Select(gid => Outline(expectedBytes, gid)).ToArray();
        Observe(surface + "-" + declaration, pdfBytes, new
        {
            surface, declaration, text, expectedHash, expectedOutlines, actualGlyphs, referenceGlyphs,
            nativeFontHashes = observed.Runs.Select(run => Hash(run.FontBytes)), pdfOutlines,
            rawBold = source.Formatting.Bold, rawComplexBold = source.Formatting.ComplexScriptBold,
        });

        // Establish an independently pinned physical reference before comparing the two shipping paths.
        reference.Text.Should().Be(text); reference.Runs.Should().OnlyContain(run => Hash(run.FontBytes) == expectedHash);
        referenceGlyphs.Select(glyph => glyph.OutlineSHA256).Should().Equal(expectedOutlines);
        observed.Text.Should().Be(text); observed.Runs.Should().OnlyContain(run => Hash(run.FontBytes) == expectedHash);
        actualGlyphs.Select(glyph => glyph.OutlineSHA256).Should().Equal(expectedOutlines);
        Paint.AssertPhysicalEquivalent(actualGlyphs, referenceGlyphs);
        pdf.NumberOfPages.Should().Be(1); string.Concat(pdf.GetPage(1).Letters.Select(letter => letter.Value)).Should().Be(text);
        pdfOutlines.Should().Equal(expectedOutlines, "public Save must transport the independently expected physical face");
        view.EmbeddedFontDiagnostics.Should().BeEmpty(); referenceView.EmbeddedFontDiagnostics.Should().BeEmpty();
        view.AutomationSnapshot().Should().BeEquivalentTo(caret); view.CellCaretInfo.Should().Be(cellCaret); view.SelectedText.Should().Be(selection);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(source); source.Text.Should().Be(text);
        source.Formatting.Should().BeSameAs(raw); source.Formatting.Bold.Should().BeFalse(); document.DefaultRun.Should().BeSameAs(defaults);
        if (source.StyleId is { } styleId) document.Styles[styleId].Run.Should().BeSameAs(style);
        document.EmbeddedFonts.Should().ContainSingle(); Hash(document.EmbeddedFonts[0].Regular!).Should().Be(RegularHash);
        Hash(document.EmbeddedFonts[0].Bold!).Should().Be(BoldHash);
    }, CancellationToken.None);

    private static (TextDocument Document, Paragraph Paragraph, Run Source) Document(
        string surface, string declaration, string text, bool rawBold, byte[] regular, byte[] bold)
    {
        var document = new TextDocument
        {
            DefaultRun = new RunFormatting { FontFamily = "Carlito", ComplexScriptFontFamily = "Carlito", FontSizePt = 18,
                ColorHex = "#602B80", Ligatures = LigatureMode.NoneExplicit },
            UseWordApplicationDefaultRunFormatting = false,
        };
        document.EmbeddedFonts.Add(new EmbeddedFont("Carlito", Regular: regular, Bold: bold));
        document.Styles["ComplexWeight"] = new DocumentStyle { Id = "ComplexWeight", Name = "Synthetic complex weight", Type = StyleType.Character,
            Run = new RunFormatting { ComplexScriptBold = true } };
        var source = new Run(text, new RunFormatting { Bold = rawBold, ComplexScriptBold = declaration != "inherited", Rtl = declaration != "latin" })
            { StyleId = declaration == "inherited" ? "ComplexWeight" : null };
        var paragraph = new Paragraph(); paragraph.Runs.Add(source);
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 180; table.ColumnWidthsPt.Add(180);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
        }
        else document.Blocks.Add(paragraph);
        return (document, paragraph, source);
    }
    private static byte[] Asset(string face)
    {
        using var input = AssetLoader.Open(new Uri($"avares://FreeW/Assets/Fonts/Carlito/Carlito-{face}.ttf"));
        using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes); using var face = SKTypeface.FromData(data); using var font = new SKFont(face, 16);
        using var path = font.GetGlyphPath(gid); return path is null ? "no-outline" : Hash(Encoding.UTF8.GetBytes(path.ToSvgPathData()));
    }
    private static void Observe(string name, byte[] pdf, object observed)
    {
        if (Environment.GetEnvironmentVariable("FREEX_CS_BOLD_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(observed, new JsonSerializerOptions { WriteIndented = true }));
    }
}
