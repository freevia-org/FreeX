using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using System.Linq;
using System.Windows.Documents;
using System.Windows;
using Xunit;
using ModelParagraph = FreeW.Core.Model.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class DocumentViewMirrorIndentTests
{
    [StaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void OrdinaryOutdentsUsePageMarginsWithoutSwappingOrChangingReadback(int page)
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = false, IndentLeftPt = -18, IndentRightPt = -6,
                IndentLeftIsSet = true, IndentRightIsSet = true
            }
        });
        doc.Blocks.Add(new ModelParagraph("Ordinary"));
        var view = new DocumentView();
        view.LoadModel(doc);
        var blocks = view.Document.Blocks.ToList();
        foreach (var block in blocks)
            view.Document.Blocks.Remove(block);
        var box = new PageBox(page, doc.Page, blocks, sourceModel: doc);
        var paragraphs = box.Body.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
        var (left, _, right, _) = PageLayout.MarginsDip(doc.Page);
        Assert.Equal(left - 24, box.Body.Padding.Left + paragraphs[0].Margin.Left, 5);
        Assert.Equal(right - 8, box.Body.Padding.Right + paragraphs[0].Margin.Right, 5);
        Assert.Equal(left, box.Body.Padding.Left + paragraphs[1].Margin.Left, 5);

        var readback = new DocumentView();
        readback.LoadModel(doc);
        var expansion = DocumentView.GetMirrorScreenExpansion(readback.Document.Blocks, left, right);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(readback.Document.Blocks, page, expansion);
        var paragraph = readback.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First();
        paragraph.Inlines.Add(new System.Windows.Documents.Run(" edited"));
        paragraph.Margin = new Thickness(paragraph.Margin.Left, paragraph.Margin.Top,
            paragraph.Margin.Right + 8, paragraph.Margin.Bottom);
        readback.CommitToModel();
        var formatting = Assert.IsType<ModelParagraph>(readback.Model.Blocks[0]).Formatting;
        Assert.Equal(-18, formatting.IndentLeftPt, 5);
        Assert.Equal(0, formatting.IndentRightPt, 5);
        Assert.False(formatting.MirrorIndents == true);
    }

    [StaTheory]
    [InlineData(0, 36, 12)]
    [InlineData(1, 12, 36)]
    [InlineData(2, 36, 12)]
    public void CompatibilityProjectionPreservesAuthoredEdgesOnEdit(int page, double left, double right)
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body") { Formatting = new ParagraphFormatting
        {
            MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36,
            IndentLeftIsSet = true, IndentRightIsSet = true
        }});
        var view = new DocumentView();
        view.LoadModel(doc);
        if (page > 0)
            DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, page);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        Assert.Equal(left * 96 / 72, paragraph.Margin.Left, 5);
        Assert.Equal(right * 96 / 72, paragraph.Margin.Right, 5);
        paragraph.Inlines.Add(new System.Windows.Documents.Run(" edited"));
        view.CommitToModel();
        var result = Assert.IsType<ModelParagraph>(Assert.Single(view.Model.Blocks)).Formatting;
        Assert.True(result.MirrorIndents);
        Assert.Equal(12, result.IndentLeftPt, 5);
        Assert.Equal(36, result.IndentRightPt, 5);
    }

    [StaTheory]
    [InlineData(1, 42, 36)]
    [InlineData(2, 12, 42)]
    public void CompatibilityProjectionMapsEditedPhysicalEdgeBackToAuthoredEdge(int page, double left, double right)
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body") { Formatting = new ParagraphFormatting
        {
            MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36,
            IndentLeftIsSet = true, IndentRightIsSet = true
        }});
        var view = new DocumentView();
        view.LoadModel(doc);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, page);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        paragraph.Margin = new Thickness(56, paragraph.Margin.Top, paragraph.Margin.Right, paragraph.Margin.Bottom);
        view.CommitToModel();
        var result = Assert.IsType<ModelParagraph>(Assert.Single(view.Model.Blocks)).Formatting;
        Assert.Equal(left, result.IndentLeftPt, 5);
        Assert.Equal(right, result.IndentRightPt, 5);
    }

    [StaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void PageBox_NegativeMirrorOutdentUsesMarginSpaceWithoutMovingOrdinaryParagraph(int page)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Mirrored")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = -18, IndentRightPt = 30
            }
        });
        doc.Blocks.Add(new ModelParagraph("Ordinary"));
        var view = new DocumentView();
        view.LoadModel(doc);
        var blocks = view.Document.Blocks.ToList();
        foreach (var block in blocks)
            view.Document.Blocks.Remove(block);
        var box = new PageBox(page, doc.Page, blocks, sourceModel: doc);
        var paragraphs = box.Body.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
        var (left, _, right, _) = PageLayout.MarginsDip(doc.Page);
        var mirrored = paragraphs[0].Margin;
        var ordinary = paragraphs[1].Margin;
        Assert.Equal(left + (page == 1 ? 30 : -18) * 96.0 / 72.0, box.Body.Padding.Left + mirrored.Left, 5);
        Assert.Equal(right + (page == 1 ? -18 : 30) * 96.0 / 72.0, box.Body.Padding.Right + mirrored.Right, 5);
        Assert.Equal(left, box.Body.Padding.Left + ordinary.Left, 5);
        Assert.Equal(right, box.Body.Padding.Right + ordinary.Right, 5);

        // The shifted margins must not become authored indents on an edit round trip.
        var readback = new DocumentView();
        readback.LoadModel(doc);
        var expansion = DocumentView.GetMirrorScreenExpansion(readback.Document.Blocks, left, right);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(readback.Document.Blocks, page, expansion);
        readback.CommitToModel();
        var result = (ModelParagraph)readback.Model.Blocks[0];
        Assert.Equal(-18, result.Formatting.IndentLeftPt, 5);
        Assert.Equal(30, result.Formatting.IndentRightPt, 5);
        Assert.Equal(0, ((ModelParagraph)readback.Model.Blocks[1]).Formatting.IndentLeftPt, 5);
    }

    [StaTheory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    public void PageBox_MixedBlocksPreserveMirrorOutdentAndColumnOrigins(int columns, int page)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Page.ColumnCount = columns;
        doc.Page.ColumnSpacingPt = 36;
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Mirrored")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = -12, IndentRightPt = 24,
                IndentLeftIsSet = true, IndentRightIsSet = true
            }
        });
        var table = new FreeW.Core.Model.Table();
        var row = new FreeW.Core.Model.TableRow();
        row.Cells.Add(new FreeW.Core.Model.TableCell("Cell"));
        table.Rows.Add(row);
        doc.Blocks.Add(table);
        doc.Blocks.Add(new ModelParagraph("Ordinary"));
        var view = new DocumentView();
        view.LoadModel(doc);
        var blocks = view.Document.Blocks.ToList();
        foreach (var block in blocks)
            view.Document.Blocks.Remove(block);
        var box = new PageBox(page, doc.Page, blocks, sourceModel: doc);
        var flow = box.Body.Document;
        var paragraphs = flow.Blocks.OfType<System.Windows.Documents.Paragraph>().ToArray();
        var renderedTable = flow.Blocks.OfType<System.Windows.Documents.Table>().Single();
        var (left, _, right, _) = PageLayout.MarginsDip(doc.Page);
        const double expansion = 16; // 12pt
        Assert.Equal(left + (page == 1 ? 32 : -16), box.Body.Padding.Left + paragraphs[0].Margin.Left, 5);
        Assert.Equal(right + (page == 1 ? -16 : 32), box.Body.Padding.Right + paragraphs[0].Margin.Right, 5);
        Assert.Equal(left, box.Body.Padding.Left + paragraphs[1].Margin.Left, 5);
        Assert.Equal(left, box.Body.Padding.Left + renderedTable.Margin.Left, 5);
        Assert.Equal(right, box.Body.Padding.Right + renderedTable.Margin.Right, 5);
        if (columns > 1)
        {
            var original = new FlowDocument();
            DocumentView.ApplyColumnLayout(original, doc.Page);
            Assert.Equal(original.ColumnWidth, flow.ColumnWidth - 2 * expansion, 5);
            Assert.Equal(original.ColumnGap, flow.ColumnGap + 2 * expansion, 5);
            Assert.Equal(original.ColumnWidth + original.ColumnGap, flow.ColumnWidth + flow.ColumnGap, 5);
        }

        var readback = new DocumentView();
        readback.LoadModel(doc);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(readback.Document.Blocks, page, expansion);
        readback.CommitToModel();
        var formatting = Assert.IsType<ModelParagraph>(readback.Model.Blocks[0]).Formatting;
        Assert.Equal(-12, formatting.IndentLeftPt, 5);
        Assert.Equal(24, formatting.IndentRightPt, 5);
        Assert.IsType<FreeW.Core.Model.Table>(readback.Model.Blocks[1]);
        Assert.Equal(0, Assert.IsType<ModelParagraph>(readback.Model.Blocks[2]).Formatting.IndentLeftPt, 5);
    }

    [StaFact]
    public void SplitParagraph_PageFragmentsKeepLogicalEdgesThroughEditUndoRedo()
    {
        var text = string.Join(" ", Enumerable.Range(0, 400).Select(i => $"word{i}"));
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph(text)
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var editor = new DocumentView();
        editor.LoadModel(doc);
        var panel = PaginatedEditorPanel.Build(editor);
        panel.AttachAsActiveSurface();
        try
        {
            Assert.True(panel.PageBoxes.Count >= 2);
            var first = panel.PageBoxes[0];
            var second = panel.PageBoxes[1];
            Assert.True(second.StartsWithTextSeam);
            var head = Assert.IsType<System.Windows.Documents.Paragraph>(first.Body.Document.Blocks.LastBlock);
            var tail = Assert.IsType<System.Windows.Documents.Paragraph>(second.Body.Document.Blocks.FirstBlock);
            Assert.Equal(48, head.Margin.Left, 5);
            Assert.Equal(16, tail.Margin.Left, 5);
            var seam = new TextRange(head.ContentStart, head.ContentEnd).Text.TrimEnd('\r', '\n').Length;
            first.Body.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)!.InsertTextInRun("<A>");
            second.Body.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!.InsertTextInRun("<B>");
            panel.CommitPendingEdits();
            var edited = Assert.IsType<FreeW.Core.Model.Paragraph>(Assert.Single(editor.Model.Blocks));
            Assert.Equal(text[..seam] + "<A><B>" + text[seam..], edited.PlainText);
            Assert.True(edited.Formatting.MirrorIndents);
            Assert.Equal(12, edited.Formatting.IndentLeftPt, 5);
            Assert.Equal(36, edited.Formatting.IndentRightPt, 5);
            editor.Undo();
            Assert.Equal(text, Assert.IsType<FreeW.Core.Model.Paragraph>(Assert.Single(editor.Model.Blocks)).PlainText);
            editor.Redo();
            var redone = Assert.IsType<FreeW.Core.Model.Paragraph>(Assert.Single(editor.Model.Blocks));
            Assert.Equal(edited.PlainText, redone.PlainText);
            Assert.Equal(12, redone.Formatting.IndentLeftPt, 5);
            Assert.Equal(36, redone.Formatting.IndentRightPt, 5);
        }
        finally
        {
            panel.Detach();
        }
    }

    [StaFact]
    public void PageBox_UsesPhysicalOrdinalRatherThanDisplayedLabel()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        var blocks = view.Document.Blocks.ToList();
        foreach (var block in blocks)
            view.Document.Blocks.Remove(block);
        var box = new PageBox(2, doc.Page, blocks, sourceModel: doc, pageNumberText: "1");
        var paragraph = box.Body.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        Assert.Equal(16, paragraph.Margin.Left, 5);
        Assert.Equal(48, paragraph.Margin.Right, 5);
    }

    [StaFact]
    public void ProjectedFragment_ReadbackRestoresLogicalEdges()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, 1);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        Assert.Equal(48, paragraph.Margin.Left, 5);
        view.CommitToModel();
        var formatting = ((ModelParagraph)view.Model.Blocks[0]).Formatting;
        Assert.True(formatting.MirrorIndents);
        Assert.Equal(12, formatting.IndentLeftPt, 5);
        Assert.Equal(36, formatting.IndentRightPt, 5);
    }

    [StaTheory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void ProjectedNegativeIndent_SurvivesTextAndOtherEdgeEdits(int page, bool changeOtherEdge)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = -18, IndentRightPt = 30,
                IndentLeftIsSet = true, IndentRightIsSet = true
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        if (page > 0)
            DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, page);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var margin = paragraph.Margin;
        Assert.Equal(0, page == 1 ? margin.Right : margin.Left, 5);
        if (changeOtherEdge)
            paragraph.Margin = new Thickness(page == 1 ? 56 : margin.Left, margin.Top,
                page != 1 ? 56 : margin.Right, margin.Bottom);
        paragraph.Inlines.Add(new System.Windows.Documents.Run(" edited"));
        view.CommitToModel();
        var edited = Assert.IsType<ModelParagraph>(Assert.Single(view.Model.Blocks));
        Assert.Equal("Body edited", edited.PlainText);
        Assert.True(edited.Formatting.MirrorIndents);
        Assert.Equal(-18, edited.Formatting.IndentLeftPt, 5);
        Assert.Equal(changeOtherEdge ? 42 : 30, edited.Formatting.IndentRightPt, 5);
        Assert.True(edited.Formatting.IndentLeftIsSet);
        Assert.True(edited.Formatting.IndentRightIsSet);
    }

    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContinuousEditor_RetainsAuthoredMirrorSettingAndLogicalEdges(bool mirrored)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new ModelParagraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = mirrored, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        view.CommitToModel();
        var formatting = ((ModelParagraph)view.Model.Blocks[0]).Formatting;
        Assert.Equal(mirrored, formatting.MirrorIndents);
        Assert.Equal(12, formatting.IndentLeftPt, 5);
        Assert.Equal(36, formatting.IndentRightPt, 5);
    }
}
