using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewDocumentEdgeTests
{
    [Theory]
    [InlineData(false, "Xta")]
    [InlineData(true, "AlX")]
    public async Task Extending_to_document_edge_preserves_the_original_anchor(bool toEnd, string expected)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Alpha"));
            doc.Blocks.Add(new Paragraph("Beta"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            if (toEnd) view.SetBodySelectionForTest(0, 2, 0, 2);
            else view.SetBodySelectionForTest(1, 2, 1, 2);
            Assert.True(view.MoveCaretToDocumentEdge(toEnd, extendSelection: true));
            view.InsertText("X");
            Assert.Equal(expected, Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
        });
        Assert.True(ran);
    }
}
