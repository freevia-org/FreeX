using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentPreviewIsolationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("Large")]
    [InlineData("Small")]
    public Task HoverDoesNotChangeTheCanonicalParagraphOrCommittedIdentity(string style) => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        var before = open.GetCommittedState();

        view.PreviewParagraphStyle(style);

        Paragraph(source).StyleId.Should().Be("Base");
        open.GetCommittedState().Should().Be(before); view.CanUndo.Should().BeFalse();
        view.CancelParagraphStylePreview(); Paragraph(source).StyleId.Should().Be("Base");
    });

    [Fact]
    public Task UnboundLegacyPreviewStillReachesTheRequestedStyle() => Run(() =>
    {
        var source = Document(); using var view = new DocumentView(); view.LoadDocument(source);
        view.PreviewParagraphStyle("Large");
        Paragraph(source).StyleId.Should().Be("Large");
        view.CancelParagraphStylePreview(); Paragraph(source).StyleId.Should().Be("Base");
    });

    [Fact]
    public Task CancelCannotOverwriteAStyleAcceptedInAnotherView() => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open);
        view.PreviewParagraphStyle("Large");
        peer.ApplyNamedStyle("Small"); Paragraph(source).StyleId.Should().Be("Small");
        var accepted = open.GetCommittedState();

        view.CancelParagraphStylePreview();

        Paragraph(source).StyleId.Should().Be("Small"); open.GetCommittedState().Should().Be(accepted);
        peer.Undo(); Paragraph(source).StyleId.Should().Be("Base");
        peer.Redo(); Paragraph(source).StyleId.Should().Be("Small");
    });

    [Fact]
    public Task SerializationDuringHoverContainsTheCanonicalStyle() => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        view.PreviewParagraphStyle("Large");

        var persisted = DocxSnapshotCodec.Clone(source);

        Paragraph(persisted).StyleId.Should().Be("Base");
        Paragraph(source).StyleId.Should().Be("Base"); view.CancelParagraphStylePreview();
    });

    [Fact]
    public Task DisposingTheHoveredViewLeavesTheCanonicalSourceUnchanged() => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        var view = new DocumentView(); view.AttachDocument(open); var before = open.GetCommittedState();
        try { view.PreviewParagraphStyle("Large"); }
        finally { view.Dispose(); }

        Paragraph(source).StyleId.Should().Be("Base"); open.GetCommittedState().Should().Be(before);
    });

    [Fact]
    public Task RebindingAHoveredViewCannotRestoreAnOldStyleOverAPeerEdit() => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); using var peer = new DocumentView();
        view.AttachDocument(open); peer.AttachDocument(open);
        view.PreviewParagraphStyle("Large"); peer.ApplyNamedStyle("Small");
        Paragraph(source).StyleId.Should().Be("Small"); var accepted = open.GetCommittedState();

        var replacement = Document(); view.LoadDocument(replacement);

        view.Document.Should().BeSameAs(replacement);
        Paragraph(source).StyleId.Should().Be("Small"); open.GetCommittedState().Should().Be(accepted);
        peer.Undo(); Paragraph(source).StyleId.Should().Be("Base");
    });

    [Fact]
    public Task CommitCreatesOneRealHistoryEntryAndRestoresThePreHoverStateOnUndo() => Run(() =>
    {
        var source = Document(); using var open = new OpenDocumentEditingSession(source);
        using var view = new DocumentView(); view.AttachDocument(open);
        var transitions = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        view.PreviewParagraphStyle("Large");
        Paragraph(source).StyleId.Should().Be("Base"); transitions.Should().BeEmpty();

        view.CommitParagraphStylePreview("Large");

        Paragraph(source).StyleId.Should().Be("Large"); transitions.Should().ContainSingle();
        view.Undo(); Paragraph(source).StyleId.Should().Be("Base");
        view.Redo(); Paragraph(source).StyleId.Should().Be("Large");
    });

    private static TextDocument Document()
    {
        var source = TextDocument.CreateEmpty(); source.Blocks.Clear();
        source.Blocks.Add(new Paragraph("Preview source") { StyleId = "Base" });
        foreach (var (id, size) in new[] { ("Base", 12.0), ("Large", 28.0), ("Small", 8.0) })
            source.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Paragraph,
                Run = RunFormatting.Default with { FontSizePt = size } };
        return source;
    }
    private static Paragraph Paragraph(TextDocument source) => (Paragraph)source.Blocks[0];
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
