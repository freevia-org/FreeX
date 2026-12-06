using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Platform;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Operations.TextState;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Shared normal shipping observer for separate native policy and saved-PDF transport owners.
// This helper records both paths before assertions, preserving independent expected math styles.
internal static class EquationScriptFormattingFixture
{
    private const double PrimaryPoints = 11, ComplexPoints = 18;
    private const string NumericText = "12,34";

    internal sealed record Observation(
        string Kind, string ExpectedText, double ExpectedPoints,
        DocumentView.RunDisplayProjection Projection, Paint.PaintSnapshot Painted,
        Paint.PhysicalGlyph[] Native, Paint.PhysicalGlyph[] Reference,
        string[] PdfOutlines, byte[] PdfBytes);

    internal static Observation Observe(string surface, string kind, string declaration, string evidencePrefix)
    {
        var document = new TextDocument
        {
            DefaultRun = new RunFormatting
            {
                FontFamily = "Carlito", FontSizePt = PrimaryPoints,
                ComplexScriptFontFamily = "Caladea", ComplexScriptFontSizePt = ComplexPoints,
                ColorHex = "#602B80", Rtl = declaration is "inherited" or "off",
            },
            UseWordApplicationDefaultRunFormatting = false,
        };
        document.Blocks.Clear();
        document.EmbeddedFonts.Add(new EmbeddedFont("Carlito", Asset("Carlito")));
        document.EmbeddedFonts.Add(new EmbeddedFont("Caladea", Asset("Caladea")));
        var paragraph = new Paragraph(NumericText);
        var source = paragraph.Runs.Single();
        source.Formatting = RunFormatting.Default with
        {
            Rtl = declaration == "direct",
            ExplicitlyOff = declaration == "off" ? RunToggleOverrides.Rtl : RunToggleOverrides.None,
        };
        var equation = kind switch
        {
            "text" => Equation.FromText(NumericText),
            "fraction" => new Equation([MathRun.Fraction(NumericText, "56")]),
            _ => null,
        };
        source.Equation = equation;
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.ColumnWidthsPt.Add(360);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
        }
        else document.Blocks.Add(paragraph);
        var raw = source.Formatting; var defaults = document.DefaultRun;
        var equationSnapshot = JsonSerializer.Serialize(equation);
        var embedded = document.EmbeddedFonts.Select(font => Hash(font.Regular!)).ToArray();
        var expectedText = kind == "fraction" ? NumericText + "56" : NumericText;
        // EquationVisualPlanner explicitly assigns the math family and structure scale. These
        // expectations preserve that existing application contract; they are not a Word golden.
        var plan = equation is null ? null : EquationVisualPlanner.Build(equation);
        var expectedFamily = equation is null ? "Caladea" : EquationVisualPlanner.DefaultMathFontFamily;
        var expectedPoints = equation is null ? ComplexPoints : PrimaryPoints * (kind == "fraction" ? EquationVisualPlanner.StructureFontSizeScale : 1);
        var expectedFormatting = document.DefaultRun with
        {
            FontFamily = expectedFamily, FontSizePt = expectedPoints,
            Italic = equation is not null, VerticalAlign = VerticalAlign.Baseline,
        };
        using var view = Paint.Layout(document);
        if (surface == "cell") view.PlaceCaretInCell(0, 0, 0, 0, 0);
        var caret = view.AutomationSnapshot(); var cellCaret = view.CellCaretInfo;
        var projection = view.ResolveRunDisplayProjection(paragraph, source, 0, 0, surface == "cell");
        var expected = Paint.Capture(context => context.DrawText(view.Build(expectedText, expectedFormatting), new Point()));
        var painted = Paint.Capture(context => view.Render(context));
        var native = Paint.PhysicalGlyphs(painted); var reference = Paint.PhysicalGlyphs(expected);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); using var pdf = PdfDocument.Open(bytes); var page = pdf.GetPage(1);
        var pdfOutlines = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => Outline(run.Font.EmbeddedTrueTypeProgram!, gid))).ToArray();
        SaveEvidence(evidencePrefix + "-" + surface + "-" + kind + "-" + declaration, bytes, new
        {
            surface, kind, declaration, expectedFamily, expectedPoints,
            declaredStyles = plan?.Segments.Select(segment => new { segment.Text, segment.Style }),
            projectionTokens = projection.Tokens.Select(token => new { token.Text, token.Formatting.FontFamily, token.Formatting.FontSizePt }),
            native, reference,
            actualRuns = painted.Runs.Select(run => new { run.Text, run.EmSizeDip, fontHash = Hash(run.FontBytes) }),
            referenceRuns = expected.Runs.Select(run => new { run.Text, run.EmSizeDip, fontHash = Hash(run.FontBytes) }),
            pdfOutlines, serializedSizes = page.Operations.OfType<SetFontAndSize>().Select(operation => operation.Size),
            letters = page.Letters.Select(letter => new { letter.Value, letter.FontName, letter.PointSize, letter.StartBaseLine.X, letter.StartBaseLine.Y }),
        });
        // Rendering/export is observation only: preserve the entire authored equation and raw style.
        source.Formatting.Should().BeSameAs(raw); source.Equation.Should().BeSameAs(equation);
        JsonSerializer.Serialize(source.Equation).Should().Be(equationSnapshot);
        source.Text.Should().Be(NumericText); document.DefaultRun.Should().BeSameAs(defaults);
        document.EmbeddedFonts.Select(font => Hash(font.Regular!)).Should().Equal(embedded);
        view.AutomationSnapshot().Should().BeEquivalentTo(caret); view.CellCaretInfo.Should().Be(cellCaret);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        return new(kind, expectedText, expectedPoints, projection, painted, native, reference, pdfOutlines, bytes);
    }

    internal static void AssertNativePolicy(Observation observed)
    {
        observed.Painted.Text.Should().Be(observed.ExpectedText);
        observed.Native.Should().HaveCount(observed.Reference.Length);
        observed.Painted.Runs.Should().OnlyContain(run => Math.Abs(run.EmSizeDip - observed.ExpectedPoints * Paint.DipPerPoint) < 0.002);
        observed.Native.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256))
            .Should().Equal(observed.Reference.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256)), "the explicit planner style must survive script selection");
        if (observed.Kind == "text")
        {
            observed.Projection.Tokens.Should().OnlyContain(token => token.Formatting.FontFamily == EquationVisualPlanner.DefaultMathFontFamily);
            observed.Projection.Tokens.Should().OnlyContain(token => token.Formatting.FontSizePt == PrimaryPoints);
        }
    }

    internal static void AssertPdfTransport(Observation observed)
    {
        using var pdf = PdfDocument.Open(observed.PdfBytes); var page = pdf.GetPage(1);
        pdf.NumberOfPages.Should().Be(1);
        string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be(observed.ExpectedText,
            "saved equations must retain their displayed text rather than the two-dimensional placeholder");
        observed.PdfOutlines.Should().Equal(observed.Reference.Select(glyph => glyph.OutlineSHA256));
        page.Operations.OfType<SetFontAndSize>().Should().NotBeEmpty()
            .And.OnlyContain(operation => Math.Abs((double)operation.Size - observed.ExpectedPoints) < 0.00001);
    }

    private static byte[] Asset(string family)
    {
        using var input = AssetLoader.Open(new Uri($"avares://FreeW/Assets/Fonts/{family}/{family}-Regular.ttf"));
        using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes); using var face = SKTypeface.FromData(data); using var font = new SKFont(face, 16);
        using var path = font.GetGlyphPath(gid);
        return path is null ? "no-outline" : Hash(Encoding.UTF8.GetBytes(path.ToSvgPathData()));
    }
    private static void SaveEvidence(string name, byte[] pdf, object observations)
    {
        if (Environment.GetEnvironmentVariable("FREEX_EQUATION_SCRIPT_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(observations, new JsonSerializerOptions { WriteIndented = true }));
    }
}
