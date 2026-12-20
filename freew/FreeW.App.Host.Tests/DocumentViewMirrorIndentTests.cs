using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using System.Linq;
using Xunit;

namespace FreeW.App.Host.Tests;

public sealed class DocumentViewMirrorIndentTests
{
    [StaFact]
    public void PageBox_UsesPhysicalOrdinalRatherThanDisplayedLabel()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Body")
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
        doc.Blocks.Add(new Paragraph("Body")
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
        var formatting = ((Paragraph)view.Model.Blocks[0]).Formatting;
        Assert.True(formatting.MirrorIndents);
        Assert.Equal(12, formatting.IndentLeftPt, 5);
        Assert.Equal(36, formatting.IndentRightPt, 5);
    }

    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContinuousEditor_RetainsAuthoredMirrorSettingAndLogicalEdges(bool mirrored)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = mirrored, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        view.CommitToModel();
        var formatting = ((Paragraph)view.Model.Blocks[0]).Formatting;
        Assert.Equal(mirrored, formatting.MirrorIndents);
        Assert.Equal(12, formatting.IndentLeftPt, 5);
        Assert.Equal(36, formatting.IndentRightPt, 5);
    }
}
