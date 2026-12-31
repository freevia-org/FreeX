using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CaptionProtectionTests
{
    private static DocumentView View()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return view;
    }

    [Theory]
    [InlineData(ProtectionMode.ReadOnly)]
    [InlineData(ProtectionMode.CommentsOnly)]
    [InlineData(ProtectionMode.FillingForms)]
    public async Task ProtectedCaptionDoesNotChangeDocumentStylesOrHistory(ProtectionMode mode)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = View();
            view.SetProtection(mode);
            var styles = view.Document.Styles.OrderBy(pair => pair.Key).ToArray();
            var blocks = view.Document.Blocks.ToArray();
            var canUndo = view.CanUndo;
            var canRedo = view.CanRedo;

            view.InsertCaption(CaptionLabel.Figure, "Diagram");
            view.InsertCaption("Custom", "Diagram");

            Assert.Equal(blocks, view.Document.Blocks.ToArray());
            Assert.Equal(styles, view.Document.Styles.OrderBy(pair => pair.Key).ToArray());
            Assert.Equal("Body", view.PlainText);
            Assert.Equal(canUndo, view.CanUndo);
            Assert.Equal(canRedo, view.CanRedo);
            view.SetProtection(ProtectionMode.None);
            Assert.False(view.CanUndo);
            Assert.False(view.CanRedo);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FinalDocumentRejectsCaptionUntilUnlocked()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var view = View();
            view.SetMarkedAsFinal(true);
            var styles = view.Document.Styles.OrderBy(pair => pair.Key).ToArray();
            view.InsertCaption(CaptionLabel.Figure, "Diagram");
            Assert.Single(view.Document.Blocks);
            Assert.Equal(styles, view.Document.Styles.OrderBy(pair => pair.Key).ToArray());
            view.SetMarkedAsFinal(false);
            Assert.False(view.CanUndo);
            view.InsertCaption(CaptionLabel.Figure, "Diagram");
            Assert.Equal("Figure 1: Diagram", view.Document.Blocks.OfType<Paragraph>()
                .Single(Captions.IsCaptionParagraph).PlainText);
            view.Undo();
            Assert.Single(view.Document.Blocks);
            view.Redo();
            Assert.Equal("Figure 1: Diagram", view.Document.Blocks.OfType<Paragraph>()
                .Single(Captions.IsCaptionParagraph).PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptionFromHeaderOrFooterLeavesBothStoriesUnchanged(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Body"));
            var story = new HeaderFooter();
            story.Paragraphs.Add(new Paragraph("Story"));
            if (footer) document.FinalSectionHeadersFooters.Footer = story;
            else document.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 0);

            var styles = view.Document.Styles.OrderBy(pair => pair.Key).ToArray();
            view.InsertCaption(CaptionLabel.Figure, "Diagram");
            Assert.Equal("Body", view.PlainText);
            Assert.Equal("Story", story.Paragraphs.Single().PlainText);
            Assert.Equal(styles, view.Document.Styles.OrderBy(pair => pair.Key).ToArray());
            Assert.False(view.CanUndo);
        });
        Assert.True(ran);
    }
}
