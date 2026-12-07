using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentRendererLifetimeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("body")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("cell")]
    [InlineData("nested-cell")]
    public Task RetiredOriginCollectsWhileOpenAuthorityAcceptedHistoryAndPeerRemain(string story) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY_TOKEN"));
            var source = new Paragraph("EDIT_TOKEN");
            if (story == "body") document.Blocks[0] = source;
            else if (story is "cell" or "nested-cell")
            {
                var table = Table.Create(1, 1);
                var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(source);
                if (story == "nested-cell")
                {
                    var outer = Table.Create(1, 1); var parent = outer.Rows[0].Cells[0];
                    parent.Paragraphs.Clear(); parent.Paragraphs.Add(new Paragraph("AFTER_CHILD"));
                    parent.NestedTables.Add(table); parent.NestedTableParagraphOffsets.Add(0);
                    document.Blocks[0] = outer;
                }
                else document.Blocks[0] = table;
            }
            else if (story == "footnote") document.Footnotes[7] = new Footnote(7) { Content = { source } };
            else document.Endnotes[7] = new Endnote(7) { Content = { source } };
            using var open = new OpenDocumentEditingSession(document);
            using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
            var retired = AcceptEditAndRetireOrigin(open, source, story);
            source.PlainText.Should().Be("ACCEPTED");
            peer.Undo(); source.PlainText.Should().Be("EDIT_TOKEN");
            peer.Redo(); source.PlainText.Should().Be("ACCEPTED");
            Collect(retired);
            retired.IsAlive.Should().BeFalse("an accepted model command must not keep its retired native renderer alive");
            open.AttachedViewCount.Should().Be(1);
            peer.Undo(); source.PlainText.Should().Be("EDIT_TOKEN");
            GC.KeepAlive(open); GC.KeepAlive(peer);
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RemovedVisibleOriginCollectsWhileItsWindowPeerAndHistoryRemain(bool cell) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            var source = new Paragraph("EDIT_TOKEN");
            if (cell)
            {
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
                table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks.Add(table);
            }
            else document.Blocks.Add(source);
            using var open = new OpenDocumentEditingSession(document);
            using var peer = new DocumentView(); peer.AttachDocument(open);
            var panel = new StackPanel(); panel.Children.Add(peer);
            var window = new Window { Width = 900, Height = 800, Content = panel };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                var retired = AcceptVisibleAndRetire(open, panel, peer, out var retirementFacts);
                source.PlainText.Should().Be("ACCEPTED");
                peer.Undo(); source.PlainText.Should().Be("EDIT_TOKEN");
                peer.Redo(); source.PlainText.Should().Be("ACCEPTED");
                var beforeCollection = open.GetCommittedState();
                var beforeText = source.PlainText;
                // Removal/Undo/Redo enqueue compositor serialization. Complete the normal owned
                // window frame before testing retirement; keep its peer and accepted history alive.
                SettleShownWindow(window);
                source.PlainText.Should().Be(beforeText); open.GetCommittedState().Should().Be(beforeCollection);
                peer.CanUndo.Should().BeTrue(); window.IsVisible.Should().BeTrue();
                Collect(retired);
                var aliveImmediatelyAfterCollection = retired.IsAlive;
                var diagnostic = aliveImmediatelyAfterCollection
                    ? RendererRetentionPath.Describe(retired.Target, ("open", open), ("peer", peer), ("window", window), ("panel", panel))
                    : "collected";
                var pending = RendererRetentionPath.QueueFacts(window);
                output.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    cell, aliveImmediatelyAfterCollection, diagnostic, retirementFacts,
                    lifecycleBoundary = "normal dispatcher/layout/captured render frame settled",
                    windowVisible = window.IsVisible, peerFocused = peer.IsFocused,
                    peerMeasureValid = peer.IsMeasureValid, peerArrangeValid = peer.IsArrangeValid,
                    onDispatcherThread = Dispatcher.UIThread.CheckAccess(), pending,
                    attachedViews = open.AttachedViewCount, visiblePanelChildren = panel.Children.Count
                }));
                source.PlainText.Should().Be(beforeText); open.GetCommittedState().Should().Be(beforeCollection);
                peer.CanUndo.Should().BeTrue();
                aliveImmediatelyAfterCollection.Should().BeFalse("the removed renderer must release after accepted history; {0}", diagnostic);
                open.AttachedViewCount.Should().Be(1);
                GC.KeepAlive(window); GC.KeepAlive(peer); GC.KeepAlive(open);
            }
            finally { panel.Children.Clear(); window.Close(); Dispatcher.UIThread.RunJobs(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RetiredUneditedRendererCollectsWithoutClearingItsPeersAuthority(bool cell) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
            if (cell) document.Blocks.Add(Table.Create(1, 1)); else document.Blocks.Add(new Paragraph("SOURCE"));
            using var open = new OpenDocumentEditingSession(document);
            using var peer = new DocumentView(); peer.AttachDocument(open); var before = open.GetCommittedState().Identity;
            var retired = AttachAndRetireWithoutAnEdit(open);
            Collect(retired); retired.IsAlive.Should().BeFalse(); open.AttachedViewCount.Should().Be(1);
            peer.CanUndo.Should().BeFalse(); open.GetCommittedState().Identity.Should().Be(before);
            GC.KeepAlive(peer); GC.KeepAlive(open);
        }, CancellationToken.None);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AttachAndRetireWithoutAnEdit(OpenDocumentEditingSession open)
    {
        var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        var reference = new WeakReference(origin); origin.Dispose(); return reference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcceptVisibleAndRetire(OpenDocumentEditingSession open, Panel panel, DocumentView peer, out string retirementFacts)
    {
        var origin = new DocumentView(); origin.AttachDocument(open); panel.Children.Add(origin);
        Dispatcher.UIThread.RunJobs(); Layout(origin);
        origin.Focus().Should().BeTrue(); origin.IsFocused.Should().BeTrue();
        origin.FindNext("EDIT_TOKEN").Should().BeTrue(); origin.InsertText("ACCEPTED");
        panel.Children.Remove(origin); peer.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
        origin.IsFocused.Should().BeFalse();
        var reference = new WeakReference(origin); origin.Dispose();
        retirementFacts = System.Text.Json.JsonSerializer.Serialize(new
        {
            focused = origin.IsFocused, hasTopLevel = TopLevel.GetTopLevel(origin) is not null,
            attachedViews = open.AttachedViewCount, sourceBindingRevoked = origin.IsEditingLocked
        });
        return reference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcceptEditAndRetireOrigin(OpenDocumentEditingSession open, Paragraph source, string story)
    {
        var origin = new DocumentView();
        if (story is "body" or "cell" or "nested-cell") origin.AttachDocument(open);
        else origin.AttachNoteDocument(new TextDocument(), open, 7, story == "footnote", "1");
        Layout(origin);
        origin.FindNext("EDIT_TOKEN").Should().BeTrue();
        origin.InsertText("ACCEPTED");
        source.PlainText.Should().Be("ACCEPTED");
        origin.CanUndo.Should().BeTrue();
        var reference = new WeakReference(origin);
        origin.Dispose();
        return reference;
    }

    private static void SettleShownWindow(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using (var frame = window.CaptureRenderedFrame()) frame.Should().NotBeNull("the shown real-Skia peer must complete its normal compositor frame");
        Dispatcher.UIThread.RunJobs();
    }

    private static void Layout(DocumentView view)
    {
        view.Measure(new Size(816, 1200));
        view.Arrange(new Rect(0, 0, 816, 1200));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    {
        for (var attempt = 0; attempt < 8 && reference.IsAlive; attempt++)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }
    }
}
