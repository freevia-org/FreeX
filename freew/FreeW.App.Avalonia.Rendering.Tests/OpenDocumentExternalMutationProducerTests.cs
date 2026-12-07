using System.Text.Json;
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
        open.GetCommittedState().Identity.Should().Be(initial.Identity);
        peer.Redo(); JsonSerializer.Serialize(document).Should().Be(after);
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
