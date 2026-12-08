using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Real Skia/client component controls, not an AppKit candidate-window or physical IME test.
public sealed class BodyPreeditCompositionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string SourceText = "LEFTtargetRIGHT";
    private const string LongDraft = "MMMMMMMMMMMMMMMMMMMMMMMM";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UpdatesAndCancelChangeOnlyPaintAndVirtualCaret(bool wrapped) => Run(() =>
    {
        // Independent authored controls are captured BEFORE focusing the composition fixture.
        var first = Expected("WIDE", wrapped);
        var second = Expected(LongDraft, wrapped);
        using var fixture = new Fixture(wrapped: wrapped);
        var client = Client(fixture.View);
        var original = Capture(fixture.View);
        var originalCaret = client.CursorRectangle;
        if (wrapped) second.Caret.Y.Should().BeGreaterThan(originalCaret.Y,
            "the independent authored control must actually wrap the inserted draft");

        client.SetPreeditText("WIDE"); Layout(fixture.View);
        AssertPaint(fixture.View, first.Snapshot);
        AssertRectangle(client.CursorRectangle, first.Caret);
        fixture.AssertUntouched(); fixture.View.SelectedText.Should().Be("target");
        client.SupportsPreedit.Should().BeTrue("visible marked-text presentation must be advertised only after it exists");

        client.SetPreeditText(LongDraft); Layout(fixture.View);
        AssertPaint(fixture.View, second.Snapshot);
        AssertRectangle(client.CursorRectangle, second.Caret);
        fixture.AssertUntouched();

        client.SetPreeditText(null); Layout(fixture.View);
        AssertPaint(fixture.View, original);
        AssertRectangle(client.CursorRectangle, originalCaret);
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();
    });

    [Fact]
    public Task FinalRoutedTextCommitsOneGestureAndUndoRestoresTheSavedIdentity() => Run(() =>
    {
        var expected = Expected("WIDE", wrapped: false);
        using var fixture = new Fixture();
        var client = Client(fixture.View);
        client.SetPreeditText("WIDE"); Layout(fixture.View);
        AssertPaint(fixture.View, expected.Snapshot); fixture.AssertUntouched();
        // The native backend clears marked text before it raises final committed TextInput.
        client.SetPreeditText(null); Layout(fixture.View);
        fixture.AssertUntouched(); fixture.View.SelectedText.Should().Be("target");
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "WIDE" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        fixture.Document.Paragraphs.Single().PlainText.Should().Be("LEFTWIDERIGHT");
        fixture.Transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        fixture.File.IsDirty.Should().BeTrue();
        var accepted = fixture.File.Editing.GetCommittedState();
        accepted.Identity.Should().NotBe(fixture.InitialState.Identity);
        var acceptedSource = Snapshot(fixture.Document);
        fixture.View.Undo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(fixture.InitialSource);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(fixture.InitialState.Identity);
        fixture.File.IsDirty.Should().BeFalse(); fixture.View.CanUndo.Should().BeFalse();
        fixture.View.SelectedText.Should().Be("target");
        fixture.View.Redo(); Layout(fixture.View);
        Snapshot(fixture.Document).Should().Be(acceptedSource);
        fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.File.IsDirty.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RebindingRetiresThePendingCompositionEvenForTheSameDocument(bool sameDocument) => Run(() =>
    {
        var draft = Expected("WIDE", wrapped: false);
        var replacementText = sameDocument ? SourceText : "OTHERguardTAIL";
        var replacementPaint = ExpectedCanonical(replacementText);
        using var fixture = new Fixture();
        var oldClient = Client(fixture.View);
        oldClient.SetPreeditText("WIDE"); Layout(fixture.View);
        AssertPaint(fixture.View, draft.Snapshot); fixture.AssertUntouched();

        var replacement = sameDocument ? fixture.Document : Document(replacementText, false);
        using var otherOwner = new OpenDocumentEditingSession(replacement);
        var state = otherOwner.GetCommittedState(); var source = Snapshot(replacement);
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = otherOwner.ObserveCommittedTransitions(transitions.Add, _ => { });
        fixture.View.AttachDocument(otherOwner); Layout(fixture.View);
        fixture.View.Focus().Should().BeTrue();
        AssertPaint(fixture.View, replacementPaint);
        // A late update from the OLD pending composition must not capture the replacement owner.
        oldClient.SetPreeditText("LATE"); Layout(fixture.View);
        AssertPaint(fixture.View, replacementPaint);
        Snapshot(replacement).Should().Be(source); otherOwner.GetCommittedState().Should().Be(state);
        transitions.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse(); fixture.AssertUntouched();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ProtectedLiteralBodyHasNoClientAndRejectsRoutedText(bool final) => Run(() =>
    {
        using var fixture = new Fixture(protection: final ? "final" : "readonly");
        var original = Capture(fixture.View);
        Request(fixture.View).Client.Should().BeNull();
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "DENIED" };
        fixture.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(fixture.View);
        AssertPaint(fixture.View, original); fixture.AssertUntouched();
    });

    [Fact]
    public Task AnUnfocusedClientCannotStartOrRenderAComposition() => Run(() =>
    {
        using var fixture = new Fixture();
        var oldClient = Client(fixture.View); var original = Capture(fixture.View);
        var other = new TextBox();
        fixture.Window.Content = null;
        var panel = new StackPanel(); panel.Children.Add(fixture.View); panel.Children.Add(other);
        fixture.Window.Content = panel; fixture.View.Focus().Should().BeTrue(); other.Focus().Should().BeTrue();
        Request(fixture.View).Client.Should().BeNull();
        oldClient.SetPreeditText("LATE"); Layout(fixture.View);
        AssertPaint(fixture.View, original); fixture.AssertUntouched();
    });

    private sealed record ExpectedPaint(Paint.PaintSnapshot Snapshot, Rect Caret);
    private static ExpectedPaint Expected(string draft, bool wrapped)
    {
        using var control = new Fixture("LEFT" + draft + "RIGHT", draft, wrapped);
        return new(Capture(control.View), Client(control.View).CursorRectangle);
    }
    private static Paint.PaintSnapshot ExpectedCanonical(string text)
    {
        using var control = new Fixture(text, text);
        return Capture(control.View);
    }
    private static void AssertPaint(DocumentView view, Paint.PaintSnapshot expected)
    {
        var actual = Capture(view);
        actual.Text.Should().Be(expected.Text);
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(actual), Paint.PhysicalGlyphs(expected));
    }
    private static Paint.PaintSnapshot Capture(DocumentView view)
    {
        var paint = Paint.Capture(view.Render);
        var font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(view.Document, false));
        paint.Runs.Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == font);
        return paint;
    }
    private static void AssertRectangle(Rect actual, Rect expected)
    {
        actual.X.Should().BeApproximately(expected.X, .001); actual.Y.Should().BeApproximately(expected.Y, .001);
        actual.Width.Should().BeApproximately(expected.Width, .001); actual.Height.Should().BeApproximately(expected.Height, .001);
    }
    private static TextInputMethodClientRequestedEventArgs Request(DocumentView view)
    {
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        view.RaiseEvent(request); return request;
    }
    private static TextInputMethodClient Client(DocumentView view)
    {
        var client = Request(view).Client; client.Should().NotBeNull();
        client!.SupportsSurroundingText.Should().BeTrue(); client.CursorRectangle.Height.Should().BeGreaterThan(0);
        return client;
    }
    private static TextDocument Document(string text, bool wrapped)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
        document.DefaultRun = Formatting();
        if (wrapped) document.Page.MarginRightPt = 420;
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new FreeW.Core.Model.Run(text, Formatting()) } });
        return document;
    }
    private static RunFormatting Formatting() => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
    private static void Layout(DocumentView view)
    {
        view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200));
    }
    private static string Snapshot(TextDocument document) => DocumentEmbeddedFontTests.Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
    {
        document.Blocks, document.Styles, document.DefaultRun, document.DefaultParagraph, document.Page, document.Properties,
        document.Protection, document.MarkedAsFinal, document.TrackRevisions,
        font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false))
    })));
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);

    private sealed class Fixture : IDisposable
    {
        private readonly string _temporary = Path.Combine(Path.GetTempPath(), "freew-body-preedit-" + Guid.NewGuid().ToString("N"));
        private readonly string _draftPath;
        private readonly string _draftBefore;
        private readonly FreeW.Core.Model.Run[] _runs;
        private readonly IDisposable _observe;
        private readonly DocumentStateIdentity? _saved;
        private int _changed;
        public TextDocument Document { get; }
        public OpenDocumentFileSession File { get; private set; } = null!;
        public DocumentView View { get; private set; } = null!;
        public Window Window { get; private set; } = null!;
        public string InitialSource { get; }
        public DocumentCommittedStateSnapshot InitialState { get; }
        public List<DocumentCommittedTransition> Transitions { get; } = [];

        public Fixture(string text = SourceText, string selection = "target", bool wrapped = false, string? protection = null)
        {
            _draftPath = Path.Combine(_temporary, "draft.docx");
            Document = BodyPreeditCompositionTests.Document(text, wrapped);
            if (protection == "readonly") Document.Protection = new(ProtectionMode.ReadOnly);
            if (protection == "final") Document.MarkedAsFinal = true;
            if (OperatingSystem.IsMacOS())
                Path.GetFullPath(_temporary).Should().StartWith("/Volumes/MacMini Work/Tmp/",
                    "the normal test controller must provide owned external TMPDIR");
            Directory.CreateDirectory(_temporary);
            try
            {
                File = new(new OpenDocumentEditingSession(Document), new DocumentPersistenceWorkflow(),
                    autosave: new(ports => new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(Path.Combine(_temporary, "recovery")),
                        "body-preedit-" + Guid.NewGuid().ToString("N"))));
                View = new DocumentView(); View.AttachDocument(File.Editing);
                Window = new Window { Content = View, Width = 900, Height = 800 };
                Window.Show(); Layout(View); View.Focus().Should().BeTrue();
                View.FindNext(selection).Should().BeTrue(); View.SelectedText.Should().Be(selection);
                View.Document.Should().BeSameAs(Document); File.Editing.Document.Should().BeSameAs(Document);
                InitialSource = Snapshot(Document); InitialState = File.Editing.GetCommittedState(); _saved = File.SavedIdentity;
                _saved.Should().NotBeNull(); File.IsDirty.Should().BeFalse(); _runs = Document.Paragraphs.Single().Runs.ToArray();
                DocxSnapshotCodec.Write(Document, _draftPath); _draftBefore = Snapshot(DocxSnapshotCodec.Read(_draftPath));
                File.Editing.Changed += () => _changed++;
                _observe = File.Editing.ObserveCommittedTransitions(Transitions.Add, _ => { });
            }
            catch { Dispose(); throw; }
        }
        public void AssertUntouched()
        {
            Snapshot(Document).Should().Be(InitialSource);
            Document.Paragraphs.Single().Runs.Should().Equal(_runs);
            File.Editing.GetCommittedState().Should().Be(InitialState); File.SavedIdentity.Should().Be(_saved);
            File.IsDirty.Should().BeFalse(); _changed.Should().Be(0); Transitions.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
            // Exercise the real recovery codec against the CURRENT canonical document, not the display projection.
            DocxSnapshotCodec.Write(Document, _draftPath);
            Snapshot(DocxSnapshotCodec.Read(_draftPath)).Should().Be(_draftBefore);
        }
        public void Dispose()
        {
            try { Window?.Close(); }
            finally
            {
                try { View?.Dispose(); }
                finally
                {
                    _observe?.Dispose(); File?.Dispose();
                    if (Directory.Exists(_temporary)) Directory.Delete(_temporary, recursive: true);
                }
            }
        }
    }
}
