using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class UnequalPageColumnFlowTests
{
    private const double Dip = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task AutomaticPageFlowRewrapsEachDestinationBandAndPointerRetainsSource(bool reverse, bool shaped) => Session.Dispatch(() =>
    {
        var document = Source(reverse, shaped);
        document = DocumentEmbeddedFontTests.Reopen(document);
        var paragraph = (Paragraph)document.Blocks.Single();
        document.Page.ColumnWidthsPt.Should().Equal(reverse ? [324d, 108d] : [108d, 324d]);
        paragraph.PlainText.Should().Be(new string('H', 1000));
        var before = JsonSerializer.Serialize(new { paragraph, document.Page });
        using var view = Paint.Layout(document); view.ShowRuler = false;
        var window = new Window { Width = 816, Height = 1200, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
            view.Focus().Should().BeTrue(); view.BodyUsesShapedLiteralText(paragraph).Should().Be(shaped);
            var paint = Paint.Capture(view.Render); var glyphs = Paint.PhysicalGlyphs(paint); glyphs.Should().HaveCount(1000);
            var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
            var papers = Nodes(drawing, Matrix.Identity).Where(node => node.Drawing is GeometryDrawing
                { Brush: ISolidColorBrush { Color: var c }, Geometry: not null } && c == Colors.White)
                .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
                .Where(rect => Math.Abs(rect.Width - 816) < .001 && Math.Abs(rect.Height - 288) < .001)
                .OrderBy(rect => rect.Y).ToArray();
            papers.Should().HaveCount(2);
            var widths = document.Page.ColumnWidthsPt!;
            var remaining = 1000; var assigned = 0;
            Paint.PhysicalGlyph? secondColumnFirst = null;
            var secondColumnOffset = 0;
            foreach (var paper in papers)
            {
                for (var column = 0; column < 2; column++)
                {
                    var left = paper.X + (72 + (column == 0 ? 0 : widths[0] + 36)) * Dip;
                    var capacity = (int)Math.Floor(widths[column] * Dip / glyphs[0].AdvanceDip);
                    var columnGlyphs = glyphs.Where(glyph => glyph.YDip >= paper.Y && glyph.YDip < paper.Bottom
                        && glyph.XDip >= left - .001 && glyph.XDip + glyph.AdvanceDip <= left + widths[column] * Dip + .001).ToArray();
                    var expectedCount = Math.Min(remaining, 14 * capacity);
                    columnGlyphs.Should().HaveCount(expectedCount);
                    if (assigned == 0) secondColumnOffset = expectedCount;
                    if (paper == papers[0] && column == 1) secondColumnFirst = columnGlyphs[0];
                    var lines = columnGlyphs.GroupBy(glyph => glyph.YDip).Select(line => line.ToArray()).ToArray();
                    foreach (var line in lines)
                    {
                        line.Should().HaveCount(Math.Min(capacity, remaining));
                        line[0].XDip.Should().BeApproximately(left, .001);
                        remaining -= line.Length;
                    }
                    assigned += columnGlyphs.Length;
                }
            }
            assigned.Should().Be(1000); remaining.Should().Be(0); secondColumnFirst.Should().NotBeNull();
            var target = secondColumnFirst!;
            var point = view.TranslatePoint(new Point(target.XDip + target.AdvanceDip * .15, target.YDip - target.EmSizeDip * .5), window);
            point.Should().NotBeNull(); window.MouseDown(point!.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
            view.SelectedText.Should().Be("H");
            view.TryGetDisplaySelectionProjection(out var owner, out var selection).Should().BeTrue();
            owner.Should().BeSameAs(paragraph); selection.DisplayStart.Should().Be(secondColumnOffset);
            selection.DisplayEnd.Should().Be(secondColumnOffset + 1);
            using var bytes = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, bytes).Backend.Should().Be(PdfExportBackend.Skia);
            using var pdf = PdfDocument.Open(bytes.ToArray()); pdf.NumberOfPages.Should().Be(2);
            pdf.GetPages().Sum(page => page.Letters.Count).Should().Be(1000);
            JsonSerializer.Serialize(new { paragraph, document.Page }).Should().Be(before);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Theory]
    [InlineData(DocumentViewMode.WebLayout)]
    [InlineData(DocumentViewMode.Draft)]
    public Task NonPrintModesKeepTheirSingleColumnGeometry(DocumentViewMode mode) => Session.Dispatch(() =>
    {
        var document = Source(false, false); document.Page.HeightPt = 792;
        using var actual = new DocumentView { ViewMode = mode }; actual.LoadDocument(document);
        actual.Measure(new Size(816, 1200)); actual.Arrange(new Rect(0, 0, 816, 1200)); actual.ShowRuler = false;
        var unequal = Paint.PhysicalGlyphs(Paint.Capture(actual.Render));
        var equalDocument = DocumentEmbeddedFontTests.Reopen(document); equalDocument.Page.ColumnWidthsPt = null;
        using var expected = new DocumentView { ViewMode = mode }; expected.LoadDocument(equalDocument);
        expected.Measure(new Size(816, 1200)); expected.Arrange(new Rect(0, 0, 816, 1200)); expected.ShowRuler = false;
        var equal = Paint.PhysicalGlyphs(Paint.Capture(expected.Render));
        unequal.Select(glyph => (glyph.XDip, glyph.YDip, glyph.AdvanceDip)).Should()
            .Equal(equal.Select(glyph => (glyph.XDip, glyph.YDip, glyph.AdvanceDip)));
        document.Page.ColumnWidthsPt.Should().Equal(108d, 324d);
    }, CancellationToken.None);

    private static TextDocument Source(bool reverse, bool shaped)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Page.HeightPt = 216; document.Page.MarginTopPt = document.Page.MarginBottomPt = 24;
        document.Page.ColumnCount = 2; document.Page.ColumnSpacingPt = 36;
        document.Page.ColumnWidthsPt = reverse ? [324d, 108d] : [108d, 324d];
        var formatting = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80", KerningMinSizePt = 1 };
        var paragraph = new Paragraph
        {
            Formatting = ParagraphFormatting.Default with { LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
                SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true,
                KeepLinesTogether = false, KeepWithNext = false, WidowControl = false, WidowControlIsSet = true },
            MarkFormatting = shaped ? null : formatting,
        };
        paragraph.Runs.Add(new Run(new string('H', 1000), formatting)); document.Blocks.Add(paragraph);
        return document;
    }

    private sealed record Node(Drawing Drawing, Matrix Transform);
    private static IEnumerable<Node> Nodes(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested) foreach (var node in Nodes(nested, transform)) yield return node;
            else yield return new(child, transform);
    }
}
