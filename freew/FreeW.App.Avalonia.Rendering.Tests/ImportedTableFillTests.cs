using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ImportedTableFillTests
{
    private const double DipPerPoint = 4d / 3;
    private const string Base = "#A6B7C8", Header = "#CC6677", Band1 = "#4477AA", Band2 = "#228833", Direct = "#DDCC77";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("bands")]
    [InlineData("look-off")]
    [InlineData("direct")]
    [InlineData("nested")]
    [InlineData("clear")]
    public Task ImportedConditionalCellFillsReachNativePaintAndPublicSavedPdfWithoutChangingSource(string scenario) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            // Deliberately collide with a real gallery style: the imported styles.xml definition owns the fill.
            var gallery = DocumentTableStyle.Catalog.First(style => style.HeaderBand?.FillHex is not null);
            var id = gallery.WordStyleId;
            var table = Table.Create(4, 2); table.TableStyleId = id;
            table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 240;
            table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([120, 120]);
            table.Formatting = new TableFormatting
            { HeaderRow = scenario != "look-off", BandedRows = scenario != "look-off", Borders = false };
            for (var row = 0; row < 4; row++) for (var col = 0; col < 2; col++)
            {
                var p = table.Rows[row].Cells[col].Paragraphs.Single();
                p.Runs.Clear(); p.Runs.Add(new Run($"R{row}C{col}", DocumentEmbeddedFontTests.Formatting()));
            }
            document.Styles["FillBase"] = new DocumentStyle
            { Id = "FillBase", Name = "Fill base", Type = StyleType.Table,
                PreservedTableStyleXml = Style("FillBase", $"<w:tcPr><w:shd w:fill='{Base[1..]}'/></w:tcPr>") };
            document.Styles[id] = new DocumentStyle
            { Id = id, Name = "Imported fill", Type = StyleType.Table, BasedOnStyleId = "FillBase",
                PreservedTableStyleXml = Style(id, "<w:basedOn w:val='FillBase'/>"
                    + Condition("firstRow", scenario == "clear" ? "auto" : Header[1..])
                    + Condition("band1Horz", Band1[1..]) + Condition("band2Horz", Band2[1..])) };
            if (scenario is "direct" or "clear") table.Rows[0].Cells[1].ShadingColorHex = Direct;
            if (scenario == "nested")
            {
                var outer = Table.Create(1, 1); outer.AutoFit = AutoFitMode.Fixed; outer.PreferredWidthPt = 300;
                outer.ColumnWidthsPt.Clear(); outer.ColumnWidthsPt.Add(300);
                outer.Formatting = new TableFormatting { HeaderRow = false, BandedRows = false, Borders = false };
                outer.Rows[0].Cells[0].NestedTables.Add(table); document.Blocks.Add(outer);
            }
            else document.Blocks.Add(table);
            document = DocumentEmbeddedFontTests.Reopen(document);
            table = scenario == "nested" ? ((Table)document.Blocks[0]).Rows[0].Cells[0].NestedTables.Single() : (Table)document.Blocks[0];
            table.TableStyleId.Should().Be(id); table.Rows.Should().HaveCount(4);
            document.Styles[id].BasedOnStyleId.Should().Be("FillBase");
            document.Styles[id].PreservedTableStyleXml.Should().Contain("firstRow");
            var source = JsonSerializer.Serialize(new { table, styles = document.Styles });
            var rows = table.Rows.ToArray(); var cells = rows.SelectMany(row => row.Cells).ToArray();
            using var view = BodyTableGlyphPdfSaveTests.Layout(document);
            view.ShowRuler = false;
            var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
            var nodes = Nodes(drawing, Matrix.Identity).ToArray();
            var paper = nodes.Where(n => n.Drawing is GeometryDrawing { Brush: ISolidColorBrush { Color: var c }, Geometry: not null } && c == Colors.White)
                .Select(n => ((GeometryDrawing)n.Drawing).Geometry!.Bounds.TransformToAABB(n.Transform))
                .Single(rect => Math.Abs(rect.Width - document.Page.WidthPt * DipPerPoint) < .001
                    && Math.Abs(rect.Height - document.Page.HeightPt * DipPerPoint) < .001);
            var painted = nodes.Where(n => n.Drawing is GeometryDrawing { Brush: ISolidColorBrush, Geometry: not null })
                .Select(n => (Rect: ((GeometryDrawing)n.Drawing).Geometry!.Bounds.TransformToAABB(n.Transform),
                    Hex: ((ISolidColorBrush)((GeometryDrawing)n.Drawing).Brush!).Color.ToString()))
                .Where(n => Math.Abs(n.Rect.Width - 120 * DipPerPoint) < .001 && n.Rect.Height > 0)
                .OrderBy(n => n.Rect.Y).ThenBy(n => n.Rect.X).ToArray();
            string?[] expected = scenario switch
            {
                "look-off" => [Base, Base, Base, Base, Base, Base, Base, Base],
                "direct" => [Header, Direct, Band1, Band1, Band2, Band2, Band1, Band1],
                "clear" => [null, Direct, Band1, Band1, Band2, Band2, Band1, Band1],
                _ => [Header, Header, Band1, Band1, Band2, Band2, Band1, Band1],
            };
            var expectedColors = expected.Where(c => c is not null).Select(c => Color.Parse(c!).ToString()).ToArray();
            // The literal XML colors above are the oracle; no production style resolver computes expected fills.
            painted.Select(p => p.Hex).Should().Equal(expectedColors);
            var content = view.BuildPdfContent();
            var publicFills = content.Pages.Single().Ops.SelectMany(Flat).OfType<PdfFillRect>()
                .Where(fill => Math.Abs(fill.Width - 120) < .001 && fill.Height > 0)
                .OrderByDescending(fill => fill.Y).ThenBy(fill => fill.X).ToArray();
            publicFills.Select(fill => Color.FromRgb(fill.Color.R, fill.Color.G, fill.Color.B).ToString()).Should().Equal(expectedColors);
            using var bytes = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(bytes.ToArray()); pdf.NumberOfPages.Should().Be(1);
            var saved = pdf.GetPage(1).ExperimentalAccess.Paths.Where(path => path.IsFilled)
                .Select(path =>
                {
                    var points = path.SelectMany(subpath => subpath.Commands.OfType<PdfSubpath.Line>())
                        .SelectMany(line => new[] { line.From, line.To }).ToArray();
                    var rect = points.Length == 0 ? default : new Rect(points.Min(p => p.X), points.Min(p => p.Y),
                        points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
                    return (Rect: rect, Hex: Hex(path.FillColor));
                })
                .Where(item => Math.Abs(item.Rect.Width - 120) < .02 && item.Rect.Height > 0)
                .OrderByDescending(item => item.Rect.Bottom).ThenBy(item => item.Rect.Left).ToArray();
            saved.Select(item => item.Hex).Should().Equal(expected.Where(c => c is not null));
            for (var index = 0; index < painted.Length; index++)
            {
                var native = painted[index].Rect;
                publicFills[index].X.Should().BeApproximately((native.X - paper.X) / DipPerPoint, .001);
                publicFills[index].Height.Should().BeApproximately(native.Height / DipPerPoint, .001);
            }
            JsonSerializer.Serialize(new { table, styles = document.Styles }).Should().Be(source);
            table.Rows.Should().Equal(rows); rows.SelectMany(row => row.Cells).Should().Equal(cells);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            var reloaded = DocumentEmbeddedFontTests.Reopen(document);
            reloaded.Styles[id].PreservedTableStyleXml.Should().Be(document.Styles[id].PreservedTableStyleXml);
        }, CancellationToken.None);

    private static string Style(string id, string body) =>
        $"<w:style xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main' w:type='table' w:styleId='{id}'>{body}</w:style>";
    private static string Condition(string name, string color) =>
        $"<w:tblStylePr w:type='{name}'><w:tcPr><w:shd w:val='clear' w:fill='{color}'/></w:tcPr></w:tblStylePr>";
    private sealed record Node(Drawing Drawing, Matrix Transform);
    private static IEnumerable<Node> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested) foreach (var node in Nodes(nested, transform)) yield return node;
            else yield return new(drawing, transform);
    }
    private static string? Hex(IColor? color)
    {
        if (color is null) return null; var (r, g, b) = color.ToRGBValues();
        return $"#{(int)Math.Round((double)r * 255):X2}{(int)Math.Round((double)g * 255):X2}{(int)Math.Round((double)b * 255):X2}";
    }
    private static IEnumerable<PdfDrawOp> Flat(PdfDrawOp op) => op switch
    {
        PdfClipGroup clip => clip.Ops.SelectMany(Flat),
        PdfOpacityGroup opacity => opacity.Ops.SelectMany(Flat),
        PdfRotationGroup rotation => rotation.Ops.SelectMany(Flat),
        _ => [op],
    };
}
