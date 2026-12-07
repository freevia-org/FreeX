using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Ribbon;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class MailMergeDocumentPresentationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string Recipients = "Name,City\nAlpha,North\nBeta,South";

    [Fact]
    public Task PreviewNavigationAndFindReturnToCanonicalHistoryAfterPeerEdits() => Run(() =>
    {
        var source = Template();
        using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open);
        var engine = new MailMergeEngine(view, Callbacks());
        var previews = new List<TextDocument>();
        engine.ConfigureDocumentPresentation(document =>
        {
            previews.Add(document);
            if (ReferenceEquals(document, source)) view.AttachDocument(open);
            else view.LoadDocument(document);
        }, _ => throw new InvalidOperationException("Preview must not generate output."));
        engine.LoadRecipientsCsv(Recipients);
        var identity = open.GetCommittedState().Identity;

        engine.TogglePreview();
        Text(view.Document).Should().Contain("Alpha").And.NotContain("«Name»");
        engine.Session.Template.Should().BeSameAs(source);
        open.GetCommittedState().Identity.Should().Be(identity);
        peer.InsertText("Peer ");
        var accepted = Text(source);
        var editedIdentity = open.GetCommittedState().Identity;
        editedIdentity.Should().NotBe(identity);
        engine.NextRecord();
        Text(view.Document).Should().Contain("Peer ").And.Contain("Beta");
        engine.FindRecipient("Alpha").Success.Should().BeTrue();
        Text(view.Document).Should().Contain("Alpha");
        engine.TogglePreview();

        previews.Count.Should().Be(4);
        previews[^1].Should().BeSameAs(source);
        view.Document.Should().BeSameAs(source); view.SharesHistoryAuthority(peer).Should().BeTrue();
        Text(source).Should().Be(accepted);
        open.GetCommittedState().Identity.Should().Be(editedIdentity);
        view.Undo(); Text(source).Should().NotContain("Peer ");
        peer.Redo(); Text(source).Should().Be(accepted);
    });

    [Theory]
    [InlineData("clear")]
    [InlineData("recipients")]
    [InlineData("mode")]
    public Task SessionTransitionsReturnTemplateThroughThePreviewHost(string transition) => Run(() =>
    {
        var source = Template(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        var engine = new MailMergeEngine(view, Callbacks());
        var presented = new List<TextDocument>();
        engine.ConfigureDocumentPresentation(document =>
        {
            presented.Add(document);
            if (ReferenceEquals(document, source)) view.AttachDocument(open); else view.LoadDocument(document);
        }, _ => throw new InvalidOperationException());
        engine.LoadRecipientsCsv(Recipients); engine.TogglePreview();
        var before = open.GetCommittedState();

        switch (transition)
        {
            case "clear": engine.ClearMergeSession(); break;
            case "recipients": engine.LoadRecipientsCsv(Recipients); break;
            case "mode": engine.StartMailMergeDirectory(); break;
        }

        presented.Should().HaveCount(2); presented[^1].Should().BeSameAs(source);
        view.Document.Should().BeSameAs(source); engine.Session.IsPreviewing.Should().BeFalse();
        open.GetCommittedState().Should().Be(before);
        Text(source).Should().Contain("«Name»");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GeneratedOutputIsIndependentAndTheTemplateRemainsAttached(bool preview) => Run(() =>
    {
        var source = Template(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        var engine = new MailMergeEngine(view, Callbacks());
        var generated = new List<TextDocument>();
        engine.ConfigureDocumentPresentation(document =>
        {
            if (ReferenceEquals(document, source)) view.AttachDocument(open); else view.LoadDocument(document);
        }, generated.Add);
        engine.LoadRecipientsCsv(Recipients);
        view.InsertText("Edited "); var accepted = Text(source); var before = open.GetCommittedState();
        if (preview) engine.TogglePreview();

        var output = engine.FinishMerge();

        output.Should().NotBeNull(); generated.Should().ContainSingle().Which.Should().BeSameAs(output);
        output.Should().NotBeSameAs(source);
        Text(output!).Should().Contain("Alpha").And.Contain("Beta").And.NotContain("«Name»");
        view.Document.Should().BeSameAs(source); Text(source).Should().Be(accepted);
        open.GetCommittedState().Should().Be(before); engine.Session.IsPreviewing.Should().BeFalse();
        view.Undo(); Text(source).Should().NotContain("Edited ");
        Text(output!).Should().Contain("Edited ");
    });

    [Fact]
    public Task RefusedOutputPresentationDoesNotEndPreviewOrReplaceTheSource() => Run(() =>
    {
        var source = Template(); using var view = new DocumentView(); view.LoadDocument(source);
        var engine = new MailMergeEngine(view, Callbacks());
        engine.ConfigureDocumentPresentation(view.LoadDocument, _ => throw new InvalidOperationException("host refused"));
        engine.LoadRecipientsCsv(Recipients); engine.TogglePreview(); var visible = view.Document;

        Action finish = () => engine.FinishMerge();
        finish.Should().Throw<InvalidOperationException>().WithMessage("host refused");

        engine.Session.IsPreviewing.Should().BeTrue(); engine.Session.Template.Should().BeSameAs(source);
        view.Document.Should().BeSameAs(visible); Text(source).Should().Contain("«Name»");
    });

    [Fact]
    public Task UnconfiguredEditorHostRetainsItsExistingFinishBehavior() => Run(() =>
    {
        var source = Template(); using var view = new DocumentView(); view.LoadDocument(source);
        var engine = new MailMergeEngine(view, Callbacks());
        engine.LoadRecipientsCsv(Recipients); engine.TogglePreview();

        var output = engine.FinishMerge();

        output.Should().NotBeNull(); view.Document.Should().BeSameAs(output);
        engine.Session.IsPreviewing.Should().BeFalse(); Text(source).Should().Contain("«Name»");
    });

    private static TextDocument Template()
    {
        var source = TextDocument.CreateEmpty(); source.Blocks.Clear();
        source.Blocks.Add(new Paragraph($"Dear {MailMerge.FieldOpen}Name{MailMerge.FieldClose}"));
        return source;
    }
    private static string Text(TextDocument document) =>
        string.Join("\n", document.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText));
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static FreeWRibbonHostExecutionPorts Callbacks() => new(
        Open: () => { }, Save: () => { }, Cut: () => { }, Copy: () => { }, Paste: () => { },
        Backstage: () => { }, NewDocument: () => { }, ToggleNavigationPane: () => { },
        ToggleReviewingPane: () => { }, ToggleRevealFormatting: () => { }, OpenFindReplaceDialog: () => { },
        SetPrintLayout: () => { }, SetWebLayout: () => { }, SetDraftView: () => { },
        OpenFontDialog: () => { }, OpenParagraphDialog: () => { }, OpenPageSetupDialog: () => { },
        ToggleOrientation: () => { }, ApplyMarginPreset: _ => { }, ApplyPaperSize: _ => { },
        OpenWordCountDialog: () => { }, InsertPicture: () => { }, ApplyZoom: (_, _) => { });
}
