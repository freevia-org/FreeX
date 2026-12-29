using System.Linq;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Media;
using Free.Shared.Pdf.Wpf;
using FreeW.App.Host;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class MirrorIndentPaginationTests
{
    [StaFact]
    public void OrdinarySignedIndentsUseAuthoredEdgesInPrintAndScreenPagination()
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = false, IndentLeftPt = -18, IndentRightPt = 9,
                IndentLeftIsSet = true, IndentRightIsSet = true
            }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out _, segments);
        var flow = Assert.IsType<FlowDocument>(Assert.Single(segments).Paginator.Source);
        var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
        var (left, _, right, _) = PageLayout.MarginsDip(doc.Page);
        Assert.Equal(left - 24, flow.PagePadding.Left + paragraph.Margin.Left, 5);
        Assert.Equal(right + 12, flow.PagePadding.Right + paragraph.Margin.Right, 5);
        Assert.IsType<SectionAwareDocumentPaginator>(PrintLayout.BuildPaginator(editor));
        var printSegments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        _ = PaginatedEditorPanel.Build(editor, includeParityBlankPages: true, segmentPaginations: printSegments);
        var printFlow = Assert.IsType<FlowDocument>(Assert.Single(printSegments).Paginator.Source);
        var printParagraph = Assert.IsType<System.Windows.Documents.Paragraph>(printFlow.Blocks.FirstBlock);
        Assert.Equal(left - 24, printFlow.PagePadding.Left + printParagraph.Margin.Left, 5);
        Assert.Equal(right + 12, printFlow.PagePadding.Right + printParagraph.Margin.Right, 5);
    }

    [StaFact]
    public void CompatibilitySettingProjectsPrintEdgesOnEachPhysicalPage()
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        var formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36 };
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("First") { Formatting = formatting });
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("Second") { Formatting = formatting with { PageBreakBefore = true } });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out _, segments);
        foreach (var segment in segments.Take(2))
        {
            var flow = Assert.IsType<FlowDocument>(segment.Paginator.Source);
            var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
            Assert.Equal((segment.PageOffset % 2 == 0 ? 12 : 36) * 96.0 / 72.0, paragraph.Margin.Left, 5);
        }
        Assert.True(segments.Count >= 2);
    }

    [StaFact]
    public void ListMappingRequiresOneSourceParagraphPerRenderedItem()
    {
        var list = new System.Windows.Documents.List();
        list.ListItems.Add(new ListItem(new System.Windows.Documents.Paragraph()));
        list.ListItems.Add(new ListItem(new System.Windows.Documents.Paragraph()));
        var model = new FreeW.Core.Model.Paragraph("item")
        {
            Formatting = new ParagraphFormatting { ListKind = ListKind.Number, MirrorIndents = true }
        };
        var blocks = new FreeW.Core.Model.Block[] { model, new FreeW.Core.Model.Paragraph("second")
        {
            Formatting = model.Formatting
        } };
        Assert.True(PaginationEngine.IsSafeMirrorListMapping([list], [0, 0], blocks));
        Assert.False(PaginationEngine.IsSafeMirrorListMapping([list], [0], [model]));
        Assert.False(PaginationEngine.IsSafeMirrorListMapping([list], [0, 1], blocks));
    }

    [StaFact]
    public void NativeMirroredListItemContinuesWithoutRepeatingItsMarker()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var text = string.Join(" ", Enumerable.Repeat("long item", 4000));
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(text)
        {
            Formatting = new ParagraphFormatting
            {
                ListKind = ListKind.Number, MirrorIndents = true, IndentLeftPt = 48, IndentRightPt = 12
            }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        string? warning = null;
        PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, segments,
            mirrorWarning: reason => warning = reason);
        Assert.Null(warning);
        Assert.True(pages > 1);
        var flows = segments.Select(segment => Assert.IsType<FlowDocument>(segment.Paginator.Source)).ToArray();
        Assert.Single(flows.SelectMany(flow => flow.Blocks.OfType<System.Windows.Documents.List>()));
        // TextRange can include synthesized list markers. Read the actual runs instead.
        static System.Collections.Generic.IEnumerable<System.Windows.Documents.Paragraph> Paragraphs(FlowDocument flow)
        {
            foreach (var block in flow.Blocks)
            {
                if (block is System.Windows.Documents.Paragraph paragraph)
                    yield return paragraph;
                else if (block is System.Windows.Documents.List list)
                    foreach (var item in list.ListItems)
                        foreach (var child in item.Blocks.OfType<System.Windows.Documents.Paragraph>())
                            yield return child;
            }
        }
        var rendered = string.Concat(flows.SelectMany(Paragraphs)
            .SelectMany(paragraph => paragraph.Inlines.OfType<System.Windows.Documents.Run>())
            .Select(run => run.Text));
        for (var index = 0; index < flows.Length; index++)
        {
            var paragraph = Assert.Single(Paragraphs(flows[index]));
            Assert.Equal((segments[index].PageOffset % 2 == 0 ? 12 : 48) * 96.0 / 72.0,
                paragraph.Margin.Left, 5);
        }
        static string WithoutWhitespace(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        Assert.Equal(WithoutWhitespace(text), WithoutWhitespace(rendered));
        Assert.Equal(text, ((FreeW.Core.Model.Paragraph)doc.Blocks[0]).Runs[0].Text);
    }

    [StaFact]
    public void MirroredListItemSpanningPagesUsesOrdinaryPrintableFlowWithWarning()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(string.Join(" ", Enumerable.Repeat("long item", 4000)))
        {
            Formatting = new ParagraphFormatting
            {
                ListKind = ListKind.MultiLevel, MirrorIndents = true, IndentLeftPt = 48, IndentRightPt = 12
            }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        string? warning = null;
        PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, segments,
            mirrorWarning: reason => warning = reason);
        Assert.Contains("spans physical pages", warning);
        Assert.True(pages > 1);
        Assert.NotEmpty(segments);
        Assert.Equal(warning, segments[0].MirrorWarning);
        Assert.NotSame(System.Windows.Documents.DocumentPage.Missing, segments[0].Paginator.GetPage(0));
        Assert.True(((FreeW.Core.Model.Paragraph)doc.Blocks[0]).Formatting.MirrorIndents == true);
    }

    [StaFact]
    public void ConsecutiveNumberedItemsUseTheirPhysicalPagesMirrorEdges()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        for (var index = 0; index < 180; index++)
        {
            doc.Blocks.Add(new FreeW.Core.Model.Paragraph($"Item {index + 1}")
            {
                Formatting = new ParagraphFormatting
                {
                    ListKind = ListKind.Number, MirrorIndents = true,
                    IndentLeftPt = 48, IndentRightPt = 12
                }
            });
        }

        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        var assignment = PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, segments);
        Assert.True(pages >= 3);
        Assert.Equal(0, assignment[0]);
        Assert.True(assignment[^1] >= 2);
        var expectedNumber = 1;
        foreach (var segment in segments)
        {
            var flow = Assert.IsType<FlowDocument>(segment.Paginator.Source);
            foreach (var list in flow.Blocks.OfType<System.Windows.Documents.List>())
            {
                Assert.Equal(expectedNumber++, list.StartIndex);
                var item = Assert.Single(list.ListItems.Cast<ListItem>());
                var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(item.Blocks.FirstBlock);
                Assert.Equal((segment.PageOffset % 2 == 0 ? 12 : 48) * 96.0 / 72.0, paragraph.Margin.Left, 5);
                Assert.Equal((segment.PageOffset % 2 == 0 ? 48 : 12) * 96.0 / 72.0, paragraph.Margin.Right, 5);
            }
        }
        Assert.Equal(181, expectedNumber);
    }

    [StaFact]
    public void NegativeColumnEdgesPreserveOriginalColumnOriginsAndGaps()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Page.ColumnCount = 2;
        doc.Page.ColumnSpacingPt = 36;
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("body")
        {
            Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 24, IndentRightPt = -12 }
        });
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(doc));
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out _, segments);
        var flow = Assert.IsType<FlowDocument>(segments[0].Paginator.Source);
        var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
        Assert.Equal(12 * 96.0 / 72.0, flow.ColumnGap, 5);
        Assert.Equal((doc.Page.MarginLeftPt - 12) * 96.0 / 72.0, flow.PagePadding.Left + paragraph.Margin.Left, 5);

        var modelParagraph = (FreeW.Core.Model.Paragraph)doc.Blocks[0];
        modelParagraph.Formatting = modelParagraph.Formatting with { IndentRightPt = -600 };
        editor.LoadModel(doc);
        Assert.True(PaginationEngine.HasOverlappingMirrorColumns(doc));
        Assert.IsType<SectionAwareDocumentPaginator>(PrintLayout.BuildPaginator(editor));
        Assert.Equal(-600, modelParagraph.Formatting.IndentRightPt);
    }

    [StaFact]
    public void SingleColumnOverflowProjectsGlyphsOntoPhysicalSheet()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(string.Join(" ", Enumerable.Repeat("visible text", 40)))
        {
            Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 24, IndentRightPt = -100 }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var paginator = PrintLayout.BuildPaginator(editor);
        var page = paginator.GetPage(0);
        Assert.Equal(paginator.PageSize, page.Size);
        Assert.False(PaginationEngine.HasOverlappingMirrorColumns(doc));
        var overlays = WpfVisualTextOverlayExtractor.Extract(page.Visual, 1);
        Assert.Contains(overlays, overlay => overlay.Text.Contains("visible"));
    }

    [StaFact]
    public void PdfExtractionHonorsClipWithoutDroppingCrossingGlyphRuns()
    {
        var flow = new FlowDocument(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("selectable")));
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(400, 400);
        var page = paginator.GetPage(0);
        var root = new ContainerVisual { Clip = new RectangleGeometry(new Rect(0, 0, 400, 400)) };
        root.Children.Add(page.Visual);
        Assert.NotEmpty(WpfVisualTextOverlayExtractor.Extract(root, 1));
        root.Clip = new RectangleGeometry(new Rect(390, 390, 10, 10));
        Assert.Empty(WpfVisualTextOverlayExtractor.Extract(root, 1));
    }

    [StaFact]
    public void ColumnFlowChangesEdgesOnlyAtPhysicalPageBoundary()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Page.ColumnCount = 2;
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(
            string.Join(" ", Enumerable.Range(1, 2200).Select(i => $"word{i:0000}")))
        {
            Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 24, IndentRightPt = 6 }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, segments);
        Assert.True(pages >= 2);
        foreach (var segment in segments.Take(2))
        {
            var flow = Assert.IsType<FlowDocument>(segment.Paginator.Source);
            Assert.True(double.IsFinite(flow.ColumnWidth));
            var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
            var expected = (segment.PageOffset % 2 == 0 ? 6 : 24) * 96.0 / 72.0;
            Assert.True(Math.Abs(expected - paragraph.Margin.Left) < 0.00001,
                $"Page offset {segment.PageOffset}, pages {segment.PageCount}, margin {paragraph.Margin.Left}, expected {expected}");
        }
    }

    [StaFact]
    public void OddSectionStartUsesPhysicalPageAfterParityBlank()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("cover")
        {
            SectionBreak = new FreeW.Core.Model.Section(new PageSettings(), SectionBreakKind.OddPage)
        });
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("mirrored")
        {
            Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 48, IndentRightPt = 12 }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out _, segments);
        var flow = Assert.IsType<FlowDocument>(segments.First(s => s.PageOffset == 1).Paginator.Source);
        var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
        Assert.Equal(12 * 96.0 / 72.0, paragraph.Margin.Left, 5);
        Assert.Equal(48 * 96.0 / 72.0, paragraph.Margin.Right, 5);
    }

    [StaFact]
    public void NegativeSingleColumnEdgeExpandsContentBoxWithoutMovingTextOrigin()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("body")
        {
            Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 24, IndentRightPt = -12 }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out _, segments);
        var flow = Assert.IsType<FlowDocument>(segments[0].Paginator.Source);
        var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
        Assert.Equal((doc.Page.MarginLeftPt - 12) * 96.0 / 72.0, flow.PagePadding.Left + paragraph.Margin.Left, 5);
    }

    [Fact]
    public void PagewisePathAcceptsSectionsColumnsAndSingleColumnNegativeEdges()
    {
        static TextDocument Mirrored()
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new FreeW.Core.Model.Paragraph("body")
            {
                Formatting = new ParagraphFormatting { MirrorIndents = true, IndentLeftPt = 24 }
            });
            return doc;
        }

        var columns = Mirrored();
        columns.Page.ColumnCount = 2;
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(columns));

        var sections = Mirrored();
        ((FreeW.Core.Model.Paragraph)sections.Blocks[0]).SectionBreak =
            new FreeW.Core.Model.Section(new PageSettings());
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(sections));

        var negative = Mirrored();
        var paragraph = (FreeW.Core.Model.Paragraph)negative.Blocks[0];
        paragraph.Formatting = paragraph.Formatting with { IndentRightPt = -12 };
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(negative));
        negative.Page.ColumnCount = 2;
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(negative));
        Assert.True(PaginationEngine.UsesPagewiseMirrorIndents(Mirrored()));
    }

    [StaFact]
    public void SplitBodyParagraphIsRemeasuredWithEachPagesPhysicalEdges()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Styles["Mirrored"] = new DocumentStyle
        {
            Id = "Mirrored", Name = "Mirrored",
            Paragraph = new ParagraphFormatting
            {
                MirrorIndents = true, IndentLeftPt = 48, IndentRightPt = 12
            }
        };
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(
            string.Join(" ", Enumerable.Range(1, 1800).Select(i => $"word{i:0000}")))
        {
            StyleId = "Mirrored"
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var segments = new System.Collections.Generic.List<PaginationEngine.SegmentPagination>();
        PaginationEngine.ComputeBlockPageAssignment(editor, out var pages, segments);
        Assert.True(pages >= 3);
        Assert.True(segments.Count >= 3);
        foreach (var segment in segments.Take(3))
        {
            var flow = Assert.IsType<FlowDocument>(segment.Paginator.Source);
            var paragraph = Assert.IsType<System.Windows.Documents.Paragraph>(flow.Blocks.FirstBlock);
            var odd = segment.PageOffset % 2 == 0;
            Assert.Equal((odd ? 12 : 48) * 96.0 / 72.0, paragraph.Margin.Left, 5);
            Assert.Equal((odd ? 48 : 12) * 96.0 / 72.0, paragraph.Margin.Right, 5);
            if (segment.PageOffset > 0)
                Assert.Equal(0, paragraph.TextIndent);
        }
        Assert.IsType<SectionAwareDocumentPaginator>(PrintLayout.BuildPaginator(editor));
    }
}
