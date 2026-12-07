using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentRendererBindingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task SemanticLoadReleasesOnlyThisLeaseAndOldHistoryCannotMoveTheReusedView() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        origin.FindNext("EDIT_TOKEN").Should().BeTrue(); origin.InsertText("ACCEPTED");
        var replacement = Document("NEW_SELECTION"); origin.LoadDocument(replacement); Layout(origin);
        origin.FindNext("NEW_SELECTION").Should().BeTrue(); open.AttachedViewCount.Should().Be(1);
        peer.Undo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("EDIT_TOKEN");
        origin.Document.Should().BeSameAs(replacement); origin.SelectedText.Should().Be("NEW_SELECTION");
        peer.Redo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("ACCEPTED");
        origin.SelectedText.Should().Be("NEW_SELECTION"); origin.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task DisposeIsIdempotentRevokesInputAndExplicitLoadCanReuseTheRenderer() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(open); Layout(view);
        view.FindNext("EDIT_TOKEN").Should().BeTrue(); view.Dispose(); view.Dispose();
        open.AttachedViewCount.Should().Be(0); view.IsEditingLocked.Should().BeTrue();
        view.InsertText("FOREIGN"); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("EDIT_TOKEN");
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        var replacement = Document("NEW_TOKEN"); view.LoadDocument(replacement); Layout(view);
        view.FindNext("NEW_TOKEN").Should().BeTrue(); view.InsertText("REUSED");
        ((Paragraph)replacement.Blocks[0]).PlainText.Should().Be("REUSED");
        view.Undo(); ((Paragraph)replacement.Blocks[0]).PlainText.Should().Be("NEW_TOKEN");
    });

    [Fact]
    public Task VisualDetachAndReparentKeepTheSameLiveLeaseAndAcceptedHistory() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(open);
        var first = new Grid(); var second = new Grid(); first.Children.Add(view);
        var window = new Window { Width = 900, Height = 800, Content = first };
        try
        {
            window.Show(); Pump(); Layout(view);
            view.FindNext("EDIT_TOKEN").Should().BeTrue(); view.InsertText("ACCEPTED");
            first.Children.Remove(view); window.Content = second; second.Children.Add(view); Pump(); Layout(view);
            open.AttachedViewCount.Should().Be(1); view.IsEditingLocked.Should().BeFalse();
            view.Undo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("EDIT_TOKEN");
            view.Redo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("ACCEPTED");
            view.FindNext("ACCEPTED").Should().BeTrue(); view.InsertText("REPARENTED");
            ((Paragraph)document.Blocks[0]).PlainText.Should().Be("REPARENTED");
        }
        finally { second.Children.Remove(view); first.Children.Remove(view); window.Close(); Pump(); }
    });

    [Fact]
    public Task InitialEmptyBodyIsMaterializedOnceWithAnExplicitNewCommittedIdentity() => Run(() =>
    {
        var document = new TextDocument(); document.Blocks.Clear();
        using var open = new OpenDocumentEditingSession(document);
        var before = open.GetCommittedState(); before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var transitions = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        using var first = new DocumentView(); using var second = new DocumentView(); first.AttachDocument(open);
        document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>();
        var after = open.GetCommittedState(); after.Identity.Should().NotBe(before.Identity);
        transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
        second.AttachDocument(open); first.AttachDocument(open);
        document.Blocks.Should().ContainSingle(); open.GetCommittedState().Identity.Should().Be(after.Identity);
        transitions.Should().ContainSingle(); open.AttachedViewCount.Should().Be(2);
        Layout(first); first.InsertText("FIRST"); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("FIRST");
        second.Undo(); ((Paragraph)document.Blocks[0]).PlainText.Should().BeEmpty();
        open.GetCommittedState().Identity.Should().Be(after.Identity);
    });

    [Fact]
    public Task OneAcceptedEditPublishesOnceToAuthorityAndEachAttachedRenderer() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var first = new DocumentView(); using var second = new DocumentView();
        first.AttachDocument(open); second.AttachDocument(open); Layout(first); Layout(second);
        var authority = 0; var firstChanged = 0; var secondChanged = 0;
        open.Changed += () => authority++; first.DocumentChanged += () => firstChanged++; second.DocumentChanged += () => secondChanged++;
        first.FindNext("EDIT_TOKEN").Should().BeTrue(); first.InsertText("ACCEPTED");
        authority.Should().Be(1); firstChanged.Should().Be(1); secondChanged.Should().Be(1);
        first.Dispose(); second.Undo();
        authority.Should().Be(2); firstChanged.Should().Be(1); secondChanged.Should().Be(2);
    });

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task TrackedAcceptedReplayRetainsAuthorDateAndSourceAfterOriginCollection(string story) => Run(() =>
    {
        var document = Document("BODY"); document.TrackRevisions = true;
        var source = new Paragraph("BASE"); source.BookmarkNames.Add("edit-here");
        if (story == "body") document.Blocks[0] = source;
        else if (story == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks[0] = table;
        }
        else if (story == "footnote") document.Footnotes[7] = new Footnote(7) { Content = { source } };
        else document.Endnotes[7] = new Endnote(7) { Content = { source } };
        using var open = new OpenDocumentEditingSession(document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var retired = AcceptTrackedAndRetire(open, source, story);
        var inserted = source.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        inserted.Text.Should().Be("NEW"); inserted.RevisionAuthor.Should().Be("Revision Tester");
        var date = inserted.RevisionDateXml; date.Should().NotBeNullOrWhiteSpace();
        Collect(retired); retired.IsAlive.Should().BeFalse();
        peer.Undo(); source.PlainText.Should().Be("BASE"); peer.Redo(); source.PlainText.Should().Be("NEWBASE");
        var replay = source.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        replay.RevisionAuthor.Should().Be("Revision Tester"); replay.RevisionDateXml.Should().Be(date);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NoteUsesCanonicalProtectionPolicyAndResourceNumberingWithoutAnOwnerRenderer(bool footnote) => Run(() =>
    {
        var document = Document("BODY"); var source = new Paragraph("NOTE_TOKEN");
        if (footnote) document.Footnotes[7] = new Footnote(7) { Content = { source } };
        else document.Endnotes[7] = new Endnote(7) { Content = { source } };
        document.MultiLevelList.SetNumberFormats([ListNumberFormat.UpperRoman, ListNumberFormat.LowerLetter, ListNumberFormat.Decimal]);
        document.MarkedAsFinal = true;
        using var open = new OpenDocumentEditingSession(document);
        using var note = new DocumentView(); var projection = new TextDocument();
        note.AttachNoteDocument(projection, open, 7, footnote, "1"); Layout(note);
        projection.Blocks.Single().Should().BeSameAs(source);
        projection.MultiLevelList.NumberFormats.Should().Equal(document.MultiLevelList.NumberFormats);
        note.IsMarkedAsFinal.Should().BeTrue(); note.IsEditingLocked.Should().BeTrue();
        note.FindNext("NOTE_TOKEN").Should().BeTrue(); note.InsertText("FOREIGN"); source.PlainText.Should().Be("NOTE_TOKEN");
        document.MarkedAsFinal = false; open.RecordExternalMutation(); note.InvalidateAfterExternalMutation();
        note.IsEditingLocked.Should().BeFalse(); Layout(note);
        note.FindNext("NOTE_TOKEN").Should().BeTrue(); note.SelectedText.Should().Be("NOTE_TOKEN");
        note.InsertText("ACCEPTED"); source.PlainText.Should().Be("ACCEPTED");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task EmptyNoteKeepsItsProjectionPlaceholderUntilTheFirstCanonicalEdit(bool footnote) => Run(() =>
    {
        var document = Document("BODY");
        if (footnote) document.Footnotes[7] = new Footnote(7); else document.Endnotes[7] = new Endnote(7);
        using var open = new OpenDocumentEditingSession(document);
        using var body = new DocumentView(); using var note = new DocumentView(); body.AttachDocument(open);
        note.AttachNoteDocument(new TextDocument(), open, 7, footnote, "1"); Layout(note);
        note.Document.Blocks.Should().ContainSingle();
        if (footnote) document.Footnotes[7].Content.Should().BeEmpty(); else document.Endnotes[7].Content.Should().BeEmpty();
        note.InsertText("FIRST");
        var roots = footnote ? document.Footnotes[7].Content : document.Endnotes[7].Content;
        roots.Should().ContainSingle().Which.PlainText.Should().Be("FIRST");
        body.Undo(); roots.Should().BeEmpty(); note.Document.Blocks.Should().ContainSingle();
        body.Redo(); roots.Should().ContainSingle().Which.PlainText.Should().Be("FIRST");
    });

    [Fact]
    public Task NoteCanonicalBookmarkNavigationUsesOnlyTheCurrentRequestHost() => Run(() =>
    {
        var document = Document("BODY"); ((Paragraph)document.Blocks[0]).BookmarkNames.Add("body-target");
        var source = new Paragraph { Runs = { new Run("BODY_LINK", RunFormatting.Default) { HyperlinkAnchor = "body-target" } } };
        document.Footnotes[7] = new Footnote(7) { Content = { source } };
        using var open = new OpenDocumentEditingSession(document);
        using var note = new DocumentView(); note.AttachNoteDocument(new TextDocument(), open, 7, true, "1"); Layout(note);
        note.BookmarkNames().Should().Contain("body-target"); note.FindNext("BODY_LINK").Should().BeTrue();
        note.FollowHyperlinkAtCaret().Should().BeFalse("cross-story navigation requires an actual host");
        var requests = 0;
        note.CanonicalBookmarkNavigationRequested += (_, request) =>
        {
            request.Document.Should().BeSameAs(document); request.Anchor.Should().Be("body-target");
            requests++; request.Handled = true;
        };
        note.FollowHyperlinkAtCaret().Should().BeTrue(); requests.Should().Be(1);
        source.BookmarkNames.Add("local-target"); source.Runs[0].HyperlinkAnchor = "local-target";
        note.InvalidateAfterExternalMutation(); Layout(note); note.FindNext("BODY_LINK").Should().BeTrue();
        note.FollowHyperlinkAtCaret().Should().BeTrue(); requests.Should().Be(1);
    });

    [Fact]
    public Task ClosingTheNonvisualSessionRevokesEachNativeProducer() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var first = new DocumentView(); using var second = new DocumentView();
        first.AttachDocument(open); second.AttachDocument(open); Layout(first); Layout(second);
        first.FindNext("EDIT_TOKEN").Should().BeTrue(); open.Dispose(); open.AttachedViewCount.Should().Be(0);
        first.IsEditingLocked.Should().BeTrue(); second.IsEditingLocked.Should().BeTrue();
        first.InsertText("FOREIGN"); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("EDIT_TOKEN");
        first.CanUndo.Should().BeFalse(); second.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ReplacedCanonicalNoteRefusesInputWithoutRetargetingItsProjection(bool footnote) => Run(() =>
    {
        var document = Document("BODY"); var source = new Paragraph("NOTE_TOKEN");
        var reference = new Run("", RunFormatting.Default);
        if (footnote) reference.FootnoteId = 7; else reference.EndnoteId = 7;
        document.Blocks.Add(new Paragraph { Runs = { reference } });
        if (footnote) document.Footnotes[7] = new Footnote(7) { Content = { source } };
        else document.Endnotes[7] = new Endnote(7) { Content = { source } };
        using var open = new OpenDocumentEditingSession(document);
        using var body = new DocumentView(); using var note = new DocumentView(); body.AttachDocument(open);
        note.AttachNoteDocument(new TextDocument(), open, 7, footnote, "1"); Layout(note); Layout(body);
        note.FindNext("NOTE_TOKEN").Should().BeTrue();
        if (footnote) document.Footnotes[7] = new Footnote(7, "FOREIGN"); else document.Endnotes[7] = new Endnote(7, "FOREIGN");
        note.IsEditingLocked.Should().BeTrue(); note.InsertText("REJECTED");
        source.PlainText.Should().Be("NOTE_TOKEN"); note.Document.Blocks.Single().Should().BeSameAs(source);
        body.FindNext("BODY").Should().BeTrue(); body.InsertText("ACCEPTED_BODY");
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("ACCEPTED_BODY");
        if (footnote) document.Footnotes[7].Content.Single().PlainText.Should().Be("FOREIGN");
        else document.Endnotes[7].Content.Single().PlainText.Should().Be("FOREIGN");
    });

    [Fact]
    public Task NoteTrackPolicyChangesUseCanonicalDataAndOneExplicitMutationPerChange() => Run(() =>
    {
        var document = Document("BODY"); document.Footnotes[7] = new Footnote(7, "NOTE");
        using var open = new OpenDocumentEditingSession(document);
        using var body = new DocumentView(); using var note = new DocumentView(); body.AttachDocument(open);
        note.AttachNoteDocument(new TextDocument(), open, 7, true, "1");
        var before = open.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        using var observer = open.ObserveCommittedTransitions(transitions.Add, _ => { });
        note.ToggleTrackChanges().Should().BeTrue(); document.TrackRevisions.Should().BeTrue(); body.TrackChangesEnabled.Should().BeTrue();
        open.GetCommittedState().Identity.Should().NotBe(before.Identity);
        note.ToggleTrackFormatting().Should().BeFalse(); document.DoNotTrackFormatting.Should().BeTrue(); body.TrackFormattingEnabled.Should().BeFalse();
        transitions.Should().HaveCount(2).And.OnlyContain(receipt => receipt.Kind == DocumentCommittedTransitionKind.ExternalMutation);
    });

    [Theory]
    [InlineData("disposed-body-owner")]
    [InlineData("disposed-note-owner")]
    [InlineData("deleted-note")]
    [InlineData("target-canonical-projection")]
    [InlineData("current-canonical-projection")]
    [InlineData("legacy-table-projection")]
    public Task RejectedAttachmentPreservesTheCurrentDocumentBindingCaretAndHistory(string invalid) => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(open); Layout(view);
        view.FindNext("EDIT_TOKEN").Should().BeTrue(); view.InsertText("ACCEPTED");
        view.FindNext("ACCEPTED").Should().BeTrue(); var identity = open.GetCommittedState().Identity;
        var currentRoot = document.Blocks.Single();
        var targetDocument = Document("FOREIGN_BODY"); targetDocument.Footnotes[7] = new Footnote(7, "FOREIGN_NOTE");
        var targetRoot = targetDocument.Blocks.Single(); using var target = new OpenDocumentEditingSession(targetDocument);
        if (invalid is "disposed-body-owner" or "disposed-note-owner") target.Dispose();
        if (invalid == "deleted-note") targetDocument.Footnotes.Remove(7);
        var projection = invalid == "target-canonical-projection" ? targetDocument
            : invalid == "current-canonical-projection" ? document : new TextDocument();
        if (invalid == "legacy-table-projection") projection.Blocks.Add(Table.Create(1, 1));
        Action attach = invalid == "disposed-body-owner" ? () => view.AttachDocument(target)
            : () => view.AttachNoteDocument(projection, target, 7, true, "1");
        attach.Should().Throw<Exception>();
        view.Document.Should().BeSameAs(document); document.Blocks.Single().Should().BeSameAs(currentRoot);
        ((Paragraph)currentRoot).PlainText.Should().Be("ACCEPTED"); view.SelectedText.Should().Be("ACCEPTED");
        view.IsEditingLocked.Should().BeFalse(); open.AttachedViewCount.Should().Be(1); target.AttachedViewCount.Should().Be(0);
        open.GetCommittedState().Identity.Should().Be(identity); targetDocument.Blocks.Single().Should().BeSameAs(targetRoot);
        ((Paragraph)targetRoot).PlainText.Should().Be("FOREIGN_BODY");
        view.Undo(); ((Paragraph)currentRoot).PlainText.Should().Be("EDIT_TOKEN");
        view.Redo(); ((Paragraph)currentRoot).PlainText.Should().Be("ACCEPTED");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task StableUncertainSourceCanAttachAndOnlyEmptyNormalizationCreatesANewCheckpoint(bool empty) => Run(() =>
    {
        var document = Document("SOURCE"); using var open = new OpenDocumentEditingSession(document);
        var original = open.GetCommittedState().Identity;
        var producer = new DocumentEditingSession(); using var producerLease = open.AttachBodyView(producer);
        var failure = new InvalidOperationException("source-failure");
        Action fail = () => producer.Commands.Execute(new FailingAttachmentSourceCommand(empty, failure));
        fail.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        using var native = new DocumentView(); native.AttachDocument(open);
        native.Document.Should().BeSameAs(document); document.Blocks.Should().ContainSingle();
        var current = open.GetCommittedState();
        if (empty)
        {
            current.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            current.Identity.Should().NotBe(original); ((Paragraph)document.Blocks[0]).PlainText.Should().BeEmpty();
        }
        else
        {
            current.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); current.Identity.Should().BeNull();
            ((Paragraph)document.Blocks[0]).PlainText.Should().Be("SOURCE");
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PendingSourceCanAttachWithoutWritingButEmptyNormalizationRefuses(bool empty) => Run(() =>
    {
        var document = Document("SOURCE"); if (empty) document.Blocks.Clear();
        using var open = new OpenDocumentEditingSession(document);
        var producer = new DocumentEditingSession(); using var producerLease = open.AttachBodyView(producer);
        using var native = new DocumentView(); producer.Commands.BeginUndoGroup();
        try
        {
            open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
            if (empty)
            {
                Action attach = () => native.AttachDocument(open); attach.Should().Throw<InvalidOperationException>();
                document.Blocks.Should().BeEmpty(); open.AttachedViewCount.Should().Be(1);
                native.Document.Should().NotBeSameAs(document);
            }
            else
            {
                native.AttachDocument(open); native.Document.Should().BeSameAs(document);
                ((Paragraph)document.Blocks[0]).PlainText.Should().Be("SOURCE"); open.AttachedViewCount.Should().Be(2);
            }
            open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        }
        finally { producer.Commands.RollbackUndoGroup(); }
    });

    [Fact]
    public Task ReentrantTargetDisposalDuringEmptyNormalizationPreservesTheCurrentGoodBinding() => Run(() =>
    {
        var document = Document("EDIT_TOKEN"); using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(open); Layout(view);
        view.FindNext("EDIT_TOKEN").Should().BeTrue(); view.InsertText("ACCEPTED");
        view.FindNext("ACCEPTED").Should().BeTrue(); var identity = open.GetCommittedState().Identity;
        var targetDocument = new TextDocument(); targetDocument.Blocks.Clear();
        using var target = new OpenDocumentEditingSession(targetDocument);
        var callbacks = 0;
        using var observer = target.ObserveCommittedTransitions(receipt =>
        {
            receipt.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
            callbacks++; target.Dispose();
        }, _ => { });
        Action attach = () => view.AttachDocument(target); attach.Should().Throw<ObjectDisposedException>();
        callbacks.Should().Be(1); targetDocument.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>();
        view.Document.Should().BeSameAs(document); view.SelectedText.Should().Be("ACCEPTED");
        view.IsEditingLocked.Should().BeFalse(); open.AttachedViewCount.Should().Be(1);
        open.GetCommittedState().Identity.Should().Be(identity);
        view.Undo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("EDIT_TOKEN");
        view.Redo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("ACCEPTED");
    });

    [Theory]
    [InlineData("body")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    public Task CanonicalPolicySettersAttestActualChangesOnceAndRefreshPeersWithoutHistory(string story) => Run(() =>
    {
        var document = Document("SOURCE"); document.Footnotes[7] = new Footnote(7, "NOTE"); document.Endnotes[7] = new Endnote(7, "NOTE");
        using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); using var peer = new DocumentView(); peer.AttachDocument(open);
        if (story == "body") view.AttachDocument(open); else view.AttachNoteDocument(new TextDocument(), open, 7, story == "footnote", "1");
        var receipts = new List<DocumentCommittedTransition>(); using var observer = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        var ownChanged = 0; var peerChanged = 0; var protection = 0;
        view.DocumentChanged += () => ownChanged++; peer.DocumentChanged += () => peerChanged++; view.ProtectionStateChanged += (_, _) => protection++;
        var identity = open.GetCommittedState().Identity;
        view.SetMarkedAsFinal(true); document.MarkedAsFinal.Should().BeTrue(); view.IsMarkedAsFinal.Should().BeTrue(); peer.IsMarkedAsFinal.Should().BeTrue();
        open.GetCommittedState().Identity.Should().NotBe(identity); ownChanged.Should().Be(1); peerChanged.Should().Be(1); protection.Should().Be(1);
        view.SetMarkedAsFinal(true); receipts.Should().HaveCount(1); ownChanged.Should().Be(1); peerChanged.Should().Be(1);
        view.SetMarkedAsFinal(false); document.MarkedAsFinal.Should().BeFalse();
        var settings = new ProtectionSettings(ProtectionMode.ReadOnly); view.SetProtection(settings);
        document.Protection.Should().Be(settings); view.ProtectionMode.Should().Be(ProtectionMode.ReadOnly); peer.ProtectionMode.Should().Be(ProtectionMode.ReadOnly);
        view.SetProtection(settings); receipts.Should().HaveCount(3);
        view.ToggleReadOnlyProtection().Should().Be(ProtectionMode.None); peer.ProtectionMode.Should().Be(ProtectionMode.None);
        view.CanUndo.Should().BeFalse(); peer.CanUndo.Should().BeFalse();
        view.ToggleReadOnlyProtection().Should().Be(ProtectionMode.ReadOnly); peer.ProtectionMode.Should().Be(ProtectionMode.ReadOnly);
        receipts.Should().HaveCount(5).And.OnlyContain(receipt => receipt.Kind == DocumentCommittedTransitionKind.ExternalMutation);
        ownChanged.Should().Be(5); peerChanged.Should().Be(5); protection.Should().Be(5);
        view.CanUndo.Should().BeFalse(); peer.CanUndo.Should().BeFalse(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("SOURCE");
    });

    [Theory]
    [InlineData("body", false)]
    [InlineData("footnote", false)]
    [InlineData("endnote", false)]
    [InlineData("body", true)]
    [InlineData("footnote", true)]
    [InlineData("endnote", true)]
    public Task RetiredPolicyProducerCannotChangeCanonicalStateOrClaimANewMode(string story, bool closeOwner) => Run(() =>
    {
        var document = Document("SOURCE"); document.Footnotes[7] = new Footnote(7, "NOTE"); document.Endnotes[7] = new Endnote(7, "NOTE");
        using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); using var peer = new DocumentView(); peer.AttachDocument(open);
        if (story == "body") view.AttachDocument(open); else view.AttachNoteDocument(new TextDocument(), open, 7, story == "footnote", "1");
        var receipts = 0; using var observer = open.ObserveCommittedTransitions(_ => receipts++, _ => { });
        var before = open.GetCommittedState(); var changed = 0; view.DocumentChanged += () => changed++;
        if (closeOwner) open.Dispose(); else view.Dispose();
        view.SetMarkedAsFinal(true); view.SetProtection(ProtectionMode.ReadOnly);
        view.ToggleReadOnlyProtection().Should().Be(ProtectionMode.None);
        document.MarkedAsFinal.Should().BeFalse(); document.Protection.Mode.Should().Be(ProtectionMode.None);
        receipts.Should().Be(0); changed.Should().Be(0); view.IsEditingLocked.Should().BeTrue();
        if (!closeOwner) open.GetCommittedState().Should().Be(before);
    });

    [Fact]
    public Task PolicyRefreshPreservesTheObserverFailureAfterUpdatingOtherPeers() => Run(() =>
    {
        var document = Document("SOURCE"); using var open = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); using var peer = new DocumentView(); view.AttachDocument(open); peer.AttachDocument(open);
        var failure = new InvalidOperationException("native-projection-observer"); var calls = 0; var ownProtection = 0;
        view.DocumentChanged += () => throw failure; peer.DocumentChanged += () => calls++; view.ProtectionStateChanged += (_, _) => ownProtection++;
        var before = open.GetCommittedState(); Action change = () => view.SetMarkedAsFinal(true);
        change.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        document.MarkedAsFinal.Should().BeTrue(); peer.IsMarkedAsFinal.Should().BeTrue(); calls.Should().Be(1); ownProtection.Should().Be(1);
        open.GetCommittedState().Identity.Should().NotBe(before.Identity); peer.CanUndo.Should().BeFalse();
    });

    private sealed class FailingAttachmentSourceCommand(bool clear, Exception failure) : IDocumentCommand
    {
        public string Label => "Failing source mutation";
        public void Apply(IDocumentCommandContext context)
        {
            if (clear) context.Document.Blocks.Clear();
            throw failure;
        }
        public void Revert(IDocumentCommandContext context) { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AcceptTrackedAndRetire(OpenDocumentEditingSession open, Paragraph source, string story)
    {
        var origin = new DocumentView { RevisionAuthor = "Revision Tester" };
        if (story is "body" or "cell") origin.AttachDocument(open);
        else origin.AttachNoteDocument(new TextDocument(), open, 7, story == "footnote", "1");
        Layout(origin); origin.TrackChangesEnabled.Should().BeTrue();
        origin.GoToBookmark("edit-here").Should().BeTrue(); origin.InsertText("NEW");
        source.PlainText.Should().Be("NEWBASE");
        var reference = new WeakReference(origin); origin.Dispose(); return reference;
    }

    private static TextDocument Document(string text)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph(text));
        return document;
    }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Collect(WeakReference reference)
    {
        for (var attempt = 0; attempt < 8 && reference.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
    }
}
