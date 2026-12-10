using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class TableCellParagraphAlignmentTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, TextAlignment.Left, "break")]
    [InlineData(false, TextAlignment.Center, "break")]
    [InlineData(false, TextAlignment.Right, "break")]
    [InlineData(true, TextAlignment.Left, "break")]
    [InlineData(true, TextAlignment.Center, "break")]
    [InlineData(true, TextAlignment.Right, "break")]
    [InlineData(false, TextAlignment.Center, "inherited")]
    [InlineData(false, TextAlignment.Center, "wrap")]
    [InlineData(false, TextAlignment.Right, "wrap")]
    public Task CellLinesHonorResolvedParagraphAlignmentInPaintCaretAndSavedPdf(
        bool nested, TextAlignment alignment, string scenario) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed;
        var width = scenario == "wrap" ? 60d : 180d;
        table.PreferredWidthPt = width; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(width);
        table.DefaultCellMargins = new TableCellMargins(3, 7, 5, 11);
        table.Formatting = new TableFormatting { Borders = false, HeaderRow = false, BandedRows = false };
        var cell = table.Rows[0].Cells[0]; cell.ShadingColorHex = "#AACCAA";
        var paragraph = cell.Paragraphs.Single();
        var text = scenario == "wrap" ? new string('H', 23) : scenario == "break" ? "HHHH\nHH" : "HHHH";
        paragraph.Runs.Clear(); paragraph.Runs.Add(new Run(text,
            DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80", Ligatures = LigatureMode.NoneExplicit, KerningMinSizePt = null }));
        if (scenario == "inherited")
        {
            document.Styles["CellAlignment"] = new DocumentStyle
            {
                Id = "CellAlignment", Name = "Cell alignment", Type = StyleType.Paragraph,
                Paragraph = new ParagraphFormatting { Alignment = alignment, AlignmentIsSet = true },
            };
            paragraph.StyleId = "CellAlignment";
        }
        else paragraph.Formatting = paragraph.Formatting with { Alignment = alignment, AlignmentIsSet = true };
        if (nested)
        {
            var outer = Table.Create(1, 1); outer.AutoFit = AutoFitMode.Fixed; outer.PreferredWidthPt = 260;
            outer.ColumnWidthsPt.Clear(); outer.ColumnWidthsPt.Add(260);
            outer.Formatting = new TableFormatting { Borders = false, HeaderRow = false, BandedRows = false };
            outer.Rows[0].Cells[0].NestedTables.Add(table); document.Blocks.Add(outer);
        }
        else document.Blocks.Add(table);
        document = DocumentEmbeddedFontTests.Reopen(document);
        table = nested ? ((Table)document.Blocks[0]).Rows[0].Cells[0].NestedTables.Single() : (Table)document.Blocks[0];
        cell = table.Rows[0].Cells[0]; paragraph = cell.Paragraphs.Single();
        paragraph.PlainText.Should().Be(text);
        ParagraphStyleCascade.Resolve(document, paragraph).Alignment.Should().Be(alignment);
        if (scenario == "inherited") paragraph.Formatting.AlignmentIsSet.Should().BeFalse();
        var before = JsonSerializer.Serialize(new { table, document.Styles, document.DefaultRun, document.DefaultParagraph });
        var sourceRun = paragraph.Runs.Single(); var sourceFormat = sourceRun.Formatting;
        using var view = Paint.Layout(document); view.ShowRuler = false;
        var observed = Paint.Capture(context => view.Render(context));
        observed.Text.Should().Be(text.Replace("\n", "")); observed.Paper.Should().NotBeNull();
        var glyphs = Paint.PhysicalGlyphs(observed);
        var reference = Paint.PhysicalGlyphs(Paint.Capture(context => context.DrawText(
            view.Build("H", DocumentRunFormattingResolver.Resolve(document, paragraph, sourceRun)), new Point())));
        reference.Should().ContainSingle();
        glyphs.Should().OnlyContain(glyph => glyph.FontSHA256 == reference[0].FontSHA256
            && glyph.OutlineSHA256 == reference[0].OutlineSHA256);
        foreach (var glyph in glyphs) glyph.AdvanceDip.Should().BeApproximately(reference[0].AdvanceDip, .001);
        var lines = glyphs.GroupBy(glyph => glyph.YDip).Select(line => line.ToArray()).ToArray();
        lines.Should().HaveCount(scenario == "inherited" ? 1 : scenario == "break" ? 2 : lines.Length);
        if (scenario == "wrap") lines.Length.Should().BeGreaterThan(1);
        var publicContent = view.BuildPdfContent();
        var fill = publicContent.Pages.Single().Ops.SelectMany(Flat).OfType<PdfFillRect>()
            .Single(rect => rect.Color.R == 0xAA && rect.Color.G == 0xCC && rect.Color.B == 0xAA);
        fill.Width.Should().BeApproximately(width, .001);
        var margins = cell.Margins ?? table.DefaultCellMargins!;
        var left = observed.Paper!.Value.X + (fill.X + margins.LeftPt) * DipPerPoint;
        var available = (fill.Width - margins.LeftPt - margins.RightPt) * DipPerPoint;
        var factor = alignment == TextAlignment.Center ? .5 : alignment == TextAlignment.Right ? 1d : 0d;
        // Independent box geometry: the resolved paragraph alignment positions each physical
        // line within the authored cell padding. No production alignment planner is the oracle.
        foreach (var line in lines)
            line[0].XDip.Should().BeApproximately(left + Math.Max(0, available - line.Sum(glyph => glyph.AdvanceDip)) * factor, .001);
        if (!nested)
        {
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.CaretLeft.Should().BeApproximately(lines[0][0].XDip, .001);
            view.PlaceCaretInCell(0, 0, 0, 0, text.Length);
            view.CaretLeft.Should().BeApproximately(lines[^1][^1].XDip + lines[^1][^1].AdvanceDip, .001);
        }
        using var bytes = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(bytes.ToArray()); pdf.NumberOfPages.Should().Be(1);
        var letters = pdf.GetPage(1).Letters.ToArray(); letters.Should().HaveCount(glyphs.Length);
        for (var index = 0; index < glyphs.Length; index++)
            letters[index].StartBaseLine.X.Should().BeApproximately((glyphs[index].XDip - observed.Paper.Value.X) / DipPerPoint, .02);
        JsonSerializer.Serialize(new { table, document.Styles, document.DefaultRun, document.DefaultParagraph }).Should().Be(before);
        paragraph.Runs.Single().Should().BeSameAs(sourceRun); sourceRun.Formatting.Should().Be(sourceFormat);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        var reopened = DocumentEmbeddedFontTests.Reopen(document);
        var savedTable = nested ? ((Table)reopened.Blocks[0]).Rows[0].Cells[0].NestedTables.Single() : (Table)reopened.Blocks[0];
        ParagraphStyleCascade.Resolve(reopened, savedTable.Rows[0].Cells[0].Paragraphs.Single()).Alignment.Should().Be(alignment);
    }, CancellationToken.None);

    private static IEnumerable<PdfDrawOp> Flat(PdfDrawOp op) => op switch
    {
        PdfClipGroup clip => clip.Ops.SelectMany(Flat),
        PdfOpacityGroup opacity => opacity.Ops.SelectMany(Flat),
        PdfRotationGroup rotation => rotation.Ops.SelectMany(Flat),
        _ => [op],
    };
}
