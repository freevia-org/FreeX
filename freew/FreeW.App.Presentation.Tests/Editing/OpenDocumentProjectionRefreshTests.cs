using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class OpenDocumentProjectionRefreshTests
{
    [Fact]
    public void RefreshOnlyCurrentViewsDoesNotPublishAuthorityOrChangeSourceIdentity()
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var authority = 0; var receipts = 0; var x = 0; var y = 0;
        open.Changed += () => authority++; first.Changed += () => x++; second.Changed += () => y++;
        using var observer = open.ObserveCommittedTransitions(_ => receipts++, _ => { });
        var before = open.GetCommittedState(); open.RefreshAttachedViews();
        x.Should().Be(1); y.Should().Be(1); authority.Should().Be(0); receipts.Should().Be(0);
        open.GetCommittedState().Should().Be(before); first.Commands.CanUndo.Should().BeFalse();
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("SOURCE");
    }

    [Fact]
    public void RefreshSnapshotSkipsRetiredAndNewlyAttachedMembers()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var first = new DocumentEditingSession(); var retired = new DocumentEditingSession(); var last = new DocumentEditingSession();
        var late = new DocumentEditingSession(); using var a = open.AttachBodyView(first);
        using var b = open.AttachBodyView(retired); using var c = open.AttachBodyView(last);
        DocumentEditingViewLease? lateLease = null; var firstCalls = 0; var retiredCalls = 0; var lastCalls = 0; var lateCalls = 0;
        first.Changed += () => { if (++firstCalls == 1) { b.Dispose(); lateLease = open.AttachBodyView(late); } };
        retired.Changed += () => retiredCalls++; last.Changed += () => lastCalls++; late.Changed += () => lateCalls++;
        try
        {
            open.RefreshAttachedViews(); firstCalls.Should().Be(1); retiredCalls.Should().Be(0); lastCalls.Should().Be(1); lateCalls.Should().Be(0);
            open.RefreshAttachedViews(); firstCalls.Should().Be(2); retiredCalls.Should().Be(0); lastCalls.Should().Be(2); lateCalls.Should().Be(1);
        }
        finally { lateLease?.Dispose(); }
    }

    [Fact]
    public void BindingReplacementDuringRefreshSkipsTheOriginalLease()
    {
        using var open = new OpenDocumentEditingSession(Document()); using var other = new OpenDocumentEditingSession(Document());
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); var last = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second); using var c = open.AttachBodyView(last);
        DocumentEditingViewLease? rebound = null; var secondCalls = 0; var lastCalls = 0;
        first.Changed += () => { second.LoadDocument(other.Document); rebound = other.AttachBodyView(second); };
        second.Changed += () => secondCalls++; last.Changed += () => lastCalls++;
        try
        {
            open.RefreshAttachedViews(); secondCalls.Should().Be(0); lastCalls.Should().Be(1);
            second.Document.Should().BeSameAs(other.Document); b.IsCurrent.Should().BeFalse();
            open.AttachedViewCount.Should().Be(2); other.AttachedViewCount.Should().Be(1);
        }
        finally { rebound?.Dispose(); }
    }

    [Fact]
    public void OwnerDisposalDuringRefreshSkipsRemainingMembers()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second); var x = 0; var y = 0;
        first.Changed += () => { x++; open.Dispose(); }; second.Changed += () => y++;
        open.RefreshAttachedViews(); x.Should().Be(1); y.Should().Be(0); open.AttachedViewCount.Should().Be(0);
    }

    [Fact]
    public void SingleObserverFailureIsRethrownAfterRemainingCurrentPeers()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var failure = new InvalidOperationException("first-refresh"); var calls = 0;
        first.Changed += () => throw failure; second.Changed += () => calls++;
        Action refresh = open.RefreshAttachedViews; refresh.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        calls.Should().Be(1);
    }

    [Fact]
    public void MultipleObserverFailuresAreAggregatedInOrderAfterRemainingPeers()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); var last = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second); using var c = open.AttachBodyView(last);
        var one = new InvalidOperationException("first-refresh"); var two = new ArgumentException("second-refresh"); var calls = 0;
        first.Changed += () => throw one; second.Changed += () => throw two; last.Changed += () => calls++;
        Action refresh = open.RefreshAttachedViews; var error = refresh.Should().Throw<AggregateException>().Which;
        error.InnerExceptions.Should().Equal(one, two); calls.Should().Be(1);
    }

    [Fact]
    public void DisposedOwnerRejectsRefreshBeforeAnyCallback()
    {
        using var open = new OpenDocumentEditingSession(Document()); var view = new DocumentEditingSession();
        using var lease = open.AttachBodyView(view); var calls = 0; view.Changed += () => calls++;
        open.Dispose(); Action refresh = open.RefreshAttachedViews; refresh.Should().Throw<ObjectDisposedException>(); calls.Should().Be(0);
    }

    private static TextDocument Document()
    {
        var document = new TextDocument(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("SOURCE")); return document;
    }
}
