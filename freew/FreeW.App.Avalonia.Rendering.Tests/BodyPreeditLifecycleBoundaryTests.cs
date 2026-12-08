using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Free.Shared.AppServices;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Normal Skia/public-client requirements; no AppKit candidate-window or physical-key claim.
public sealed partial class BodyPreeditLifecycleBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private const string SourceText = "LEFTtargetRIGHT";

    [Fact]
    public Task InteriorCursorAfterACombiningSequenceMatchesAnAuthoredLiteralCaret() => Run(() =>
    {
        const string draft = "Ae\u0301Z";
        // UTF16 offset3 follows the complete e+acute grapheme and precedes Z.
        var expected = Expected(draft, 3);
        using var fixture = new Fixture();
        var client = Client(fixture.View); var selection = client.Selection;
        client.SetPreeditText(draft, 3); Layout(fixture.View);
        AssertPaint(fixture.View, expected.Paint);
        AssertRectangle(client.CursorRectangle, expected.Caret);
        client.Selection.Should().Be(selection); fixture.View.SelectedText.Should().Be("target");
        fixture.AssertUntouched();
    });

    [Fact]
    public Task CursorInsideASurrogatePairRetiresAnAlreadyVisibleDraftWithoutSourceChanges() => Run(() =>
    {
        var visible = Expected("SAFE");
        using var fixture = new Fixture();
        var client = Client(fixture.View); var original = Capture(fixture.View); var caret = client.CursorRectangle;
        client.SetPreeditText("SAFE"); Layout(fixture.View);
        AssertPaint(fixture.View, visible.Paint); fixture.AssertUntouched();
        // Offset2 splits the high/low pair; invalid marked text must not replace the source selection.
        client.SetPreeditText("A\uD83D\uDE00B", 2); Layout(fixture.View);
        AssertPaint(fixture.View, original); AssertRectangle(client.CursorRectangle, caret);
        fixture.View.SelectedText.Should().Be("target"); fixture.AssertUntouched();
    });

    [Fact]
    public Task FocusLossRetiresActiveClientEvenAfterTheEditorReacquiresFocus() => Run(() =>
    {
        var draft = Expected("VISIBLE"); var fresh = Expected("FRESH");
        using var fixture = new Fixture();
        var oldClient = Client(fixture.View); var original = Capture(fixture.View);
        oldClient.SetPreeditText("VISIBLE"); Layout(fixture.View);
        AssertPaint(fixture.View, draft.Paint); fixture.AssertUntouched();

        fixture.Other.Focus().Should().BeTrue();
        Request(fixture.View).Client.Should().BeNull(); Layout(fixture.View);
        AssertPaint(fixture.View, original);
        oldClient.SetPreeditText("LATE"); Layout(fixture.View);
        AssertPaint(fixture.View, original); fixture.AssertUntouched();

        fixture.View.Focus().Should().BeTrue(); Layout(fixture.View);
        var current = Client(fixture.View); var selection = current.Selection; var caret = current.CursorRectangle;
        oldClient.Selection = new TextSelection(0, 4);
        oldClient.SetPreeditText("LATE"); Layout(fixture.View);
        current.Selection.Should().Be(selection); fixture.View.SelectedText.Should().Be("target");
        AssertRectangle(current.CursorRectangle, caret); AssertPaint(fixture.View, original);
        fixture.AssertUntouched();
        current.SetPreeditText("FRESH"); Layout(fixture.View);
        AssertPaint(fixture.View, fresh.Paint); fixture.AssertUntouched();
    });

    [Fact]
    public Task SameDocumentNewOwnerRefusesTheOldClientsSelectionAndPreedit() => Run(() =>
    {
        var draft = Expected("VISIBLE");
        using var fixture = new Fixture();
        var oldClient = Client(fixture.View); var original = Capture(fixture.View);
        oldClient.SetPreeditText("VISIBLE"); Layout(fixture.View);
        AssertPaint(fixture.View, draft.Paint); fixture.AssertUntouched();

        using var owner = new OpenDocumentEditingSession(fixture.Document);
        var ownerState = owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        fixture.View.AttachDocument(owner); Layout(fixture.View); fixture.View.Focus().Should().BeTrue();
        fixture.View.FindNext("RIGHT").Should().BeTrue();
        fixture.View.SelectedText.Should().Be("RIGHT");
        var current = Client(fixture.View); var selection = current.Selection; var caret = current.CursorRectangle;
        AssertPaint(fixture.View, original);
        oldClient.Selection = new TextSelection(0, 4);
        oldClient.SetPreeditText("LATE"); Layout(fixture.View);
        current.Selection.Should().Be(selection); fixture.View.SelectedText.Should().Be("RIGHT");
        AssertRectangle(current.CursorRectangle, caret); AssertPaint(fixture.View, original);
        owner.GetCommittedState().Should().Be(ownerState); transitions.Should().BeEmpty();
        fixture.AssertUntouched();
    });

    [Fact]
    public Task CanonicalPdfExportExcludesTheVisiblyPaintedUncommittedDraft() => Run(() =>
    {
        var draft = Expected("DRAFT");
        using var fixture = new Fixture();
        var client = Client(fixture.View);
        client.SetPreeditText("DRAFT"); Layout(fixture.View);
        AssertPaint(fixture.View, draft.Paint); fixture.AssertUntouched();
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(fixture.View, output).Backend.Should().Be(PdfExportBackend.Skia);
        using var pdf = PdfDocument.Open(output.ToArray());
        var text = string.Concat(pdf.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value));
        text.Should().Be(SourceText, "PDF export reads the canonical document, not marked-text presentation");
        AssertPaint(fixture.View, draft.Paint); fixture.View.SelectedText.Should().Be("target");
        fixture.AssertUntouched();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MixedFormatSelectionDraftMatchesTheNormalCommittedInputInBothDirections(bool reversed) => Run(() =>
    {
        // The reference really commits through TextInput before this fixture receives focus.
        // No transient projection code or inferred insertion-format policy creates the oracle.
        var expected = CommittedMixedInput(reversed);
        using var fixture = new Fixture(configure: MixedFormatting);
        var client = Client(fixture.View);
        client.Selection = reversed ? new TextSelection(10, 4) : new TextSelection(4, 10);
        Layout(fixture.View); fixture.View.SelectedText.Should().Be("target");
        var selection = client.Selection;
        var original = CaptureMixed(fixture.View);
        original.First.Text.Should().Be("LEFTtar"); original.Second.Text.Should().Be("getRIGHT");

        client.SetPreeditText("WIDE"); Layout(fixture.View);
        var actual = CaptureMixed(fixture.View);
        AssertColorPaint(actual.First, expected.First); AssertColorPaint(actual.Second, expected.Second);
        client.Selection.Should().Be(selection); fixture.View.SelectedText.Should().Be("target");
        fixture.AssertUntouched();
    });

    private sealed record MixedPaint(Paint.PaintSnapshot First, Paint.PaintSnapshot Second);
    private static MixedPaint CommittedMixedInput(bool reversed)
    {
        using var control = new Fixture(configure: MixedFormatting);
        var client = Client(control.View);
        client.Selection = reversed ? new TextSelection(10, 4) : new TextSelection(4, 10);
        Layout(control.View); control.View.SelectedText.Should().Be("target");
        var commits = new List<DocumentCommittedTransition>();
        using var observe = control.File.Editing.ObserveCommittedTransitions(commits.Add, _ => { });
        var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "WIDE" };
        control.View.RaiseEvent(input); input.Handled.Should().BeTrue(); Layout(control.View);
        control.Document.Paragraphs.Single().PlainText.Should().Be("LEFTWIDERIGHT");
        commits.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        control.File.IsDirty.Should().BeTrue(); control.View.CanUndo.Should().BeTrue();
        var painted = CaptureMixed(control.View);
        painted.First.Runs.Should().NotBeEmpty(); painted.Second.Runs.Should().NotBeEmpty();
        (painted.First.Text + painted.Second.Text).Should().Be("LEFTWIDERIGHT");
        return painted;
    }
    private static void MixedFormatting(TextDocument document)
    {
        var paragraph = document.Paragraphs.Single(); paragraph.Runs.Clear();
        var regular = DocumentEmbeddedFontTests.Formatting();
        paragraph.Runs.Add(new FreeW.Core.Model.Run("LEFTtar", regular with { FontSizePt = 12, ColorHex = "#602B80" }));
        paragraph.Runs.Add(new FreeW.Core.Model.Run("getRIGHT", regular with { FontSizePt = 24, ColorHex = "#176B45" }));
        paragraph.PlainText.Should().Be(SourceText);
    }
    private static MixedPaint CaptureMixed(DocumentView view)
    {
        var result = new MixedPaint(Paint.Capture(view.Render, Color.Parse("#602B80")),
            Paint.Capture(view.Render, Color.Parse("#176B45")));
        var font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(view.Document, false));
        result.First.Runs.Concat(result.Second.Runs).Should().OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == font);
        return result;
    }
    private static void AssertColorPaint(Paint.PaintSnapshot actual, Paint.PaintSnapshot expected)
    {
        actual.Text.Should().Be(expected.Text);
        var glyphs = Paint.PhysicalGlyphs(actual); var reference = Paint.PhysicalGlyphs(expected);
        Paint.AssertPhysicalEquivalent(glyphs, reference);
        glyphs[0].XDip.Should().BeApproximately(reference[0].XDip, .001);
        glyphs[0].YDip.Should().BeApproximately(reference[0].YDip, .001);
    }

    private sealed record ExpectedPaint(Paint.PaintSnapshot Paint, Rect Caret);
    private static ExpectedPaint Expected(string draft, int? cursor = null)
    {
        using var literal = new Fixture("LEFT" + draft + "RIGHT", draft);
        var client = Client(literal.View); var offset = 4 + (cursor ?? draft.Length);
        client.Selection = new TextSelection(offset, offset); Layout(literal.View);
        client.Selection.Should().Be(new TextSelection(offset, offset));
        return new(Capture(literal.View), client.CursorRectangle);
    }
    private static void AssertPaint(DocumentView view, Paint.PaintSnapshot expected)
    {
        var actual = Capture(view); actual.Text.Should().Be(expected.Text);
        Paint.AssertPhysicalEquivalent(Paint.PhysicalGlyphs(actual), Paint.PhysicalGlyphs(expected));
    }
    private static Paint.PaintSnapshot Capture(DocumentView view)
    {
        var paint = Paint.Capture(view.Render);
        paint.Runs.Should().NotBeEmpty();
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
        private readonly string _temporary = Path.Combine(Path.GetTempPath(), "freew-preedit-boundaries-" + Guid.NewGuid().ToString("N"));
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
        public TextBox Other { get; } = new();
        private string InitialSource { get; }
        private DocumentCommittedStateSnapshot InitialState { get; }
        private List<DocumentCommittedTransition> Transitions { get; } = [];

        public Fixture(string text = SourceText, string selection = "target", Action<TextDocument>? configure = null)
        {
            _draftPath = Path.Combine(_temporary, "draft.docx");
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            var formatting = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
            Document.DefaultRun = formatting;
            Document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { new FreeW.Core.Model.Run(text, formatting) } });
            configure?.Invoke(Document);
            if (OperatingSystem.IsMacOS())
                Path.GetFullPath(_temporary).Should().StartWith("/Volumes/MacMini Work/Tmp/",
                    "the normal test controller must provide owned external TMPDIR");
            Directory.CreateDirectory(_temporary);
            try
            {
                File = new(new OpenDocumentEditingSession(Document), new DocumentPersistenceWorkflow(),
                    autosave: new(ports => new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(Path.Combine(_temporary, "recovery")),
                        "preedit-boundaries-" + Guid.NewGuid().ToString("N"))));
                View = new DocumentView(); View.AttachDocument(File.Editing);
                var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
                panel.Children.Add(View); Grid.SetRow(Other, 1); panel.Children.Add(Other);
                Window = new Window { Content = panel, Width = 900, Height = 800 };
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
            Snapshot(Document).Should().Be(InitialSource); Document.Paragraphs.Single().Runs.Should().Equal(_runs);
            File.Editing.GetCommittedState().Should().Be(InitialState); File.SavedIdentity.Should().Be(_saved);
            File.IsDirty.Should().BeFalse(); _changed.Should().Be(0); Transitions.Should().BeEmpty();
            View.CanUndo.Should().BeFalse(); View.CanRedo.Should().BeFalse();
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
