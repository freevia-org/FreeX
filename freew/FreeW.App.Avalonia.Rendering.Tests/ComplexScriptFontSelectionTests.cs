using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Platform;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Graphics.Operations.TextPositioning;
using UglyToad.PdfPig.Graphics.Operations.TextState;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ComplexScriptFontSelectionTests
{
    private const string Text = "12,34"; // Weak numeric/separator text: no unspecified strong-LTR-on case.
    private const double PrimaryPoints = 11, ComplexPoints = 18, SuperScale = 0.583;
    private const string PrimaryHash = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private const string ComplexHash = "d2f6cad33f191e65b68bd74e6d4f7708080a41b32db635866109df3090265d91";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body", "direct", false)]
    [InlineData("body", "inherited", false)]
    [InlineData("body", "off", false)]
    [InlineData("body", "omitted", false)]
    [InlineData("cell", "direct", false)]
    [InlineData("cell", "inherited", false)]
    [InlineData("cell", "off", false)]
    [InlineData("cell", "omitted", false)]
    [InlineData("body", "direct", true)]
    [InlineData("cell", "inherited", true)]
    public Task ShippingPaintAndSavedPdfSelectTheAuthoredScriptFaceAndSize(
        string surface, string declaration, bool superscript) => Session.Dispatch(() =>
    {
        var primary = Asset("Carlito"); var complex = Asset("Caladea");
        Hash(primary).Should().Be(PrimaryHash); Hash(complex).Should().Be(ComplexHash);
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
        document.EmbeddedFonts.Add(new EmbeddedFont("Carlito", primary));
        document.EmbeddedFonts.Add(new EmbeddedFont("Caladea", complex));
        var paragraph = new Paragraph(Text);
        var sourceRun = paragraph.Runs.Single();
        sourceRun.Formatting = RunFormatting.Default with
        {
            Rtl = declaration == "direct",
            ExplicitlyOff = declaration == "off" ? RunToggleOverrides.Rtl : RunToggleOverrides.None,
            VerticalAlign = superscript ? VerticalAlign.Superscript : VerticalAlign.Baseline,
        };
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.ColumnWidthsPt.Add(360);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
        }
        else document.Blocks.Add(paragraph);
        var raw = sourceRun.Formatting; var defaults = document.DefaultRun;
        var usesComplex = declaration is "direct" or "inherited";
        var expectedBytes = usesComplex ? complex : primary;
        var expectedHash = usesComplex ? ComplexHash : PrimaryHash;
        var expectedPoints = (usesComplex ? ComplexPoints : PrimaryPoints) * (superscript ? SuperScale : 1);
        using var expectedData = SKData.CreateCopy(expectedBytes);
        using var expectedFace = SKTypeface.FromData(expectedData);
        expectedFace.FamilyName.Should().Be(usesComplex ? "Caladea" : "Carlito");
        // Compare layout advances in font units, independent of the platform's pixel-grid hinting.
        using var expectedFont = new SKFont(expectedFace, (float)(expectedPoints * Paint.DipPerPoint))
        {
            LinearMetrics = true,
            Hinting = SKFontHinting.None,
        };
        var expectedGids = expectedFont.GetGlyphs(Text);
        var expectedOutlines = expectedGids.Select(gid => Outline(expectedBytes, gid)).ToArray();
        var expectedSpanDip = expectedFont.GetGlyphWidths(Text).Take(Text.Length - 1).Sum(value => (double)value);

        using var view = Paint.Layout(document);
        if (surface == "cell") view.PlaceCaretInCell(0, 0, 0, 0, 2);
        var caret = view.AutomationSnapshot(); var cellCaret = view.CellCaretInfo;
        var painted = Paint.Capture(context => view.Render(context));
        var native = Paint.PhysicalGlyphs(painted);
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); using var pdf = PdfDocument.Open(bytes);
        var page = pdf.GetPage(1);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        var pdfOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            return Outline(item.Font.EmbeddedTrueTypeProgram!, item.Gid);
        }).ToArray();
        SaveEvidence(surface + "-" + declaration + (superscript ? "-super" : ""), bytes, new
        {
            surface, declaration, superscript, text = Text, expectedHash, expectedPoints, expectedSpanDip,
            expectedOutlines, native, nativeRuns = painted.Runs.Select(run => new { run.Text, run.EmSizeDip, fontHash = Hash(run.FontBytes) }),
            pdfOutlines, serializedFontScales = page.Operations.OfType<SetFontAndSize>().Select(operation => new { font = operation.Font.Data, operation.Size }),
            letters = page.Letters.Select(letter => new { letter.Value, letter.PointSize, letter.FontName, letter.StartBaseLine.X, letter.StartBaseLine.Y }),
        });

        // Both actual render paths are checked against the authored source font independently;
        // agreement with each other alone could faithfully preserve the same wrong Latin face.
        painted.Text.Should().Be(Text); native.Should().HaveCount(Text.Length);
        painted.Runs.Should().OnlyContain(run => Hash(run.FontBytes) == expectedHash);
        painted.Runs.Should().OnlyContain(run => Math.Abs(run.EmSizeDip - expectedPoints * Paint.DipPerPoint) < 0.002);
        native.Select(glyph => glyph.OutlineSHA256).Should().Equal(expectedOutlines);
        (native[^1].XDip - native[0].XDip).Should().BeApproximately(expectedSpanDip, 0.03);
        pdf.NumberOfPages.Should().Be(1);
        string.Concat(page.Letters.Select(letter => letter.Value)).Should().Be(Text);
        pdfOutlines.Should().Equal(expectedOutlines, "subset programs must contain the independently expected source outlines");
        // This fixture is emitted in unscaled point coordinates. Inspect the actual Tf scale;
        // PdfPig's convenience PointSize reports 10.49 for a serialized 10.4940004 superscript.
        var transforms = page.Operations.OfType<ModifyCurrentTransformationMatrix>().Select(operation => operation.Value)
            .Concat(page.Operations.OfType<SetTextMatrix>().Select(operation => operation.Value)).ToArray();
        transforms.Should().NotBeEmpty();
        foreach (var transform in transforms)
        {
            ((double)transform[0]).Should().Be(1); ((double)transform[1]).Should().Be(0); ((double)transform[2]).Should().Be(0);
            Math.Abs((double)transform[3]).Should().Be(1, "only the native page/text Y flips are permitted in this scale oracle");
        }
        page.Operations.OfType<SetFontAndSize>().Should().NotBeEmpty()
            .And.OnlyContain(operation => Math.Abs((double)operation.Size - expectedPoints) < 0.00001);
        (page.Letters.Last().StartBaseLine.X - page.Letters.First().StartBaseLine.X)
            .Should().BeApproximately(expectedSpanDip / Paint.DipPerPoint, 0.03);
        view.EmbeddedFontDiagnostics.Should().BeEmpty();
        view.AutomationSnapshot().Should().BeEquivalentTo(caret); view.CellCaretInfo.Should().Be(cellCaret);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(sourceRun);
        sourceRun.Formatting.Should().BeSameAs(raw); sourceRun.Text.Should().Be(Text);
        document.DefaultRun.Should().BeSameAs(defaults);
        document.EmbeddedFonts.Select(font => Hash(font.Regular!)).Should().Equal(PrimaryHash, ComplexHash);
    }, CancellationToken.None);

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
        if (Environment.GetEnvironmentVariable("FREEX_SCRIPT_FONT_EVIDENCE_DIRECTORY") is not { Length: > 0 } directory) return;
        File.WriteAllBytes(Path.Combine(directory, name + ".pdf"), pdf);
        File.WriteAllText(Path.Combine(directory, name + ".json"), JsonSerializer.Serialize(observations, new JsonSerializerOptions { WriteIndented = true }));
    }
}
