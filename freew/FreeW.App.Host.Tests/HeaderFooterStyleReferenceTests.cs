using TextRange = System.Windows.Documents.TextRange;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class HeaderFooterStyleReferenceTests
{
    [StaFact]
    public void Print_keeps_cached_style_reference_when_rendered_block_mapping_is_unknown()
    {
        var (model, slot) = CreateDocument();
        var flow = new System.Windows.Documents.FlowDocument { PageWidth = 400, PageHeight = 400 };
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("First fragment")));
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Extra fragment")));
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Second fragment")));
        var inner = ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        var paginator = new HeaderFooterPaginator(inner, model, model.Page);

        Assert.Equal(new[] { -1, -1 }, paginator.StyleReferencePages());
        var spans = Assert.IsAssignableFrom<IReadOnlyList<StyleReferencePageSpan>>(paginator.StyleReferenceSpans());
        Assert.All(spans, span => Assert.Equal(new StyleReferencePageSpan(-1, -1), span));
        var context = new HeaderFooterBandContext(1, null, 1, PhysicalPageIndex: 0,
            BlockPageIndices: paginator.StyleReferencePages(), BlockPageSpans: spans);
        var band = HeaderFooterBandRenderer.BuildFlow(model, slot.Paragraphs, null, true, context, 300, null);
        Assert.Contains("cached", new TextRange(band.ContentStart, band.ContentEnd).Text);
    }

    [StaFact]
    public void Header_and_footer_display_the_heading_on_each_physical_page_without_changing_the_story()
    {
        var (model, slot) = CreateDocument();
        int[] pages = [0, 1];

        var first = PageBox.BuildHfSubEditor(model, slot, 0, 0, isHeader: true, isActivated: false,
            physicalPageIndex: 0, blockPageIndices: pages);
        var second = PageBox.BuildHfSubEditor(model, slot, 0, 0, isHeader: false, isActivated: false,
            physicalPageIndex: 1, blockPageIndices: pages);

        Assert.Contains("First chapter", new TextRange(first.Document.ContentStart, first.Document.ContentEnd).Text);
        Assert.Contains("Second chapter", new TextRange(second.Document.ContentStart, second.Document.ContentEnd).Text);
        Assert.Equal("cached", slot.Paragraphs.Single().Runs.Single().Text);
    }

    [StaFact]
    public void Refresh_uses_new_assignments_and_leaves_locked_fields_and_codes_alone()
    {
        var (model, slot) = CreateDocument();
        var locked = Run.ComplexFieldRun(" STYLEREF 1 ", "locked");
        locked.ComplexField = locked.ComplexField!.WithLock(true);
        var code = Run.ComplexFieldRun(" STYLEREF 1 ", "code cache");
        code.ComplexField = code.ComplexField! with { ShowCode = true };
        slot.Paragraphs[0].Runs.Add(locked);
        slot.Paragraphs[0].Runs.Add(code);
        var editor = PageBox.BuildHfSubEditor(model, slot, 0, 0, isHeader: true, isActivated: false,
            physicalPageIndex: 0, blockPageIndices: [0, 1]);

        DocumentView.ResolveHeaderFooterStyleReferences(editor.Document, model, 0, [1, 0]);
        var text = new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Text;
        Assert.Contains("Second chapter", text);
        Assert.Contains("locked", text);
        Assert.Contains("STYLEREF", text);
        Assert.Equal("cached", slot.Paragraphs[0].Runs[0].Text);
        Assert.Equal("locked", locked.Text);
        editor.CommitToModel();
        Assert.Equal("cached", ((FreeW.Core.Model.Paragraph)editor.Model.Blocks[0]).Runs[0].Text);
    }

    [StaFact]
    public void Print_uses_the_rendered_body_pagination_for_each_band()
    {
        var (model, slot) = CreateDocument();
        var flow = new System.Windows.Documents.FlowDocument
        {
            PageWidth = 400,
            PageHeight = 400,
            PagePadding = new System.Windows.Thickness(20)
        };
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("First chapter")));
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Second chapter"))
        {
            BreakPageBefore = true
        });
        var inner = ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        var paginator = new HeaderFooterPaginator(inner, model, model.Page);
        var pages = paginator.StyleReferencePages();
        Assert.Equal(new[] { 0, 1 }, pages);
        var context = new HeaderFooterBandContext(2, null, 2, PhysicalPageIndex: 1, BlockPageIndices: pages);
        var band = HeaderFooterBandRenderer.BuildFlow(model, slot.Paragraphs, null, true, context, 300, null);
        Assert.Contains("Second chapter", new TextRange(band.ContentStart, band.ContentEnd).Text);
        Assert.Equal("cached", slot.Paragraphs[0].Runs[0].Text);
    }

    [StaFact]
    public void Print_resolves_first_and_last_style_on_a_continued_paragraphs_final_page()
    {
        var (model, _) = CreateDocument();
        var flow = new System.Windows.Documents.FlowDocument
        {
            PageWidth = 400, PageHeight = 220,
            PagePadding = new System.Windows.Thickness(20), FontSize = 12
        };
        var longParagraph = new System.Windows.Documents.Paragraph
        {
            Margin = new System.Windows.Thickness(0)
        };
        for (var i = 0; i < 27; i++)
        {
            longParagraph.Inlines.Add(new System.Windows.Documents.Run("First chapter"));
            longParagraph.Inlines.Add(new System.Windows.Documents.LineBreak());
        }
        flow.Blocks.Add(longParagraph);
        flow.Blocks.Add(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("Second chapter"))
        {
            Margin = new System.Windows.Thickness(0)
        });
        var inner = ((System.Windows.Documents.IDocumentPaginatorSource)flow).DocumentPaginator;
        var paginator = new HeaderFooterPaginator(inner, model, model.Page);
        var spans = Assert.IsAssignableFrom<IReadOnlyList<StyleReferencePageSpan>>(paginator.StyleReferenceSpans());
        Assert.True(spans[0].LastPage > spans[0].FirstPage);
        Assert.Equal(spans[0].LastPage, spans[1].FirstPage);
        var first = Run.ComplexFieldRun(" STYLEREF 1 ", "cached").ComplexField!;
        var last = Run.ComplexFieldRun(" STYLEREF 1 \\l ", "cached").ComplexField!;
        Assert.Equal("First chapter", StyleReferencePageResolver.Resolve(model, first, spans[0].LastPage, spans, "cached"));
        Assert.Equal("Second chapter", StyleReferencePageResolver.Resolve(model, last, spans[0].LastPage, spans, "cached"));
    }

    [StaFact]
    public void Segment_pagination_tracks_the_continued_heading()
    {
        var (model, _) = CreateDocument();
        var heading = (FreeW.Core.Model.Paragraph)model.Blocks[0];
        heading.Runs.Clear();
        heading.Runs.Add(new Run(string.Join(" ", Enumerable.Repeat("First chapter", 900))));
        var editor = new DocumentView();
        editor.LoadModel(model);
        var spans = new StyleReferencePageSpan[model.Blocks.Count];
        PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, [], blockPageSpans: spans);
        Assert.True(pages > 1);
        Assert.True(spans[0].LastPage > spans[0].FirstPage);
        var field = Run.ComplexFieldRun(" STYLEREF 1 ", "cached").ComplexField!;
        Assert.Contains("First chapter", StyleReferencePageResolver.Resolve(model, field, spans[0].LastPage, spans, "cached"));

        // A footnote forces the per-page reserve/paragraph continuation path.
        model.Footnotes[1] = new Footnote(1, "A short note.");
        heading.Runs.Add(Run.FootnoteReference(1));
        editor.LoadModel(model);
        PaginationEngine.ComputeBlockPageAssignment(editor, out pages, [], blockPageSpans: spans);
        Assert.True(pages > 1);
        Assert.True(spans[0].LastPage > spans[0].FirstPage);
        Assert.Contains("First chapter", StyleReferencePageResolver.Resolve(model, field, spans[0].LastPage, spans, "cached"));
    }

    private static (TextDocument Model, HeaderFooter Slot) CreateDocument()
    {
        var model = TextDocument.CreateEmpty();
        model.Blocks.Clear();
        model.Blocks.Add(new FreeW.Core.Model.Paragraph("First chapter") { StyleId = "Heading1" });
        model.Blocks.Add(new FreeW.Core.Model.Paragraph("Second chapter") { StyleId = "Heading1" });
        var slot = new HeaderFooter();
        var paragraph = new FreeW.Core.Model.Paragraph();
        paragraph.Runs.Add(Run.ComplexFieldRun(" STYLEREF 1 ", "cached"));
        slot.Paragraphs.Add(paragraph);
        return (model, slot);
    }
}
