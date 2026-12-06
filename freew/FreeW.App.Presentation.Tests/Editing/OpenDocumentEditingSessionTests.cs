using System.Runtime.CompilerServices;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class OpenDocumentEditingSessionTests
{
    [Fact]
    public void BodyViewsShareOneCanonicalDocumentHistoryAndAcceptedNotification()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var accepted = 0; open.Changed += () => accepted++;
        var firstNotifications = 0; first.Changed += () => firstNotifications++;
        var secondNotifications = 0; second.Changed += () => secondNotifications++;
        a.Id.Should().NotBe(b.Id); a.DocumentId.Should().Be(b.DocumentId);
        first.Document.Should().BeSameAs(document); second.Document.Should().BeSameAs(document);
        first.Commands.HistoryAuthority.Should().BeSameAs(second.Commands.HistoryAuthority);
        first.Commands.HistoryAuthority.IsDocumentBound.Should().BeFalse();
        Insert(first, 4, "A"); Insert(second, 5, "B"); document.PlainText.Should().Be("baseAB");
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("baseA");
        first.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base");
        first.Commands.Redo().Should().BeTrue(); second.Commands.Redo().Should().BeTrue();
        document.PlainText.Should().Be("baseAB"); accepted.Should().Be(6);
        firstNotifications.Should().Be(6); secondNotifications.Should().Be(6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NotesBindDirectlyToTheRootAndAcceptedGraphsReplayAfterTheirViewLeaves(bool footnote)
    {
        var document = Document("base"); var source = new Paragraph("note");
        if (footnote) document.Footnotes[7] = new Footnote(7) { Content = { source } };
        else document.Endnotes[7] = new Endnote(7) { Content = { source } };
        using var open = new OpenDocumentEditingSession(document);
        var body = new DocumentEditingSession(); var note = new DocumentEditingSession();
        using var bodyLease = open.AttachBodyView(body);
        var projection = new TextDocument(); var noteLease = open.AttachNoteView(note, projection, 7, footnote);
        var accepted = 0; open.Changed += () => accepted++;
        note.Document.Should().BeSameAs(projection); projection.Blocks.Single().Should().BeSameAs(source);
        note.Commands.HistoryAuthority.Should().BeSameAs(body.Commands.HistoryAuthority);
        Insert(body, 4, "A");
        var point = new NoteTextPoint(source.Runs.Single(), 0, 4);
        var plan = NoteEditorPlanner.Literal(NoteStoryOwner.Capture(document, 7, footnote).ParagraphAddress(source), point, point, "N");
        plan.Should().NotBeNull(); plan!.IsAvailable.Should().BeTrue(); plan.Execute(note.Commands, "Edit note");
        source.PlainText.Should().Be("noteN"); document.PlainText.Should().Be("baseA"); var admitted = source.Runs.ToArray();
        noteLease.Dispose(); noteLease.IsCurrent.Should().BeFalse(); bodyLease.IsCurrent.Should().BeTrue();
        body.Commands.Undo().Should().BeTrue(); source.PlainText.Should().Be("note");
        body.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base");
        body.Commands.Redo().Should().BeTrue(); body.Commands.Redo().Should().BeTrue();
        source.PlainText.Should().Be("noteN"); source.Runs.Should().Equal(admitted); accepted.Should().Be(6);
    }

    [Fact]
    public void ReleasingTheFirstViewAndAttachingItElsewhereDoesNotRetargetItsSibling()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        var firstLease = open.AttachBodyView(first); using var secondLease = open.AttachBodyView(second);
        Insert(first, 4, "A"); var retiredCommands = first.Commands; firstLease.Dispose();
        var replacement = Document("other"); using var other = new OpenDocumentEditingSession(replacement);
        using var newLease = other.AttachBodyView(first); Insert(first, 5, "Z"); Insert(second, 5, "B");
        document.PlainText.Should().Be("baseAB"); replacement.PlainText.Should().Be("otherZ");
        second.Commands.Undo().Should().BeTrue(); second.Commands.Undo().Should().BeTrue();
        document.PlainText.Should().Be("base"); replacement.PlainText.Should().Be("otherZ");
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseA");
        secondLease.IsCurrent.Should().BeTrue(); newLease.IsCurrent.Should().BeTrue(); firstLease.IsCurrent.Should().BeFalse();
        open.AttachedViewCount.Should().Be(1); other.AttachedViewCount.Should().Be(1);
        Action stale = () => retiredCommands.Execute(new InsertParagraphCommand(1, new Paragraph("WRONG")));
        stale.Should().Throw<InvalidOperationException>(); document.PlainText.Should().Be("baseA");
    }

    [Fact]
    public void TrackedBodyHistoryKeepsItsCanonicalDocumentAndSourceAuthorAfterViewReplacement()
    {
        var document = Document("base"); document.TrackRevisions = true; using var open = new OpenDocumentEditingSession(document);
        var author = "source-writer"; var first = new DocumentEditingSession(() => author, () => "2026-12-06T00:00:00Z");
        var second = new DocumentEditingSession(); var lease = open.AttachBodyView(first); using var peer = open.AttachBodyView(second);
        var paragraph = (Paragraph)document.Blocks[0]; var priorRuns = paragraph.Runs.ToArray();
        Insert(first, 4, "A", true); var source = paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        source.RevisionAuthor.Should().Be("source-writer"); source.RevisionDateXml.Should().Be("2026-12-06T00:00:00Z");
        first.LoadDocument(Document("other")); lease.IsCurrent.Should().BeFalse(); author = "later-writer";
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base");
        open.Document.Should().BeSameAs(document); second.Document.Should().BeSameAs(document);
        document.Blocks[0].Should().BeSameAs(paragraph); paragraph.Runs.Should().Equal(priorRuns);
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseA");
        // ReplaceParagraphRunsCommand re-executes its rebuild on redo; accepted insertion objects
        // may be re-materialized, while their captured source revision context must be retained.
        document.Blocks[0].Should().BeSameAs(paragraph); var replayed = paragraph.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        replayed.Text.Should().Be("A"); replayed.RevisionAuthor.Should().Be("source-writer");
        replayed.RevisionDateXml.Should().Be("2026-12-06T00:00:00Z"); first.Document.PlainText.Should().Be("other");
    }

    [Fact]
    public void ViewReplacementRevokesItsRecipientWithoutDiscardingTheAcceptedModelCommand()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        var lease = open.AttachBodyView(first); using var peer = open.AttachBodyView(second); var state = new ViewState(4);
        InsertWithState(first, lease, state, 4, "A");
        first.LoadDocument(Document("other")); lease.IsCurrent.Should().BeFalse(); open.AttachedViewCount.Should().Be(1);
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base");
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseA");
        state.Restores.Should().Be(0); first.Document.PlainText.Should().Be("other");
    }

    [Fact]
    public void StateReplayRestoresOnlyTheOriginatingCurrentView()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var left = new ViewState(4); var right = new ViewState(5);
        InsertWithState(first, a, left, 4, "A"); InsertWithState(second, b, right, 5, "B");
        left.Value = 99; right.Value = 88;
        second.Commands.Undo().Should().BeTrue(); right.Value.Should().Be(5); left.Value.Should().Be(99);
        second.Commands.Undo().Should().BeTrue(); left.Value.Should().Be(4); right.Value.Should().Be(5);
        first.Commands.Redo().Should().BeTrue(); left.Value.Should().Be(5); right.Value.Should().Be(5);
        first.Commands.Redo().Should().BeTrue(); right.Value.Should().Be(6); document.PlainText.Should().Be("baseAB");
    }

    [Fact]
    public void DisposingOneRecipientDoesNotRetireItsViewOrOtherRecipients()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var view = new DocumentEditingSession(); using var lease = open.AttachBodyView(view);
        var first = new ViewState(4); var second = new ViewState(5);
        var recipient = InsertWithState(view, lease, first, 4, "A"); InsertWithState(view, lease, second, 5, "B");
        recipient.Dispose(); recipient.Dispose(); view.Commands.Undo(); view.Commands.Undo(); view.Commands.Redo(); view.Commands.Redo();
        first.Restores.Should().Be(0); second.Restores.Should().Be(2); lease.IsCurrent.Should().BeTrue(); document.PlainText.Should().Be("baseAB");
    }

    [Fact]
    public void ReleasedStateRecipientDoesNotKeepItsTargetAliveWhileHistorySurvives()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        var lease = open.AttachBodyView(first); using var peer = open.AttachBodyView(second);
        var target = InstallStateTarget(first, lease); Collect(); target.IsAlive.Should().BeTrue();
        lease.Dispose(); Collect(); target.IsAlive.Should().BeFalse("history must retain the recipient, not the released callback target");
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base");
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseA");
        GC.KeepAlive(open); GC.KeepAlive(second);
    }

    [Fact]
    public void SessionDisposalRevokesAllItsViewsWithoutAffectingAnUnrelatedSession()
    {
        var document = Document("base"); var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        var a = open.AttachBodyView(first); var b = open.AttachBodyView(second); Insert(first, 4, "A");
        var authority = first.Commands.HistoryAuthority;
        using var other = new OpenDocumentEditingSession(Document("other")); var foreign = new DocumentEditingSession(); using var c = other.AttachBodyView(foreign);
        open.Dispose(); open.Dispose(); a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeFalse(); open.AttachedViewCount.Should().Be(0);
        first.Commands.CanUndo.Should().BeFalse(); Action attach = () => open.AttachBodyView(new DocumentEditingSession()); attach.Should().Throw<ObjectDisposedException>();
        Action replay = () => authority.Undo(); replay.Should().Throw<InvalidOperationException>(); authority.CanUndo.Should().BeTrue();
        document.PlainText.Should().Be("baseA"); Insert(foreign, 5, "Z"); foreign.Document.PlainText.Should().Be("otherZ"); c.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void ForeignDocumentAndBoundOwnerFencesRemainIntact()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document); var first = new DocumentEditingSession();
        using var lease = open.AttachBodyView(first); var authority = first.Commands.HistoryAuthority;
        Action nested = () => DocumentCommandBus.CreateDocumentBound(first.Commands, document, new Context(document));
        nested.Should().Throw<ArgumentException>();
        Action foreign = () => DocumentCommandBus.CreateDocumentBound(authority, document, new Context(Document("foreign")));
        foreign.Should().Throw<ArgumentException>();
        Action nestedNote = () => DocumentCommandBus.CreateNoteBound(first.Commands, document, 7, true, new Context(new TextDocument()));
        nestedNote.Should().Throw<ArgumentException>();
        using var other = new OpenDocumentEditingSession(Document("other"));
        Action steal = () => other.AttachBodyView(first); steal.Should().Throw<InvalidOperationException>();
        other.AttachedViewCount.Should().Be(0); lease.IsCurrent.Should().BeTrue(); first.Document.Should().BeSameAs(document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedNoteAttachmentKeepsTheUnboundViewAndItsHistory(bool foreignProjection)
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var view = new DocumentEditingSession(); view.InsertBlockAfter(0, new Paragraph("local")); var original = view.Document; var commands = view.Commands;
        Action attach = () => open.AttachNoteView(view, foreignProjection ? document : new TextDocument(), 7, true);
        if (foreignProjection) attach.Should().Throw<ArgumentException>(); else attach.Should().Throw<InvalidOperationException>();
        view.Document.Should().BeSameAs(original); view.Commands.Should().BeSameAs(commands); view.Commands.CanUndo.Should().BeTrue(); open.AttachedViewCount.Should().Be(0);
    }

    [Fact]
    public void EmptyInputAndScopeRollbackDoNotPublishChangesOrClearTheSharedRedo()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var accepted = 0; open.Changed += () => accepted++;
        Insert(first, 4, "A"); second.Commands.Undo(); accepted.Should().Be(2);
        var point = new DocumentTextPosition(0, 4);
        first.Body.TryApplyTextInput(new(point, point), new DocumentBodyTextInput("", false), out _).Should().BeFalse();
        using (var scope = first.Commands.BeginCommandScope())
        {
            first.InsertBlockAfter(0, new Paragraph("temporary")); scope.Rollback().Should().BeEmpty();
        }
        document.PlainText.Should().Be("base"); accepted.Should().Be(2); second.Commands.CanRedo.Should().BeTrue();
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseA"); accepted.Should().Be(3);
    }

    [Fact]
    public void QuietGroupPublishesOnceWhenDifferentViewsContributeCommands()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var accepted = 0; open.Changed += () => accepted++;
        first.Commands.BeginUndoGroup(); Insert(first, 4, "A"); Insert(second, 5, "B"); accepted.Should().Be(0);
        second.Commands.CommitUndoGroup("Shared edit"); accepted.Should().Be(1); document.PlainText.Should().Be("baseAB");
        first.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base"); accepted.Should().Be(2);
        second.Commands.Redo().Should().BeTrue(); document.PlainText.Should().Be("baseAB"); accepted.Should().Be(3);
    }

    [Fact]
    public void ExplicitPerCommandGroupPublicationRetainsTheExistingAuthorityContractWithoutEcho()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var publications = 0; open.Changed += () => publications++;
        first.Commands.BeginUndoGroup(notifyOnEachExecute: true); Insert(first, 4, "A"); Insert(second, 5, "B"); publications.Should().Be(2);
        first.Commands.CommitUndoGroup("Explicit publications"); publications.Should().Be(3);
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base"); publications.Should().Be(4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompleteGroupRollbackIsSilentAfterTheExplicitlyRequestedIntermediatePublications(bool notifyEach)
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var publications = 0; open.Changed += () => publications++;
        first.Commands.BeginUndoGroup(notifyOnEachExecute: notifyEach); Insert(first, 4, "A"); Insert(second, 5, "B");
        publications.Should().Be(notifyEach ? 2 : 0); second.Commands.RollbackUndoGroup().Should().BeEmpty();
        document.PlainText.Should().Be("base"); publications.Should().Be(notifyEach ? 2 : 0);
        first.Commands.CanUndo.Should().BeFalse(); second.Commands.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void ALeaseCanBeReleasedDuringAcceptedNotificationAndItsHistoryStillReplays()
    {
        var document = Document("base"); using var open = new OpenDocumentEditingSession(document);
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession(); var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var accepted = 0; open.Changed += () => { accepted++; a.Dispose(); };
        Insert(first, 4, "A"); a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeTrue(); open.AttachedViewCount.Should().Be(1);
        second.Commands.Undo().Should().BeTrue(); document.PlainText.Should().Be("base"); accepted.Should().Be(2);
    }

    [Fact]
    public void AttachmentAndRepeatedReleaseDoNotPublishContentChanges()
    {
        using var open = new OpenDocumentEditingSession(Document("base")); var accepted = 0; open.Changed += () => accepted++;
        var lease = open.AttachBodyView(new DocumentEditingSession()); lease.Dispose(); lease.Dispose(); open.Dispose(); accepted.Should().Be(0);
    }

    [Fact]
    public void LegacyEditorOwnershipStillRefusesAfterItsOriginalOwnerIsReplaced()
    {
        var original = Document("base"); var owner = new DocumentEditingSession(); owner.LoadDocument(original);
        var view = new DocumentEditingSession(); view.BindSharedDocument(owner); Insert(view, 4, "A");
        var authority = view.Commands.HistoryAuthority; owner.LoadDocument(Document("other"));
        view.Commands.CanUndo.Should().BeFalse(); Action replay = () => authority.Undo(); replay.Should().Throw<InvalidOperationException>(); original.PlainText.Should().Be("baseA");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefusedOwnerLifetimePredicateDoesNotReplaceTheExistingView(bool note)
    {
        var owner = new DocumentEditingSession(); owner.LoadDocument(Document("base")); owner.Document.Footnotes[7] = new Footnote(7, "note");
        var view = new DocumentEditingSession(); view.InsertBlockAfter(0, new Paragraph("local")); var original = view.Document; var commands = view.Commands;
        Action bind = () =>
        {
            if (note) view.BindNoteDocument(new TextDocument(), owner, 7, true, () => false);
            else view.BindSharedDocument(owner, () => false);
        };
        bind.Should().Throw<InvalidOperationException>(); view.Document.Should().BeSameAs(original);
        view.Commands.Should().BeSameAs(commands); view.Commands.CanUndo.Should().BeTrue(); owner.Document.PlainText.Should().Be("base");
    }

    private static void Insert(DocumentEditingSession view, int offset, string text, bool tracked = false)
    {
        var point = new DocumentTextPosition(0, offset);
        view.Body.TryApplyTextInput(new(point, point), new DocumentBodyTextInput(text, tracked), out var result).Should().BeTrue();
        result.Caret.Should().Be(new DocumentTextPosition(0, offset + text.Length));
    }
    private static DocumentViewStateRecipient<int> InsertWithState(DocumentEditingSession view, DocumentEditingViewLease lease, ViewState target, int offset, string text)
    {
        var recipient = lease.CreateStateRecipient<int>(target.Restore); var before = target.Value;
        using var scope = view.Commands.BeginCommandScope(); Insert(view, offset, text); var after = offset + text.Length; target.Value = after;
        scope.Commit("Typing", command => StateRestoringDocumentCommand<int>.FromAppliedWithRecipient(command, before, after, recipient, 32));
        return recipient;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference InstallStateTarget(DocumentEditingSession view, DocumentEditingViewLease lease)
    {
        var target = new ViewState(4); InsertWithState(view, lease, target, 4, "A"); return new WeakReference(target);
    }
    private static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    private static TextDocument Document(string text) { var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph(text)); return document; }
    private sealed class ViewState(int value) { public int Value { get; set; } = value; public int Restores { get; private set; } public void Restore(int value) { Value = value; Restores++; } }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
