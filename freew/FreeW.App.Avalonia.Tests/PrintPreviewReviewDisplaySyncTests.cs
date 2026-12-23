using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

/// <summary>
/// shared-print-preview F1: <see cref="PrintPreviewDialog"/> constructs its own preview
/// <see cref="DocumentView"/> that, before this fix, always defaulted to
/// <see cref="ReviewDisplayState.Default"/> (All Markup) regardless of what Review &gt; Display for
/// Review the live editor actually has selected. Since the Display-for-Review policy gates which
/// revision text is included in layout/line-breaking (and, identically, in
/// <see cref="DocumentView.BuildPdfContent"/> -- the same builder ExportPdfAsync/PrintAsync use against
/// the live editor), a preview that ignores the live editor's setting can show content and a page count
/// that disagree with what Create PDF / Print actually produce.
/// </summary>
public sealed class PrintPreviewReviewDisplaySyncTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task PrintPreview_UsesTheActiveFileNameForLiveFields() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs.Add(Run.FileNameField("old.docx"));
            var dialog = new PrintPreviewDialog(document, "current.docx", currentFileName: "/docs/current.docx");
            dialog.Show();
            dialog.UpdateLayout();
            var preview = FindPreviewDocumentView(dialog);
            Assert.Equal("/docs/current.docx", preview.CurrentFileName);
            Assert.Contains("/docs/current.docx", string.Concat(
                preview.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text)));
            dialog.Close();
        }, CancellationToken.None);

    [Fact]
    public async Task PrintProjection_PreservesTheActiveFileName()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            var paragraph = Assert.IsType<Paragraph>(document.Blocks[0]);
            paragraph.Runs.Add(Run.FileNameField("old.docx"));
            var editor = new DocumentView { CurrentFileName = "/docs/current.docx" };
            editor.LoadDocument(document);
            var print = editor.CreatePrintView(document);
            Assert.Equal(editor.CurrentFileName, print.CurrentFileName);
            Assert.Contains("/docs/current.docx", string.Concat(
                print.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().Select(op => op.Text)));
        });
        Assert.True(ran);
    }

    private static TextDocument DocWithTrackedDeletion()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Plain "));
        paragraph.Runs.Add(new Run("DELETED", RunFormatting.Default)
        {
            Revision = RevisionKind.Deleted,
            RevisionAuthor = "Alice",
        });
        document.Blocks.Add(paragraph);
        return document;
    }

    private static DocumentView FindPreviewDocumentView(Control root)
    {
        if (root is DocumentView typedRoot
            && AutomationProperties.GetAutomationId(typedRoot) == "PrintPreviewDocumentView")
            return typedRoot;

        return root.GetLogicalDescendants()
            .OfType<DocumentView>()
            .First(control => AutomationProperties.GetAutomationId(control) == "PrintPreviewDocumentView");
    }

    [Fact]
    public Task PrintPreviewDialog_NavigatesRenderedPagesAndKeepsZoomWithinBounds() =>
        Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Add(new Paragraph("Second page")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var dialog = new PrintPreviewDialog(document, "Test.docx");
            dialog.Show();
            dialog.UpdateLayout();
            var preview = FindPreviewDocumentView(dialog);
            preview.PageCount.Should().BeGreaterThan(1);
            var secondTop = preview.PreviewPageTopDip(1);
            preview.PreviewPageAtDip(secondTop - 0.1).Should().Be(0);
            preview.PreviewPageAtDip(secondTop).Should().Be(1);
            dialog.GoToPage(1);
            dialog.CurrentPageIndex.Should().Be(1);
            dialog.SetFitMode(PreviewFitMode.Page);
            dialog.ZoomScale.Should().BeInRange(0.05, ZoomLevels.Max);
            dialog.SetFitMode(PreviewFitMode.Width);
            dialog.ZoomScale.Should().BeInRange(0.05, ZoomLevels.Max);
            dialog.SetZoom(10);
            dialog.ZoomScale.Should().Be(ZoomLevels.Max);
            dialog.SetZoom(0);
            dialog.ZoomScale.Should().Be(0.05);
            dialog.GoToPage(-1);
            dialog.CurrentPageIndex.Should().Be(0);
            dialog.Close();
        }, CancellationToken.None);

    [Theory]
    [InlineData(true, 596, 472, 1000, 800, 0.5)]
    [InlineData(false, 596, 472, 1000, 800, 0.5)]
    [InlineData(true, 1120, 467.2, 800, 1000, 0.4)]
    [InlineData(false, 3120, 2000, 1000, 800, 2)]
    public void PrintPreviewFit_UsesPaperAndViewportDimensions(
        bool fitPage, double viewportWidth, double viewportHeight, double width, double height, double expected)
    {
        PrintPreviewDialog.ResolveFitScale(fitPage ? PreviewFitMode.Page : PreviewFitMode.Width,
                width, height, new Size(viewportWidth, viewportHeight))
            .Should().BeApproximately(expected, 0.0001);
    }

    // ── The defect: preview must honour the live editor's No Markup setting, not All Markup ────

    [Fact]
    public Task PrintPreviewDialog_LiveEditorInNoMarkup_HidesDeletedTextInPreview() =>
        Session.Dispatch(() =>
        {
            var liveEditorReviewState =
                ReviewDisplayState.Default.WithDisplayMode(ReviewDisplayMode.NoMarkup);

            var dialog = new PrintPreviewDialog(
                DocWithTrackedDeletion(),
                "Test.docx",
                reviewDisplayState: liveEditorReviewState);

            var preview = FindPreviewDocumentView(dialog);
            var texts = preview.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(op => op.Text)
                .ToArray();

            // The live editor is in No Markup (deleted text hidden from layout entirely, per
            // ReviewDisplayPolicy.RevisionDecision). ExportPdfAsync/PrintAsync render off that same live
            // editor instance, so the preview must agree instead of quietly showing All Markup content
            // and a page count computed from it.
            string.Concat(texts).Should().NotContain("DELETED");
            string.Concat(texts).Should().Contain("Plain");
        }, CancellationToken.None);

    // ── Sibling/no-regression: with no live state supplied, the previous All Markup default holds ──

    [Fact]
    public Task PrintPreviewDialog_NoReviewStateSupplied_KeepsAllMarkupDefault() =>
        Session.Dispatch(() =>
        {
            var dialog = new PrintPreviewDialog(DocWithTrackedDeletion(), "Test.docx");

            var preview = FindPreviewDocumentView(dialog);
            var texts = preview.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(op => op.Text)
                .ToArray();

            // Existing call sites (and existing tests) that construct PrintPreviewDialog without the new
            // optional parameter must keep behaving exactly as before: All Markup, deleted text visible.
            string.Concat(texts).Should().Contain("DELETED");
            string.Concat(texts).Should().Contain("Plain");
        }, CancellationToken.None);

    // ── r198: Balloons is a fourth Show Markup toggle the block above missed ───────────────────
    // It lives on DocumentView rather than in ReviewDisplayState, so the preview stayed at its
    // default false however the live editor was set -- while ExportPdfAsync/PrintAsync, which render
    // from the live editor, drew the right-margin strip. The WPF host has this right already
    // (PrintPreviewWindow.ResolvePrintBalloonSources reads editor.ShowMarkupBalloons); only the
    // Avalonia preview, which renders a snapshot, had nowhere to read it from.

    [Fact]
    public Task PrintPreviewDialog_LiveEditorShowingBalloons_DrawsTheBalloonStripInThePreview() =>
        Session.Dispatch(() =>
        {
            var dialog = new PrintPreviewDialog(
                DocWithTrackedDeletion(),
                "Test.docx",
                reviewDisplayState: ReviewDisplayState.Default,
                showMarkupBalloons: true);

            var preview = FindPreviewDocumentView(dialog);
            var text = string.Concat(preview.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(op => op.Text));

            // The balloon carries its author and a "Deleted" kind label; neither appears in the body.
            text.Should().Contain("Alice",
                "the preview must show the same markup strip Print and Create PDF render");
        }, CancellationToken.None);

    [Fact]
    public Task PrintPreviewDialog_LiveEditorWithBalloonsOff_DrawsNoBalloonStrip() =>
        Session.Dispatch(() =>
        {
            // The control, and the behaviour every existing call site keeps by default.
            var dialog = new PrintPreviewDialog(
                DocWithTrackedDeletion(),
                "Test.docx",
                reviewDisplayState: ReviewDisplayState.Default,
                showMarkupBalloons: false);

            var preview = FindPreviewDocumentView(dialog);
            var text = string.Concat(preview.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(op => op.Text));

            text.Should().NotContain("Alice");
            text.Should().Contain("DELETED", "the body still renders under All Markup");
        }, CancellationToken.None);

    // ── Sibling: an editor already in All Markup must still show deleted text (no accidental flip) ──

    [Fact]
    public Task PrintPreviewDialog_LiveEditorInAllMarkup_StillShowsDeletedText() =>
        Session.Dispatch(() =>
        {
            var liveEditorReviewState =
                ReviewDisplayState.Default.WithDisplayMode(ReviewDisplayMode.AllMarkup);

            var dialog = new PrintPreviewDialog(
                DocWithTrackedDeletion(),
                "Test.docx",
                reviewDisplayState: liveEditorReviewState);

            var preview = FindPreviewDocumentView(dialog);
            var texts = preview.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfText>()
                .Select(op => op.Text)
                .ToArray();

            string.Concat(texts).Should().Contain("DELETED");
            string.Concat(texts).Should().Contain("Plain");
        }, CancellationToken.None);
}
