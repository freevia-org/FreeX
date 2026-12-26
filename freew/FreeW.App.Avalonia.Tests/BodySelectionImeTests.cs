using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class BodySelectionImeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ime_maps_selection_across_body_paragraphs(bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            foreach (var value in new[] { "alpha", "beta", "gamma" })
            {
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run(value));
                doc.Blocks.Add(paragraph);
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            if (reverse) view.SetBodySelectionForTest(2, 2, 0, 1);
            else view.SetBodySelectionForTest(0, 1, 2, 2);

            view.ImeContextForTest()!.Value.Should().Be(reverse
                ? ("alpha\nbeta\ngamma", 13, 1) : ("alpha\nbeta\ngamma", 1, 13));
            view.SetImeSelectionForTest(3, 8);
            view.ImeContextForTest()!.Value.Should().Be(("alpha\nbeta", 3, 8));
            view.InsertText("X");
            view.PlainText.Should().Be("alpXta\ngamma");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Ime_does_not_expose_text_across_a_table()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("first"));
            var last = new Paragraph();
            last.Runs.Add(new Run("last"));
            doc.Blocks.Add(first);
            doc.Blocks.Add(new Table());
            doc.Blocks.Add(last);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetBodySelectionForTest(0, 1, 2, 1);
            view.ImeContextForTest().Should().BeNull();
        });
        ran.Should().BeTrue();
    }
}
