using FreeW.App.Host.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Host.Tests;

public sealed class DocumentViewMirrorIndentTests
{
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
