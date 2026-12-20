using System.Linq;
using System.Windows.Documents;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Host.Tests;

public sealed class DocumentViewMirrorIndentTests
{
    [StaFact]
    public void DetachedPageProjection_AlternatesEdgesAndCommitsLogicalIndents()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("Body")
        {
            Formatting = ParagraphFormatting.Default with
            {
                MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36
            }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, 1);
        Assert.Equal(48, paragraph.Margin.Left, 5);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, 2);
        Assert.Equal(16, paragraph.Margin.Left, 5);
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, 3);
        view.CommitToModel();
        var formatting = ((FreeW.Core.Model.Paragraph)view.Model.Blocks[0]).Formatting;
        Assert.True(formatting.MirrorIndents);
        Assert.Equal(12, formatting.IndentLeftPt, 5);
        Assert.Equal(36, formatting.IndentRightPt, 5);
    }

    [StaFact]
    public void DetachedPageProjection_LeavesNonMirroredMarginsAlone()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FreeW.Core.Model.Paragraph("Body")
        {
            Formatting = ParagraphFormatting.Default with { IndentLeftPt = 12, IndentRightPt = 36 }
        });
        var view = new DocumentView();
        view.LoadModel(doc);
        var paragraph = view.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().Single();
        var margin = paragraph.Margin;
        DocumentView.ProjectMirrorIndentsForPhysicalPage(view.Document.Blocks, 1);
        Assert.Equal(margin, paragraph.Margin);
    }
}
