using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNoteReviewVisibilityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NoteTextFollowsReviewMode(bool endnote, bool longNote)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph("Body");
            body.Runs.Add(endnote ? Run.EndnoteReference(1) : Run.FootnoteReference(1));
            document.Blocks.Add(body);

            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(longNote ? string.Concat(Enumerable.Repeat("filler ", 600)) : "Before "));
            paragraph.Runs.Add(new Run("DELETEDTOKEN") { Revision = RevisionKind.Deleted });
            paragraph.Runs.Add(new Run(" "));
            paragraph.Runs.Add(new Run("INSERTEDTOKEN") { Revision = RevisionKind.Inserted });
            if (endnote)
            {
                document.Endnotes[1] = new Endnote(1, "");
                document.Endnotes[1].Content.Clear();
                document.Endnotes[1].Content.Add(paragraph);
            }
            else
            {
                document.Footnotes[1] = new Footnote(1, "");
                document.Footnotes[1].Content.Clear();
                document.Footnotes[1].Content.Add(paragraph);
            }

            var view = new DocumentView();
            view.LoadDocument(document);
            foreach (var mode in new[] { ReviewDisplayMode.AllMarkup, ReviewDisplayMode.NoMarkup, ReviewDisplayMode.Original })
            {
                view.ApplyDisplayForReview(mode);
                view.Measure(new Size(816, 4000));
                var text = string.Concat(view.NoteRenderItems.Select(item => item.Text));
                text.Contains("DELETEDTOKEN", StringComparison.Ordinal).Should()
                    .Be(mode != ReviewDisplayMode.NoMarkup);
                text.Contains("INSERTEDTOKEN", StringComparison.Ordinal).Should()
                    .Be(mode != ReviewDisplayMode.Original);
            }
        });
        Assert.True(ran);
    }
}
