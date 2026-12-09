using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Optional-client/public renderer component controls. No physical IME or Word verdict.
public sealed partial class BodyCompositionTransactionTests
{
    private static readonly IReadOnlySet<Color> FixtureTextColors = new HashSet<Color>
        { Color.Parse("#602B80"), Color.Parse("#23754A") };
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    [Fact]
    public Task ChangedCandidateCommitsOneGestureAndPeerReplayRetainsExactAcceptedOwners() => Run(() =>
    {
        using var fixture = new Fixture(); var source = fixture.Paragraph.Runs.ToArray(); var saved = fixture.Owner.GetCommittedState();
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!; initial.Text.Should().Be("LEFTtargetRIGHT");
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "DRAFT", selected: new(2, 0));
        draft.Effect.Should().Be(TextCompositionEffect.Draft); Layout(fixture.View); Capture(fixture.View).Text.Should().Be("LEFTDRAFTRIGHT");
        fixture.Paragraph.Runs.Should().Equal(source); fixture.Owner.GetCommittedState().Should().Be(saved); fixture.View.SelectedText.Should().Be("target");
        // Final candidate differs from the draft. Explicit operation kind, not text equality, commits it.
        var finalRequest = new TextCompositionRequest(initial.LeaseId, draft.Snapshot!.Revision, 2, TextCompositionOperation.Insert, "FINAL", null, null);
        var final = client.ApplyComposition(finalRequest); final.Status.Should().Be(TextCompositionStatus.Handled); final.Effect.Should().Be(TextCompositionEffect.Committed);
        fixture.Paragraph.PlainText.Should().Be("LEFTFINALRIGHT"); fixture.Transitions.Should().ContainSingle();
        var accepted = fixture.Paragraph.Runs.ToArray(); var acceptedState = fixture.Owner.GetCommittedState();
        client.ApplyComposition(finalRequest).Effect.Should().Be(TextCompositionEffect.Committed); fixture.Transitions.Should().ContainSingle();
        fixture.CloseOrigin();
        using var peer = new DocumentView(); peer.AttachDocument(fixture.Owner);
        peer.Undo(); fixture.Paragraph.Runs.Should().Equal(source); fixture.Owner.GetCommittedState().Identity.Should().Be(saved.Identity);
        peer.Redo(); fixture.Paragraph.Runs.Should().Equal(accepted); fixture.Owner.GetCommittedState().Identity.Should().Be(acceptedState.Identity);
    });
    [Fact]
    public Task ExplicitMovedMarkPreservesEarlierDraftAndAcceptsWholeVirtualStorage() => Run(() =>
    {
        using var fixture = new Fixture("0123456789ABCDEFGHIJ", "89A");
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var first = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "abcd", selected: new(3, 0));
        var moved = Apply(client, first.Snapshot!, 2, TextCompositionOperation.SetMarked, "Z", new(1, 2), new(0, 0));
        moved.Snapshot!.Text.Should().Be("0Z34567abcdBCDEFGHIJ"); moved.Snapshot.MarkedRange.Should().Be(new TextCompositionRange(1, 1));
        moved.Snapshot.Selection.Should().Be(new TextCompositionRange(1, 0)); Layout(fixture.View);
        Capture(fixture.View).Text.Should().Be(moved.Snapshot.Text); fixture.Paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ");
        var accepted = Apply(client, moved.Snapshot, 3, TextCompositionOperation.Accept);
        accepted.Effect.Should().Be(TextCompositionEffect.Committed); fixture.Paragraph.PlainText.Should().Be("0Z34567abcdBCDEFGHIJ");
        fixture.View.Undo(); fixture.Paragraph.PlainText.Should().Be("0123456789ABCDEFGHIJ"); fixture.View.Redo();
        fixture.Paragraph.PlainText.Should().Be("0Z34567abcdBCDEFGHIJ");
    });
    [Fact]
    public Task NativeMarkedSelectionNormalizesWhileExplicitScalarReplacementStaysExact() => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var marked = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "Ae\u0301Z", selected: new(2, 1));
        // Measured native selection normalization (raw bb2878e5); replacement below stays exact.
        marked.Snapshot!.Selection.Should().Be(new TextCompositionRange(5, 2));
        var moved = Apply(client, marked.Snapshot, 2, TextCompositionOperation.SetMarked, "Q", new(6, 1), new(1, 0));
        moved.Snapshot!.Text.Should().Be("LEFTAeQZRIGHT"); moved.Snapshot.Selection.Should().Be(new TextCompositionRange(7, 0));
        fixture.Paragraph.PlainText.Should().Be("LEFTtargetRIGHT");
        Apply(client, moved.Snapshot, 3, TextCompositionOperation.Cancel).Effect.Should().Be(TextCompositionEffect.Canceled);
        fixture.View.CanUndo.Should().BeFalse(); fixture.View.SelectedText.Should().Be("target");
    });
    [Fact]
    public Task CancelLeavesTheNextOrdinaryRoutedInputAsOneIndependentGesture() => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "DRAFT", selected: new(5, 0));
        Apply(client, draft.Snapshot!, 2, TextCompositionOperation.Cancel).Effect.Should().Be(TextCompositionEffect.Canceled);
        fixture.Owner.GetCommittedState().Should().Be(fixture.Initial); fixture.Transitions.Should().BeEmpty();
        Type(fixture.View, "ordinary"); fixture.Paragraph.PlainText.Should().Be("LEFTordinaryRIGHT"); fixture.Transitions.Should().ContainSingle();
        fixture.View.Undo(); fixture.Paragraph.PlainText.Should().Be("LEFTtargetRIGHT"); fixture.View.CanUndo.Should().BeFalse();
    });
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task AClaimedOldClientCannotCommitIntoAReplacementOwner(bool sameDocument) => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "VISIBLE", selected: new(7, 0));
        var document = sameDocument ? fixture.Document : Source("OTHERguardTAIL"); using var replacement = new OpenDocumentEditingSession(document);
        fixture.View.AttachDocument(replacement); Layout(fixture.View); fixture.View.Focus().Should().BeTrue();
        var before = Raw(document); var state = replacement.GetCommittedState();
        Apply(client, draft.Snapshot!, 2, TextCompositionOperation.Insert, "LATE").Status.Should().Be(TextCompositionStatus.Refused);
        Raw(document).Should().Be(before); replacement.GetCommittedState().Should().Be(state); fixture.Transitions.Should().BeEmpty();
    });
    [Fact]
    public Task AcceptedObserverRebindStillReturnsCommittedAndDuplicateCannotTouchNewDocument() => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        using var replacement = new OpenDocumentEditingSession(Source("OTHERguardTAIL")); var replacementBefore = Raw(replacement.Document);
        fixture.Owner.Changed += () => fixture.View.AttachDocument(replacement);
        var request = new TextCompositionRequest(initial.LeaseId, initial.Revision, 1, TextCompositionOperation.Insert, "ONCE", null, null);
        var result = client.ApplyComposition(request); result.Status.Should().Be(TextCompositionStatus.Handled); result.Effect.Should().Be(TextCompositionEffect.Committed);
        result.Snapshot.Should().BeNull(); fixture.Paragraph.PlainText.Should().Be("LEFTONCERIGHT");
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed);
        Raw(replacement.Document).Should().Be(replacementBefore); fixture.Transitions.Should().ContainSingle();
    });
    [Fact]
    public Task FreshUnsupportedStyledBodyRetainsOrdinaryTypingWithoutClaimingV2() => Run(() =>
    {
        using var fixture = new Fixture(styled: true);
        var request = Request(fixture.View); (request.Client is ITextCompositionClient).Should().BeFalse();
        Type(fixture.View, "NORMAL"); fixture.Paragraph.PlainText.Should().Be("LEFTNORMALRIGHT"); fixture.Transitions.Should().ContainSingle();
    });
    [Fact]
    public Task ActivePolicyRefusalConsumesTheExplicitCallbackWithoutCanonicalInputFallback() => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "VISIBLE", selected: new(7, 0));
        fixture.Document.Protection = new(ProtectionMode.ReadOnly); var before = Raw(fixture.Document);
        Apply(client, draft.Snapshot!, 2, TextCompositionOperation.Insert, "DENIED").Status.Should().Be(TextCompositionStatus.Refused);
        Raw(fixture.Document).Should().Be(before); fixture.Transitions.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse();
    });
    [Fact]
    public Task WrappedGeometryReportsAnActualFirstFragmentAndPointMapsToItsVirtualIndex() => Run(() =>
    {
        using var fixture = new Fixture(wrapped: true); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        const string text = "MMMMMMMMMMMMMMMMMMMMMMMM";
        var marked = Apply(client, initial, 1, TextCompositionOperation.SetMarked, text, selected: new(text.Length, 0)); Layout(fixture.View);
        var paint = Capture(fixture.View); paint.Text.Should().Be("LEFT" + text + "RIGHT");
        paint.Runs.Select(run => run.Baseline.Y).Distinct().Count().Should().BeGreaterThan(1, "the independent actual glyph capture must wrap");
        var geometry = client.GetCompositionGeometry(initial.LeaseId, marked.Snapshot!.Revision, new(4, text.Length));
        geometry.Should().NotBeNull(); geometry!.ActualRange.Start.Should().Be(4); geometry.ActualRange.Length.Should().BeInRange(1, text.Length - 1);
        geometry.Rect.Width.Should().BeGreaterThan(0); geometry.Rect.Height.Should().BeGreaterThan(0);
        var point = new Point(geometry.Rect.Left + .01, geometry.Rect.Center.Y);
        client.GetCompositionIndex(initial.LeaseId, marked.Snapshot.Revision, point).Should().Be(4);
        fixture.Paragraph.PlainText.Should().Be("LEFTtargetRIGHT"); fixture.Owner.GetCommittedState().Should().Be(fixture.Initial);
    });
    [Fact]
    public Task AcceptedMixedFormattingMatchesAnIndependentOrdinaryRoutedInput()
        => Run(() =>
    {
        string expected; Paint.PaintSnapshot expectedPaint;
        using (var control = new Fixture(mixed: true))
        { Type(control.View, "FINAL"); Layout(control.View); expected = Raw(control.Document); expectedPaint = Capture(control.View); }
        using var fixture = new Fixture(mixed: true); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var draft = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "DRAFT", selected: new(2, 0));
        Apply(client, draft.Snapshot!, 2, TextCompositionOperation.Insert, "FINAL").Effect.Should().Be(TextCompositionEffect.Committed); Layout(fixture.View);
        Raw(fixture.Document).Should().Be(expected); Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(Capture(fixture.View)), Paint.PhysicalGlyphs(expectedPaint));
    });
    [Theory]
    [InlineData("I teh", "correction", 1)]
    [InlineData("*", "list", 1)]
    [InlineData("https://example.invalid", "link", 2)]
    public Task OrdinaryUnmarkedNativeInsertUsesTheSamePolicyAndHistoryAsRoutedInput(string source, string kind, int records) => Run(() =>
    {
        string expected; Paint.PaintSnapshot paint;
        using (var control = new Fixture(source, source))
        {
            Collapse(control); Type(control.View, " "); Layout(control.View);
            control.Transitions.Should().HaveCount(records);
            if (kind == "correction") control.Paragraph.PlainText.Should().Be("I the ");
            if (kind == "list") control.Paragraph.Formatting.ListKind.Should().Be(ListKind.Bullet);
            if (kind == "link") control.Paragraph.Runs.Should().Contain(run => run.HyperlinkUrl == source);
            expected = Raw(control.Document); paint = Capture(control.View);
        }
        using var fixture = new Fixture(source, source); Collapse(fixture);
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!; var saved = fixture.Owner.GetCommittedState();
        Apply(client, initial, 1, TextCompositionOperation.Insert, " ").Effect.Should().Be(TextCompositionEffect.Committed); Layout(fixture.View);
        Raw(fixture.Document).Should().Be(expected); fixture.Transitions.Should().HaveCount(records);
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(Capture(fixture.View)), Paint.PhysicalGlyphs(paint));
        if (kind == "link")
        { fixture.View.Undo(); fixture.Paragraph.PlainText.Should().Be(source + " "); fixture.Paragraph.Runs.Should().OnlyContain(run => run.HyperlinkUrl == null); }
        fixture.View.Undo(); fixture.Paragraph.PlainText.Should().Be(source); fixture.Owner.GetCommittedState().Identity.Should().Be(saved.Identity);
        for (var index = 0; index < records; index++) fixture.View.Redo(); Raw(fixture.Document).Should().Be(expected);
    });
    [Fact]
    public Task AutoLinkObserverRebindKeepsTheFirstAcceptedRecordAndNeverFormatsTheReplacement() => Run(() =>
    {
        const string source = "https://example.invalid";
        using var fixture = new Fixture(source, source); Collapse(fixture);
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        using var replacement = new OpenDocumentEditingSession(Source("OTHERguardTAIL")); var before = Raw(replacement.Document);
        fixture.Owner.Changed += () => fixture.View.AttachDocument(replacement);
        var request = new TextCompositionRequest(initial.LeaseId, initial.Revision, 1, TextCompositionOperation.Insert, " ", null, null);
        var result = client.ApplyComposition(request); result.Effect.Should().Be(TextCompositionEffect.Committed); result.Status.Should().Be(TextCompositionStatus.Handled);
        fixture.Paragraph.PlainText.Should().Be(source + " "); fixture.Paragraph.Runs.Should().OnlyContain(run => run.HyperlinkUrl == null);
        fixture.Transitions.Should().ContainSingle(); Raw(replacement.Document).Should().Be(before);
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed); fixture.Transitions.Should().ContainSingle();
    });
    [Fact]
    public Task ReplacingSelectedIdenticalTextStillCollapsesTheSelectionAsOneOrdinaryGesture() => Run(() =>
    {
        using (var control = new Fixture())
        { Type(control.View, "target"); control.View.SelectedText.Should().BeEmpty(); control.Transitions.Should().ContainSingle(); }
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        Apply(client, initial, 1, TextCompositionOperation.Insert, "target").Effect.Should().Be(TextCompositionEffect.Committed);
        fixture.Paragraph.PlainText.Should().Be("LEFTtargetRIGHT"); fixture.View.SelectedText.Should().BeEmpty(); fixture.Transitions.Should().ContainSingle();
        fixture.View.Undo(); fixture.View.SelectedText.Should().Be("target"); fixture.View.CanUndo.Should().BeFalse();
    });
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task AutoLinkContinuationRetiresWhenFirstPublicationChangesOnlyTheCurrentSelection(bool otherParagraph) => Run(() =>
    {
        const string source = "https://example.invalid";
        var document = Source(source);
        if (otherParagraph) document.Blocks.Add(new Paragraph
        { Runs = { new("OTHERtargetTAIL", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }) } });
        using var fixture = new Fixture(source, source, document: document); Collapse(fixture);
        var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var observerRan = false;
        fixture.Owner.Changed += () =>
        {
            if (observerRan) return; observerRan = true;
            if (otherParagraph) fixture.View.FindNext("target").Should().BeTrue();
            else Request(fixture.View).Client!.Selection = new(0, 5);
        };
        var request = new TextCompositionRequest(initial.LeaseId, initial.Revision, 1, TextCompositionOperation.Insert, " ", null, null);
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed); observerRan.Should().BeTrue();
        fixture.Paragraph.PlainText.Should().Be(source + " "); fixture.Paragraph.Runs.Should().OnlyContain(run => run.HyperlinkUrl == null);
        fixture.View.SelectedText.Should().Be(otherParagraph ? "target" : "https"); fixture.Transitions.Should().ContainSingle();
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed);
        fixture.View.SelectedText.Should().Be(otherParagraph ? "target" : "https"); fixture.Transitions.Should().ContainSingle();
    });
    [Fact]
    public Task AReentrantNewMarkedDraftOutlivesTheOldAcceptedAutoLinkAcknowledgement() => Run(() =>
    {
        const string source = "https://example.invalid";
        using var fixture = new Fixture(source, source); Collapse(fixture);
        var old = Client(fixture.View); var initial = old.GetCompositionSnapshot()!;
        ITextCompositionClient? fresh = null; TextCompositionRequest? markRequest = null; TextCompositionResult? marked = null;
        var observed = false;
        fixture.Owner.Changed += () =>
        {
            if (observed) return; observed = true;
            fresh = Client(fixture.View); var snapshot = fresh.GetCompositionSnapshot()!;
            markRequest = new(snapshot.LeaseId, snapshot.Revision, 100, TextCompositionOperation.SetMarked, "NEW_DRAFT", null, new(3, 0));
            marked = fresh.ApplyComposition(markRequest); marked.Effect.Should().Be(TextCompositionEffect.Draft);
        };
        Apply(old, initial, 1, TextCompositionOperation.Insert, " ").Effect.Should().Be(TextCompositionEffect.Committed);
        Layout(fixture.View); Capture(fixture.View).Text.Should().Be(source + " NEW_DRAFT");
        fixture.Paragraph.PlainText.Should().Be(source + " "); fixture.Paragraph.Runs.Should().OnlyContain(run => run.HyperlinkUrl == null);
        fixture.Transitions.Should().ContainSingle(); fresh!.ApplyComposition(markRequest!).Effect.Should().Be(TextCompositionEffect.Draft);
        fresh.GetCompositionSnapshot()!.Text.Should().Be(source + " NEW_DRAFT");
        Apply(fresh, marked!.Snapshot!, 101, TextCompositionOperation.Cancel).Effect.Should().Be(TextCompositionEffect.Canceled);
        Layout(fixture.View); Capture(fixture.View).Text.Should().Be(source + " "); fixture.Transitions.Should().ContainSingle();
    });
    [Fact]
    public Task MeasuredComposedFinalSelectionRemainsAdvertisedAfterCommitAndHistory() => Run(() =>
    {
        using var fixture = new Fixture(); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var marked = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "Ae\u0301Z", selected: new(2, 1));
        var final = Apply(client, marked.Snapshot!, 2, TextCompositionOperation.Insert, "Y", new(9, 2));
        final.Effect.Should().Be(TextCompositionEffect.Committed); fixture.Paragraph.PlainText.Should().Be("LEFTAe\u0301ZRYHT");
        var current = Client(fixture.View).GetCompositionSnapshot()!; current.Selection.Should().Be(new TextCompositionRange(5, 2));
        fixture.View.SelectedText.Should().Be("e\u0301");
        var geometry = Client(fixture.View).GetCompositionGeometry(current.LeaseId, current.Revision, current.Selection);
        geometry.Should().NotBeNull(); geometry!.ActualRange.Fits(current.Text).Should().BeTrue();
        fixture.View.Undo(); fixture.View.SelectedText.Should().Be("target"); fixture.View.Redo(); fixture.View.SelectedText.Should().Be("e\u0301");
        Client(fixture.View).GetCompositionSnapshot()!.Selection.Should().Be(new TextCompositionRange(5, 2));
    });
    private static void Collapse(Fixture fixture)
    {
        var client = Request(fixture.View).Client; client.Should().NotBeNull();
        var offset = fixture.Paragraph.PlainText.Length; client!.Selection = new(offset, offset);
        fixture.View.SelectedText.Should().BeEmpty(); Layout(fixture.View);
    }
    [Fact]
    public Task MovedMarkKeepsCapturedTypingIntentAndUntouchedMixedRunFormatting() => Run(() =>
    {
        // Explicit application intent: new candidate pieces retain the original insertion seed;
        // this is not a claim about unsupported rich attributes from a physical input method.
        var expectedDocument = Source("LEFTtargetRIGHT", mixed: true);
        var expectedSession = new DocumentEditingSession(); expectedSession.LoadDocument(expectedDocument);
        var typing = expectedDocument.Paragraphs.Single().Runs[0].Formatting; // normal insertion seed at offset4 is the LEFT character
        expectedSession.TryReplaceBodyText(new(new(0, 4), new(0, 10)), "WIDE", typing, null, out _).Should().BeTrue();
        expectedSession.TryReplaceBodyText(new(new(0, 1), new(0, 3)), "Z", typing, null, out _).Should().BeTrue();
        using var expected = new Fixture("LZTWIDERIGHT", "Z", document: expectedDocument); var paint = Capture(expected.View);
        using var fixture = new Fixture(mixed: true); var client = Client(fixture.View); var initial = client.GetCompositionSnapshot()!;
        var first = Apply(client, initial, 1, TextCompositionOperation.SetMarked, "WIDE", selected: new(2, 0));
        var moved = Apply(client, first.Snapshot!, 2, TextCompositionOperation.SetMarked, "Z", new(1, 2), new(1, 0));
        moved.Snapshot!.Text.Should().Be("LZTWIDERIGHT");
        Apply(client, moved.Snapshot, 3, TextCompositionOperation.Accept).Effect.Should().Be(TextCompositionEffect.Committed); Layout(fixture.View);
        Raw(fixture.Document).Should().Be(Raw(expectedDocument));
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(Capture(fixture.View)), Paint.PhysicalGlyphs(paint));
    });
    private static TextCompositionResult Apply(ITextCompositionClient client, TextCompositionSnapshot snapshot, long operation,
        TextCompositionOperation kind, string text = "", TextCompositionRange? replacement = null, TextCompositionRange? selected = null)
        => client.ApplyComposition(new(snapshot.LeaseId, snapshot.Revision, operation, kind, text, replacement, selected));
    private static void Type(DocumentView view, string text)
    { var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text }; view.RaiseEvent(input); input.Handled.Should().BeTrue(); }
    private static TextInputMethodClientRequestedEventArgs Request(DocumentView view)
    { var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent }; view.RaiseEvent(request); return request; }
    private static ITextCompositionClient Client(DocumentView view)
    { var client = Request(view).Client; client.Should().BeAssignableTo<ITextCompositionClient>(); return (ITextCompositionClient)client!; }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static Paint.PaintSnapshot Capture(DocumentView view) => Paint.Capture(view.Render, sourceColors: FixtureTextColors);
    private static string Raw(TextDocument document) => JsonSerializer.Serialize(new
    { document.Blocks, document.Styles, document.DefaultRun, document.DefaultParagraph });
    private static TextDocument Source(string text, bool mixed = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        var formatting = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }; document.DefaultRun = formatting;
        var paragraph = new Paragraph { StyleId = "Normal" };
        if (mixed && text == "LEFTtargetRIGHT")
        {
            paragraph.Runs.Add(new("LEFT", formatting with { Bold = true }));
            paragraph.Runs.Add(new("target", formatting with { Italic = true }) { HyperlinkUrl = "https://example.invalid/" });
            paragraph.Runs.Add(new("RIGHT", formatting with { ColorHex = "#23754A" }));
        }
        else paragraph.Runs.Add(new(text, formatting));
        document.Blocks.Add(paragraph); return document;
    }
    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; }
        public Paragraph Paragraph { get; }
        public OpenDocumentEditingSession Owner { get; }
        public DocumentView View { get; }
        public Window Window { get; }
        public DocumentCommittedStateSnapshot Initial { get; }
        public List<DocumentCommittedTransition> Transitions { get; } = [];
        private readonly IDisposable _observe;
        private bool _closed;
        public Fixture(string text = "LEFTtargetRIGHT", string selection = "target", bool wrapped = false, bool styled = false, bool mixed = false, TextDocument? document = null)
        {
            Document = document ?? Source(text, mixed); if (wrapped) Document.Page.MarginRightPt = 420;
            Paragraph = (Paragraph)Document.Blocks[0]; if (styled) Paragraph.Runs[0].StyleId = "Strong";
            Owner = new(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 };
            Window.Show(); Layout(View); View.Focus().Should().BeTrue(); View.FindNext(selection).Should().BeTrue();
            View.SelectedText.Should().Be(selection);
            // Establish recorder suitability before any draft: every declared paragraph/run/color
            // must be present, including the second navigation paragraph and mixed-color suffix.
            Document.Blocks.Should().OnlyContain(block => block is Paragraph);
            Capture(View).Text.Should().Be(string.Concat(Document.Blocks.Cast<Paragraph>().Select(paragraph => paragraph.PlainText)));
            Initial = Owner.GetCommittedState();
            _observe = Owner.ObserveCommittedTransitions(Transitions.Add, _ => { });
        }
        public void CloseOrigin() { if (_closed) return; _closed = true; Window.Close(); View.Dispose(); }
        public void Dispose() { try { CloseOrigin(); } finally { _observe.Dispose(); Owner.Dispose(); } }
    }
}
