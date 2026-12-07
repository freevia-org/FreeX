using System.Text.Json;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class OpenDocumentExternalMutationProducerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task HeaderFooterPromptReportsOneCanonicalChangeAndRefreshesThePeer(bool footer) => Run(() =>
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        var peerRefreshes = 0; peer.DocumentChanged += () => peerRefreshes++;
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        origin.ApplyHeaderFooterText(footer, "Prompt source");

        (footer ? document.Footer : document.Header)!.Paragraphs.Single().PlainText.Should().Be("Prompt source");
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
        open.GetCommittedState().Identity.Should().NotBe(before.Identity);
        peerRefreshes.Should().Be(1); origin.CanUndo.Should().BeFalse(); peer.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyPromptForAnAlreadyAbsentSlotDoesNotInventASourceChange(bool footer) => Run(() =>
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        origin.ApplyHeaderFooterText(footer, string.Empty);

        (footer ? document.Footer : document.Header).Should().BeNull();
        receipts.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(before.Identity);
    });

    [Theory]
    [InlineData("header")]
    [InlineData("inspector")]
    public Task RetiredProducerCannotMutateItsFormerCanonicalDocument(string producer) => Run(() =>
    {
        var document = Document(); document.Properties.Title = "Keep title";
        using var open = new OpenDocumentEditingSession(document); var origin = new DocumentView();
        origin.AttachDocument(open); Layout(origin); origin.Dispose();
        var before = JsonSerializer.Serialize(document); var state = open.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        if (producer == "header") origin.ApplyHeaderFooterText(false, "Refused");
        else origin.ApplyInspectorRemovals(Choice("properties"));

        JsonSerializer.Serialize(document).Should().Be(before);
        receipts.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(state.Identity);
    });

    [Theory]
    [InlineData("comments")]
    [InlineData("revisions")]
    [InlineData("properties")]
    [InlineData("bookmarks")]
    public Task InspectorRemovalReportsExactlyOneCanonicalChangeForTheSelectedCategory(string category) => Run(() =>
    {
        var document = Document(); var paragraph = (Paragraph)document.Blocks[0];
        document.Comments[7] = new Comment(7, "Synthetic annotation");
        paragraph.Runs[0].CommentId = 7; paragraph.Runs[0].Revision = RevisionKind.Inserted;
        paragraph.BookmarkName = "SyntheticBookmark"; document.Properties.Title = "Synthetic title";
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        var peerRefreshes = 0; peer.DocumentChanged += () => peerRefreshes++;
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        origin.ApplyInspectorRemovals(Choice(category));

        document.Comments.ContainsKey(7).Should().Be(category != "comments");
        TrackChanges.HasRevisions(document).Should().Be(category != "revisions");
        document.Properties.Title.Should().Be(category == "properties" ? null : "Synthetic title");
        paragraph.BookmarkName.Should().Be(category == "bookmarks" ? null : "SyntheticBookmark");
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
        open.GetCommittedState().Identity.Should().NotBe(before.Identity); peerRefreshes.Should().Be(1);
        origin.CanUndo.Should().BeFalse(); peer.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InspectorWithNoSelectedOrRemovableContentDoesNotCreateAnIdentity(bool selected) => Run(() =>
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        origin.ApplyInspectorRemovals(new(selected, selected, selected, selected));

        receipts.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(before.Identity);
    });

    [Fact]
    public Task ClearingWhitespaceMetadataIsARealMutationEvenWhenInspectionCountsItAsEmpty() => Run(() =>
    {
        var document = Document(); document.Properties.Title = "  ";
        document.Properties.CountNonEmptyCoreProperties().Should().Be(0);
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        origin.ApplyInspectorRemovals(Choice("properties"));

        document.Properties.Title.Should().BeNull(); receipts.Should().ContainSingle();
        open.GetCommittedState().Identity.Should().NotBe(before.Identity);
    });

    [Fact]
    public Task ExplicitlyReportedExternalMutationAndVisualInvalidationDoNotDoubleAttest() => Run(() =>
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        document.Properties.Title = "Already reported"; open.RecordExternalMutation();
        var reported = open.GetCommittedState(); origin.InvalidateAfterExternalMutation();

        receipts.Should().ContainSingle(); open.GetCommittedState().Identity.Should().Be(reported.Identity);
    });

    [Fact]
    public Task PeerRefreshFailureDoesNotDowngradeAnAlreadyCommittedHeaderMutation() => Run(() =>
    {
        var document = Document(); using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        var failure = new InvalidOperationException("Synthetic peer refresh failure");
        peer.DocumentChanged += () => throw failure;

        Action apply = () => origin.ApplyHeaderFooterText(false, "Committed before refresh");
        apply.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);

        document.Header!.PlainText.Should().Be("Committed before refresh");
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
        open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        open.GetCommittedState().Identity.Should().NotBe(before.Identity);
    });

    [Fact]
    public Task PartialInspectorFailureReportsUncertaintyAndPreservesTheOriginalGuardException() => Run(() =>
    {
        var document = Document(); document.Comments[7] = new Comment(7, "Synthetic annotation");
        ((Paragraph)document.Blocks[0]).Runs[0].CommentId = 7;
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; var final = cell.Paragraphs.Single();
        document.Header = HeaderFooter.FromOrderedBlocks([table, new Paragraph("Tail")]);
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        // Fault input to the real inspector: its existing story guard runs after Comments.Clear.
        // Construction/attachment were valid; explicitly report this externally damaged source.
        cell.Paragraphs.Clear(); open.RecordExternalMutation();
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        try
        {
            Action apply = () => origin.ApplyInspectorRemovals(Choice("comments"));
            var failure = apply.Should().Throw<HeaderFooterIntegrityException>().Which;

            failure.StackTrace.Should().Contain("DocumentInspector.RemoveComments");
            document.Comments.Should().BeEmpty();
            ((Paragraph)document.Blocks[0]).Runs[0].CommentId.Should().BeNull();
            receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
            open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
            open.GetCommittedState().Identity.Should().BeNull();
        }
        finally { cell.Paragraphs.Add(final); }
    });

    [Theory]
    [InlineData("back")]
    [InlineData("delete")]
    [InlineData("type")]
    public Task AcceptedBodyOperationPublishesItsPrunedResourcesWithinTheSameHistoryTransition(string gesture) => Run(() =>
    {
        var document = Document(); document.Comments[7] = new Comment(7, "Imported unanchored annotation");
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); using var peer = new DocumentView();
        origin.AttachDocument(open); peer.AttachDocument(open); Layout(origin); Layout(peer);
        Place(origin, gesture); var before = JsonSerializer.Serialize(document); var initial = open.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>(); var orphanAtPublication = new List<bool>();
        using var subscription = open.ObserveCommittedTransitions(receipt =>
        { receipts.Add(receipt); orphanAtPublication.Add(document.Comments.ContainsKey(7)); }, _ => { });

        Apply(origin, gesture);

        ((Paragraph)document.Blocks[0]).PlainText.Should().Be(gesture == "type" ? "ABX" : "A");
        document.Comments.Should().NotContainKey(7);
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        orphanAtPublication.Should().Equal(false);
        var after = JsonSerializer.Serialize(document); var accepted = open.GetCommittedState();
        peer.Undo(); JsonSerializer.Serialize(document).Should().Be(before);
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("AB");
        open.GetCommittedState().Identity.Should().Be(initial.Identity);
        peer.Redo(); JsonSerializer.Serialize(document).Should().Be(after);
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be(gesture == "type" ? "ABX" : "A");
        open.GetCommittedState().Identity.Should().Be(accepted.Identity);
    });

    [Theory]
    [InlineData("back")]
    [InlineData("delete")]
    [InlineData("type")]
    public Task PruningThatFindsEveryAnchorStillLiveAddsNoExternalBarrier(string gesture) => Run(() =>
    {
        var document = Document(); var comment = new Comment(7, "Live annotation"); document.Comments[7] = comment;
        ((Paragraph)document.Blocks[0]).Runs[0].CommentId = 7;
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin); Place(origin, gesture);
        var initial = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });

        Apply(origin, gesture);

        document.Comments[7].Should().BeSameAs(comment);
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        origin.Undo(); open.GetCommittedState().Identity.Should().Be(initial.Identity);
    });

    [Theory]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("header", false)]
    [InlineData("header", true)]
    [InlineData("footnote", false)]
    [InlineData("footnote", true)]
    public Task MixedSlotGestureAndBodyPruningComposeWithoutAssumingEverySiblingHasAReplayProtocol(string surface, bool deletesAnchor) => Run(() =>
    {
        var document = Document(); document.Blocks[0] = new Paragraph("BODY");
        var source = new Paragraph("A"); if (deletesAnchor) source.Runs[0].CommentId = 7;
        var resource = new Comment(7, "Mixed source annotation"); document.Comments[7] = resource;
        if (surface == "cell") document.Blocks.Add(TableWith(source));
        else if (surface == "header") document.Header = new HeaderFooter { Paragraphs = { source } };
        else
        {
            var note = new Footnote(55, ""); note.Content.Clear(); note.Content.Add(source); document.Footnotes[55] = note;
            // The portable BODY edit below deliberately has no atomic note run. Its separate
            // anchored paragraph keeps this actual note alive without changing that API contract.
            var reference = new Paragraph(); reference.Runs.Add(new Run("") { FootnoteId = 55 });
            document.Blocks.Add(reference);
        }
        // An unrelated physical alias must not become relevant to this resource-only delta.
        var alias = new Paragraph("DUPE"); var aliases = Table.Create(1, 2);
        foreach (var cell in aliases.Rows[0].Cells) { cell.Paragraphs.Clear(); cell.Paragraphs.Add(alias); }
        document.Blocks.Add(aliases);
        using var open = new OpenDocumentEditingSession(document);
        var groupingView = new DocumentEditingSession(); using var groupingLease = open.AttachBodyView(groupingView);
        using var body = new DocumentView(); using var actor = new DocumentView(); body.AttachDocument(open);
        if (surface == "footnote") actor.AttachNoteDocument(new TextDocument(), open, 55, true, "1");
        else actor.AttachDocument(open);
        Layout(body); Layout(actor);
        if (surface == "cell") actor.PlaceCaretInCell(1, 0, 0, 0, 0);
        else if (surface == "header") actor.PlaceCaretInHeaderFooter(false);
        actor.FindNext("A").Should().BeTrue();
        actor.SelectedText.Should().Be("A");
        if (surface == "header")
        { actor.HeaderFooterCaretInfo.Should().NotBeNull(); document.Header!.Paragraphs.Single().Should().BeSameAs(source); }
        else
        { actor.TryGetDisplaySelectionProjection(out var selected, out _).Should().BeTrue(); selected.Should().BeSameAs(source); }
        Send(actor, Key.Right); var before = open.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        groupingView.Commands.BeginUndoGroup();

        Send(actor, Key.Back); source.PlainText.Should().BeEmpty();
        groupingView.TryReplaceBodyText(new(new(0, 4), new(0, 4)), "X", null, out _).Should().BeTrue();
        groupingView.Commands.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        groupingView.Commands.CommitUndoGroup("Mixed native and body source edits");

        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODYX"); document.Comments.Should().BeEmpty();
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        var accepted = open.GetCommittedState(); body.Undo();
        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODY"); source.PlainText.Should().Be("A");
        document.Comments[7].Should().BeSameAs(resource); open.GetCommittedState().Identity.Should().Be(before.Identity);
        body.Redo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODYX"); source.PlainText.Should().BeEmpty();
        document.Comments.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(accepted.Identity);
        foreach (var cell in aliases.Rows[0].Cells) cell.Paragraphs.Single().Should().BeSameAs(alias);
        alias.PlainText.Should().Be("DUPE");
    });

    [Fact]
    public Task PrunedResourceHistoryRetainsDataAndNotTheRetiredNativeProducer() => Run(() =>
    {
        var document = Document(); var resource = new Comment(7, "Retained resource"); document.Comments[7] = resource;
        using var open = new OpenDocumentEditingSession(document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var weak = EditPruneAndRetire(open); document.Comments.Should().BeEmpty();

        peer.Undo(); document.Comments[7].Should().BeSameAs(resource); document.PlainText.Should().Be("AB");
        peer.Redo(); document.Comments.Should().BeEmpty(); document.PlainText.Should().Be("ABX");
        for (var attempt = 0; attempt < 8 && weak.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        weak.IsAlive.Should().BeFalse(); open.AttachedViewCount.Should().Be(1);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [Theory]
    [InlineData("join")]
    [InlineData("paste")]
    public Task StructuralNotePlansKeepAnnotationResourcesCoupledThroughMixedReplay(string gesture) => Run(() =>
    {
        var document = Document(); document.Blocks[0] = new Paragraph("BODY");
        var source = new Paragraph("A"); source.Runs[0].CommentId = 7;
        var note = new Footnote(55, ""); note.Content.Clear(); note.Content.Add(source);
        if (gesture == "join") note.Content.Add(new Paragraph("B"));
        document.Footnotes[55] = note;
        var anchor = new Paragraph(); anchor.Runs.Add(new Run("") { FootnoteId = 55 }); document.Blocks.Add(anchor);
        var original = new Comment(7, "Live note annotation"); var orphan = new Comment(8, "Imported orphan");
        document.Comments[7] = original; document.Comments[8] = orphan;
        using var open = new OpenDocumentEditingSession(document);
        var grouping = new DocumentEditingSession(); using var groupingLease = open.AttachBodyView(grouping);
        using var body = new DocumentView(); using var actor = new DocumentView(); body.AttachDocument(open);
        actor.AttachNoteDocument(new TextDocument(), open, 55, true, "1"); Layout(body); Layout(actor);
        var beforeText = note.Content.Select(paragraph => paragraph.PlainText).ToArray(); var before = open.GetCommittedState();
        grouping.Commands.BeginUndoGroup();

        if (gesture == "join")
        { actor.FindNext("B").Should().BeTrue(); Send(actor, Key.Left); Send(actor, Key.Back); }
        else
        { actor.FindNext("A").Should().BeTrue(); actor.PastePlainText("X\nY").Should().BeTrue(); }
        var editedText = gesture == "join" ? new[] { "AB" } : new[] { "X", "Y" };
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal(editedText);
        grouping.TryReplaceBodyText(new(new(0, 4), new(0, 4)), "X", null, out _).Should().BeTrue();
        grouping.Commands.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        grouping.Commands.CommitUndoGroup("Structural note and body source edits");
        document.Comments.Should().NotContainKey(8);
        if (gesture == "join") document.Comments[7].Should().BeSameAs(original);
        else document.Comments.Should().NotContainKey(7);
        var accepted = open.GetCommittedState();

        body.Undo();

        ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODY");
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal(beforeText);
        document.Comments[7].Should().BeSameAs(original); document.Comments[8].Should().BeSameAs(orphan);
        open.GetCommittedState().Identity.Should().Be(before.Identity);
        body.Redo(); ((Paragraph)document.Blocks[0]).PlainText.Should().Be("BODYX");
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal(editedText);
        document.Comments.Should().NotContainKey(8);
        if (gesture == "join") document.Comments[7].Should().BeSameAs(original);
        else document.Comments.Should().NotContainKey(7);
        open.GetCommittedState().Identity.Should().Be(accepted.Identity);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference EditPruneAndRetire(OpenDocumentEditingSession open)
    {
        var origin = new DocumentView(); origin.AttachDocument(open); Layout(origin);
        origin.FindNext("B").Should().BeTrue(); Send(origin, Key.Right); origin.InsertText("X");
        var weak = new WeakReference(origin); origin.Dispose(); return weak;
    }

    [Fact]
    public Task MultilineNoteInsertionKeepsTheAnchorRelocatedToTheLaterInsertedParagraph() => Run(() =>
    {
        var (document, note, original) = NoteDocument("AB", point: false);
        using var open = new OpenDocumentEditingSession(document);
        using var peer = new DocumentView(); using var origin = new DocumentView(); peer.AttachDocument(open);
        origin.AttachNoteDocument(new TextDocument(), open, 55, true, "1"); Layout(peer); Layout(origin);
        var before = open.GetCommittedState(); var changed = 0; open.Changed += () => changed++;
        var receipts = new List<DocumentCommittedTransition>(); using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        origin.FindNext("A").Should().BeTrue(); Send(origin, Key.Right);

        origin.PastePlainText("X\nY").Should().BeTrue();

        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("AX", "YB");
        note.Content[1].Runs.Should().Contain(run => run.Text == "B" && run.CommentId == 7);
        document.Comments[7].Should().BeSameAs(original); changed.Should().Be(1); receipts.Should().ContainSingle();
        var after = open.GetCommittedState(); peer.Undo(); note.Content.Should().ContainSingle().Which.PlainText.Should().Be("AB");
        document.Comments[7].Should().BeSameAs(original); open.GetCommittedState().Identity.Should().Be(before.Identity);
        peer.Redo(); note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("AX", "YB");
        document.Comments[7].Should().BeSameAs(original); open.GetCommittedState().Identity.Should().Be(after.Identity);
    });

    [Fact]
    public Task MultilineNotePastePreservesPointCommentPolicyAndEmptyPasteDoesNotInventHistory() => Run(() =>
    {
        var (document, note, original) = NoteDocument("A", point: true);
        using var open = new OpenDocumentEditingSession(document);
        using var origin = new DocumentView(); origin.AttachNoteDocument(new TextDocument(), open, 55, true, "1"); Layout(origin);
        var before = open.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        origin.PastePlainText("").Should().BeFalse(); open.GetCommittedState().Identity.Should().Be(before.Identity); receipts.Should().BeEmpty();
        origin.FindNext("A").Should().BeTrue(); origin.PastePlainText("X\nY").Should().BeTrue();
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
        document.Comments[7].Should().BeSameAs(original, "a point-only comment is not a lost substantive range");
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
    });

    [Fact]
    public Task AcceptedMultilinePasteDoesNotRetainItsRetiredNativeOrigin() => Run(() =>
    {
        var (document, note, original) = NoteDocument("A", point: false);
        using var open = new OpenDocumentEditingSession(document);
        using var peer = new DocumentView(); peer.AttachDocument(open); Layout(peer);
        var before = open.GetCommittedState(); var weak = PasteNoteAndRetire(open);
        note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y"); document.Comments.Should().BeEmpty();
        var after = open.GetCommittedState();
        for (var attempt = 0; attempt < 8 && weak.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        weak.IsAlive.Should().BeFalse(); open.AttachedViewCount.Should().Be(1);
        peer.Undo(); note.Content.Should().ContainSingle().Which.PlainText.Should().Be("A");
        document.Comments[7].Should().BeSameAs(original); open.GetCommittedState().Identity.Should().Be(before.Identity);
        peer.Redo(); note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
        document.Comments.Should().BeEmpty(); open.GetCommittedState().Identity.Should().Be(after.Identity);
        GC.KeepAlive(open); GC.KeepAlive(peer);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PasteNoteAndRetire(OpenDocumentEditingSession open)
    {
        var origin = new DocumentView(); origin.AttachNoteDocument(new TextDocument(), open, 55, true, "1"); Layout(origin);
        origin.FindNext("A").Should().BeTrue(); origin.PastePlainText("X\nY").Should().BeTrue();
        var weak = new WeakReference(origin); origin.Dispose(); return weak;
    }
    private static (TextDocument Document, Footnote Note, Comment Comment) NoteDocument(string text, bool point)
    {
        var document = Document(); document.Blocks[0] = new Paragraph("BODY");
        var source = new Paragraph(text); if (!point) source.Runs[0].CommentId = 7;
        else source.Runs.Add(new Run("") { CommentId = 7 });
        var note = new Footnote(55, ""); note.Content.Clear(); note.Content.Add(source); document.Footnotes[55] = note;
        var anchor = new Paragraph(); anchor.Runs.Add(new Run("") { FootnoteId = 55 }); document.Blocks.Add(anchor);
        var comment = new Comment(7, "Note annotation source"); document.Comments[7] = comment; return (document, note, comment);
    }

    private static Table TableWith(Paragraph paragraph)
    { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table; }

    private static InspectorRemovalChoice Choice(string category) => new(
        category == "comments", category == "revisions", category == "properties", category == "bookmarks");
    private static TextDocument Document()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("AB")); document.Properties.Clear(); return document;
    }
    private static void Place(DocumentView origin, string gesture)
    { origin.FindNext("B").Should().BeTrue(); Send(origin, gesture == "delete" ? Key.Left : Key.Right); }
    private static void Apply(DocumentView origin, string gesture)
    { if (gesture == "type") origin.InsertText("X"); else Send(origin, gesture == "back" ? Key.Back : Key.Delete); }
    private static void Send(DocumentView origin, Key key)
    { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }; origin.RaiseEvent(args); args.Handled.Should().BeTrue(); }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
