using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Host;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using Xunit;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;

namespace FreeW.App.Host.Tests;

public sealed class SectionAwareDocumentPaginatorTests
{
    [Theory]
    [InlineData(PageVerticalAlignment.Justified, true, true)]
    [InlineData(PageVerticalAlignment.Justified, false, false)]
    [InlineData(PageVerticalAlignment.Top, true, false)]
    [InlineData(PageVerticalAlignment.Center, true, false)]
    [InlineData(PageVerticalAlignment.Bottom, true, false)]
    public void Justification_RequiresAContinuingSection(
        PageVerticalAlignment alignment, bool continues, bool expected)
    {
        Assert.Equal(expected, SectionAwareDocumentPaginator.ShouldJustifyBody(alignment, continues));
    }

    [StaFact]
    public void Justification_ComposesTheExistingPageWithoutRepaginating()
    {
        var flow = new FlowDocument { PagePadding = new Thickness(20) };
        flow.Blocks.Add(new WpfParagraph(new WpfRun("First paragraph")) { Margin = new Thickness(0) });
        flow.Blocks.Add(new WpfParagraph(new WpfRun("Second paragraph")) { Margin = new Thickness(0) });
        flow.Blocks.Add(new WpfParagraph(new WpfRun("Next page")) { BreakPageBefore = true });
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(400, 500);
        paginator.ComputePageCount();
        Assert.Equal(2, paginator.PageCount);
        var page = paginator.GetPage(0);
        var settings = TextDocument.CreateEmpty().Page;
        settings.VerticalAlignment = PageVerticalAlignment.Justified;
        var segment = new PaginationEngine.SegmentPagination(0, paginator.PageCount, settings, paginator, 0, 0, 0);
        var visual = new ContainerVisual();

        Assert.True(SectionAwareDocumentPaginator.TryAddJustifiedBodyVisual(visual, segment, page, 0));
        Assert.Single(visual.Children.Cast<Visual>());
        Assert.Equal(2, paginator.PageCount);
        var originalText = Free.Shared.Pdf.Wpf.WpfVisualTextOverlayExtractor.Extract(page.Visual!, 1);
        var justifiedText = Free.Shared.Pdf.Wpf.WpfVisualTextOverlayExtractor.Extract(visual, 1);
        Assert.True(justifiedText.Count == 2,
            string.Join(" | ", justifiedText.Select(t => $"{t.Text}@{t.Y}")));
        // The clipped source must not contribute the first run again in the later slice.
        Assert.Equal(originalText.Select(t => t.Text), justifiedText.Select(t => t.Text));
        Assert.Equal(originalText.Single(t => t.Text.Contains("First")).Y,
            justifiedText.Single(t => t.Text.Contains("First")).Y, 2);
        Assert.True(justifiedText.Single(t => t.Text.Contains("Second")).Y
            > originalText.Single(t => t.Text.Contains("Second")).Y + 50);
        Assert.False(SectionAwareDocumentPaginator.TryAddJustifiedBodyVisual(
            new ContainerVisual(), segment, paginator.GetPage(1), 1));
    }

    [StaFact]
    public void Justification_TreatsTableAndInlineDrawingAsAtomicFlow()
    {
        var flow = new FlowDocument { PagePadding = new Thickness(20) };
        flow.Blocks.Add(new WpfParagraph(new WpfRun("Before table")) { Margin = new Thickness(0) });
        var table = new System.Windows.Documents.Table();
        var group = new TableRowGroup();
        for (var i = 0; i < 2; i++)
        {
            var row = new System.Windows.Documents.TableRow();
            row.Cells.Add(new System.Windows.Documents.TableCell(new WpfParagraph(new WpfRun($"Cell {i}"))));
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        flow.Blocks.Add(table);
        var image = new System.Windows.Controls.Image
        {
            Width = 16,
            Height = 16,
            Source = new DrawingImage(new GeometryDrawing(Brushes.Blue, null, new RectangleGeometry(new Rect(0, 0, 16, 16))))
        };
        var paragraph = new WpfParagraph { Margin = new Thickness(0) };
        paragraph.Inlines.Add(new InlineUIContainer(image));
        paragraph.Inlines.Add(new WpfRun("After table"));
        flow.Blocks.Add(paragraph);
        flow.Blocks.Add(new WpfParagraph(new WpfRun("Next page")) { BreakPageBefore = true });
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(400, 500);
        paginator.ComputePageCount();
        var segment = new PaginationEngine.SegmentPagination(0, paginator.PageCount,
            TextDocument.CreateEmpty().Page, paginator, 0, 0, 0);
        var visual = new ContainerVisual();

        Assert.True(SectionAwareDocumentPaginator.TryAddJustifiedBodyVisual(visual, segment, paginator.GetPage(0), 0));
        Assert.Single(visual.Children.Cast<Visual>());
        Assert.Equal(2, paginator.PageCount);
        Assert.True(ContainsGlyphs(VisualTreeHelper.GetDrawing(visual.Children.Cast<Visual>().Single())));
    }

    private static bool ContainsGlyphs(Drawing? drawing) => drawing is GlyphRunDrawing
        || drawing is System.Windows.Media.DrawingGroup group && group.Children.Any(ContainsGlyphs);

    [StaFact]
    public void Justification_LeavesUnsupportedInlineControlUntouched()
    {
        var flow = new FlowDocument();
        var paragraph = new WpfParagraph();
        paragraph.Inlines.Add(new InlineUIContainer(new System.Windows.Controls.Button { Content = "Control" }));
        flow.Blocks.Add(paragraph);
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(400, 500);
        paginator.ComputePageCount();
        var segment = new PaginationEngine.SegmentPagination(0, paginator.PageCount,
            TextDocument.CreateEmpty().Page, paginator, 0, 0, 0);
        var visual = new ContainerVisual();

        Assert.False(SectionAwareDocumentPaginator.TryAddJustifiedBodyVisual(visual, segment, paginator.GetPage(0), 0));
        Assert.Empty(visual.Children.Cast<Visual>());
    }
}
