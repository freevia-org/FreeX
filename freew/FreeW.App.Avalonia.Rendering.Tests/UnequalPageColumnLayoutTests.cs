using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class UnequalPageColumnLayoutTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("left", 108d, 324d)]
    [InlineData("right", 324d, 108d)]
    [InlineData("equal", 216d, 216d)]
    public Task PersistedColumnWidthsControlActualWrappingOriginsAndSavedPdf(string preset, double firstPt, double secondPt) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            document.Page.ColumnCount = 2; document.Page.ColumnSpacingPt = 36; document.Page.ColumnsLineBetween = true;
            document.Page.ColumnWidthsPt = preset == "equal" ? null : [firstPt, secondPt];
            var formatting = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80", Ligatures = LigatureMode.NoneExplicit };
            Paragraph Text()
            {
                var paragraph = new Paragraph
                {
                    Formatting = ParagraphFormatting.Default with
                    { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                        KeepWithNext = false, KeepLinesTogether = false },
                };
                paragraph.Runs.Add(new Run(new string('H', 60), formatting));
                return paragraph;
            }
            var textParagraph = Text();
            textParagraph.Runs.Add(DocumentOps.CreateColumnBreak().Runs.Single());
            textParagraph.Runs.Add(new Run(new string('H', 60), formatting));
            document.Blocks.Add(textParagraph);
            document = DocumentEmbeddedFontTests.Reopen(document);
            document.Page.ColumnCount.Should().Be(2); document.Page.ColumnSpacingPt.Should().Be(36);
            if (preset == "equal") document.Page.ColumnWidthsPt.Should().BeNull();
            else document.Page.ColumnWidthsPt.Should().Equal(firstPt, secondPt);
            var paragraphs = document.Blocks.OfType<Paragraph>().ToArray(); paragraphs.Should().ContainSingle();
            paragraphs[0].Runs.Should().ContainSingle(run => run.IsColumnBreak);
            var before = JsonSerializer.Serialize(new { blocks = document.Blocks.Cast<object>().ToArray(), document.Page, document.Styles });
            using var view = Paint.Layout(document); view.ShowRuler = false;
            var paint = Paint.Capture(view.Render); paint.Paper.Should().NotBeNull();
            var glyphs = Paint.PhysicalGlyphs(paint); glyphs.Should().HaveCount(120);
            var reference = Paint.PhysicalGlyphs(Paint.Capture(context => context.DrawText(
                view.Build("H", DocumentRunFormattingResolver.Resolve(document, paragraphs[0], paragraphs[0].Runs[0])), new Point())));
            reference.Should().ContainSingle();
            glyphs.Should().OnlyContain(glyph => glyph.FontSHA256 == reference[0].FontSHA256 && glyph.OutlineSHA256 == reference[0].OutlineSHA256);
            foreach (var glyph in glyphs) glyph.AdvanceDip.Should().BeApproximately(reference[0].AdvanceDip, .001);
            var left = paint.Paper!.Value.X + document.Page.MarginLeftPt * DipPerPoint;
            var columns = new[] { glyphs[..60], glyphs[60..] };
            var widths = new[] { firstPt, secondPt };
            var origins = new[] { left, left + (firstPt + 36) * DipPerPoint };
            for (var index = 0; index < 2; index++)
            {
                var lines = columns[index].GroupBy(glyph => glyph.YDip).Select(line => line.ToArray()).ToArray();
                lines.Length.Should().BeGreaterThan(1, "both actual columns must wrap this source text");
                var capacity = (int)Math.Floor(widths[index] * DipPerPoint / reference[0].AdvanceDip);
                lines[0].Should().HaveCount(capacity, "each column must wrap using its authored width, not an equal representative width");
                foreach (var line in lines)
                {
                    line[0].XDip.Should().BeApproximately(origins[index], .001);
                    (line[^1].XDip + line[^1].AdvanceDip).Should().BeLessThanOrEqualTo(origins[index] + widths[index] * DipPerPoint + .001);
                }
            }
            columns[1][0].YDip.Should().BeApproximately(columns[0][0].YDip, .001, "the real column break must return to the next column top");
            var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
            var nativeRule = Nodes(drawing, Matrix.Identity).Where(node => node.Drawing is GeometryDrawing { Pen: not null, Geometry: not null })
                .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
                .Single(rect => rect.Width < .001 && Math.Abs(rect.Height - 648 * DipPerPoint) < .001);
            var expectedRuleX = Math.Floor(left + (firstPt + 18) * DipPerPoint) - .5;
            nativeRule.X.Should().BeApproximately(expectedRuleX, .001);
            var publicPdf = view.BuildPdfContent(); publicPdf.Pages.Should().ContainSingle();
            var rule = publicPdf.Pages[0].Ops.OfType<PdfLine>().Single(line => Math.Abs(line.X1 - line.X2) < .001);
            rule.X1.Should().BeApproximately((expectedRuleX - paint.Paper.Value.X) / DipPerPoint, .001);
            using var bytes = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(bytes.ToArray()); pdf.NumberOfPages.Should().Be(1);
            var letters = pdf.GetPage(1).Letters.ToArray(); letters.Should().HaveCount(glyphs.Length);
            for (var index = 0; index < glyphs.Length; index++)
                letters[index].StartBaseLine.X.Should().BeApproximately((glyphs[index].XDip - paint.Paper.Value.X) / DipPerPoint, .02);
            var savedRule = pdf.GetPage(1).ExperimentalAccess.Paths.Where(path => path.IsStroked)
                .SelectMany(path => path).SelectMany(path => path.Commands.OfType<UglyToad.PdfPig.Core.PdfSubpath.Line>())
                .Single(line => Math.Abs(line.From.X - line.To.X) < .001 && Math.Abs(line.From.Y - line.To.Y) > 600);
            savedRule.From.X.Should().BeApproximately(rule.X1, .02);
            JsonSerializer.Serialize(new { blocks = document.Blocks.Cast<object>().ToArray(), document.Page, document.Styles }).Should().Be(before);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }, CancellationToken.None);

    private sealed record Node(Drawing Drawing, Matrix Transform);
    private static IEnumerable<Node> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var node in Nodes(nested, transform)) yield return node;
            else yield return new(child, transform);
    }
}
