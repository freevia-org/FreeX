using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// R139: Review &gt; Show Markup &gt; Balloons content (comments, tracked-change insertions/deletions)
/// used to never reach PDF/XPS export or Print (the Avalonia shell prints via
/// <c>FreeWAvaloniaPdfExport.Save</c>, which renders this same <see cref="DocumentView.BuildPdfContent"/>
/// content document) -- nothing in it referenced <see cref="ReviewBalloonLayoutPlanner"/> or the
/// interactive <c>ReviewBalloonsPane</c> strip at all. Paired with the WPF-side
/// PrintLayoutBalloonsTests. These tests exercise the real entry point
/// (<see cref="DocumentView.BuildPdfContent"/>) with <see cref="DocumentView.ShowMarkupBalloons"/> set
/// the way the live app sets it (<c>MainWindow.ToggleReviewBalloons</c>), not a helper that supplies
/// balloon content directly.
/// </summary>
public sealed class DocumentViewPdfBalloonsTests
{
    private const string CommentMarker = "UniqueAvaloniaBalloonMarkerXYZ";

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task BuildPdfContent_TableCommentAndRevision_UseTheCellPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph(string.Concat(Enumerable.Repeat("body words ", 1800))));
            var table = Table.Create(1, 1);
            var cellParagraph = table.Rows[0].Cells[0].Paragraphs[0];
            cellParagraph.Runs.Clear();
            cellParagraph.Runs.Add(new Run("cell change")
            {
                CommentId = 0, Revision = RevisionKind.Inserted, RevisionAuthor = "RevisionAuthorXYZ"
            });
            cellParagraph.Runs.Add(Run.CommentReference(0));
            document.Blocks.Add(table);
            for (var index = 0; index < 12; index++)
                document.Blocks.Add(new Paragraph("Following paragraph"));
            document.Comments[0] = new Comment(0, CommentMarker, "Carol", "C");

            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyShowMarkupBalloons(true);
            var pages = view.BuildPdfContent().Pages;
            var commentPage = pages.Select((page, index) => (page, index)).Single(item =>
                item.page.Ops.OfType<PdfText>().Any(text => text.Text.Contains(CommentMarker))).index;
            var revisionPage = pages.Select((page, index) => (page, index)).Single(item =>
                item.page.Ops.OfType<PdfText>().Any(text => text.Text.Contains("RevisionAuthorXYZ"))).index;
            Assert.True(commentPage > 0);
            Assert.Equal(commentPage, revisionPage);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_CommentInSplitParagraph_UsesTheAnchorPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("body words ", 1800))));
            paragraph.Runs.Add(new Run("anchored text") { CommentId = 0 });
            paragraph.Runs.Add(Run.CommentReference(0));
            document.Blocks.Add(paragraph);
            for (var index = 0; index < 12; index++)
                document.Blocks.Add(new Paragraph("Following paragraph"));
            document.Comments[0] = new Comment(0, CommentMarker, "Carol", "C");

            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyShowMarkupBalloons(true);
            var pages = view.BuildPdfContent().Pages;
            var commentPages = pages.Select((page, index) => (page, index))
                .Where(item => item.page.Ops.OfType<PdfText>().Any(text => text.Text.Contains(CommentMarker)))
                .Select(item => item.index).ToArray();

            Assert.Single(commentPages);
            Assert.True(commentPages[0] > 0, "The balloon must follow the comment onto the later page.");
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_HeaderAndFooterComments_FollowEachRenderedOccurrence() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph(string.Concat(Enumerable.Repeat("body words ", 1800))));
            var header = new HeaderFooter();
            var headerParagraph = new Paragraph();
            headerParagraph.Runs.Add(new Run("HeaderAnchorUnique") { CommentId = 0 });
            headerParagraph.Runs.Add(Run.CommentReference(0));
            header.Paragraphs.Add(headerParagraph);
            document.FinalSectionHeadersFooters.Header = header;
            var footer = new HeaderFooter();
            var footerParagraph = new Paragraph();
            footerParagraph.Runs.Add(new Run("FooterAnchorUnique") { CommentId = 1 });
            footerParagraph.Runs.Add(Run.CommentReference(1));
            footer.Paragraphs.Add(footerParagraph);
            document.FinalSectionHeadersFooters.Footer = footer;
            document.Comments[0] = new Comment(0, CommentMarker, "Carol", "C");
            document.Comments[1] = new Comment(1, "FooterBalloonUnique", "Dan", "D");

            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyShowMarkupBalloons(true);
            var pages = view.BuildPdfContent().Pages;
            Assert.True(pages.Count > 1);
            foreach (var page in pages)
            {
                var text = page.Ops.OfType<PdfText>().Select(op => op.Text).ToArray();
                Assert.Contains(text, value => value.Contains("HeaderAnchorUnique"));
                Assert.Contains(text, value => value.Contains("FooterAnchorUnique"));
                Assert.Contains(text, value => value.Contains(CommentMarker));
                Assert.Contains(text, value => value.Contains("FooterBalloonUnique"));
            }
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ContinuedEndnoteComment_UsesRenderedAnchorPage() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var body = new Paragraph();
            body.Runs.Add(Run.EndnoteReference(1));
            document.Blocks.Add(body);
            var note = new Endnote(1);
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("note words ", 900))));
            paragraph.Runs.Add(new Run("NoteAnchorUnique") { CommentId = 0 });
            paragraph.Runs.Add(Run.CommentReference(0));
            paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat(" more words", 1800))));
            note.Content.Add(paragraph);
            document.Endnotes[1] = note;
            document.Comments[0] = new Comment(0, CommentMarker, "Carol", "C");

            var view = new DocumentView();
            view.LoadDocument(document);
            view.ApplyShowMarkupBalloons(true);
            var pages = view.BuildPdfContent().Pages;
            var anchorPage = pages.Select((page, index) => (page, index)).Single(item =>
                item.page.Ops.OfType<PdfText>().Any(text => text.Text.Contains("NoteAnchorUnique"))).index;
            var balloonPage = pages.Select((page, index) => (page, index)).Single(item =>
                item.page.Ops.OfType<PdfText>().Any(text => text.Text.Contains(CommentMarker))).index;
            Assert.True(anchorPage > 0 && anchorPage < pages.Count - 1);
            Assert.Equal(anchorPage, balloonPage);
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ShowMarkupBalloonsOn_WidensPageAndDrawsCommentText() =>
        Session.Dispatch(() =>
        {
            var narrowView = MakeViewWithComment();
            var narrowWidth = narrowView.BuildPdfContent().Pages[0].WidthPoints;

            var wideView = MakeViewWithComment();
            wideView.ApplyShowMarkupBalloons(true);
            var widePdf = wideView.BuildPdfContent();

            Assert.True(
                widePdf.Pages[0].WidthPoints > narrowWidth,
                "the page should widen to add the balloon strip, matching Word's own print behaviour");

            var text = widePdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text);
            Assert.Contains(text, t => t.Contains(CommentMarker));
        }, CancellationToken.None);

    [Fact]
    public Task BuildPdfContent_ShowMarkupBalloonsOff_LeavesPageWidthAndCommentTextUnaffected() =>
        Session.Dispatch(() =>
        {
            // Sibling/no-regression: with balloons off (the default -- matches every document exported
            // today), the comment text must not leak into the exported page at all, confirming the
            // balloon strip -- not some other unconditional code path -- is what puts it there.
            var view = MakeViewWithComment();

            var pdf = view.BuildPdfContent();

            var text = pdf.Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text);
            Assert.DoesNotContain(text, t => t.Contains(CommentMarker));
        }, CancellationToken.None);

    private static DocumentView MakeViewWithComment()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();

        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Body text ") { CommentId = 0 });
        paragraph.Runs.Add(Run.CommentReference(0));
        document.Blocks.Add(paragraph);
        document.Comments[0] = new Comment(0, CommentMarker, "Carol", "C");

        var view = new DocumentView();
        view.LoadDocument(document);
        return view;
    }
}
