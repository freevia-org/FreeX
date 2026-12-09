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
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Consumer-side requirements only: these public calls do not exercise IAvnString marshalling
// or physical Cocoa input. Empty source legitimately paints no source glyphs; after insertion
// the existing nonempty physical-glyph recorder remains mandatory and unchanged.
public sealed class EmptyBodyCompositionTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession
        .GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyNativeSnapshotAndOrdinaryInsertRemainUsableAfterUndo(bool defaultEmptyRun) => Run(() =>
    {
        using var fixture = new Fixture(defaultEmptyRun);
        var originalRuns = fixture.Paragraph.Runs.ToArray();
        var originalState = fixture.Owner.GetCommittedState();
        AssertEmpty(fixture);
        var (client, initial) = Client(fixture.View);
        initial.Text.Should().BeEmpty(); initial.Selection.Should().Be(new TextCompositionRange(0, 0));
        initial.MarkedRange.Should().BeNull();
        var request = new TextCompositionRequest(initial.LeaseId, initial.Revision, 1,
            TextCompositionOperation.Insert, "Mac check", null, null);
        var result = client.ApplyComposition(request);
        result.Status.Should().Be(TextCompositionStatus.Handled);
        result.Effect.Should().Be(TextCompositionEffect.Committed);
        Layout(fixture.View); fixture.Paragraph.PlainText.Should().Be("Mac check");
        Paint.Capture(fixture.View.Render).Text.Should().Be("Mac check");
        fixture.Transitions.Should().ContainSingle(); fixture.View.CanUndo.Should().BeTrue();
        client.ApplyComposition(request).Effect.Should().Be(TextCompositionEffect.Committed);
        fixture.Transitions.Should().ContainSingle(); fixture.Paragraph.PlainText.Should().Be("Mac check");

        fixture.View.Undo(); Layout(fixture.View);
        AssertEmpty(fixture); fixture.Paragraph.Runs.Should().Equal(originalRuns);
        fixture.Owner.GetCommittedState().Identity.Should().Be(originalState.Identity);
        fixture.View.CanUndo.Should().BeFalse(); fixture.Transitions.Should().HaveCount(2);
        var (afterUndoClient, emptyAgain) = Client(fixture.View);
        emptyAgain.Text.Should().BeEmpty(); emptyAgain.Selection.Should().Be(new TextCompositionRange(0, 0));
        emptyAgain.MarkedRange.Should().BeNull();
        var next = afterUndoClient.ApplyComposition(new(emptyAgain.LeaseId, emptyAgain.Revision, 1,
            TextCompositionOperation.Insert, "c", null, null));
        next.Status.Should().Be(TextCompositionStatus.Handled); next.Effect.Should().Be(TextCompositionEffect.Committed);
        Layout(fixture.View); fixture.Paragraph.PlainText.Should().Be("c");
        Paint.Capture(fixture.View.Render).Text.Should().Be("c"); fixture.Transitions.Should().HaveCount(3);
        fixture.View.Undo(); Layout(fixture.View); AssertEmpty(fixture);
        fixture.Paragraph.Runs.Should().Equal(originalRuns);
        fixture.Owner.GetCommittedState().Identity.Should().Be(originalState.Identity);
        fixture.View.Redo(); Layout(fixture.View); fixture.Paragraph.PlainText.Should().Be("c");
        Paint.Capture(fixture.View.Render).Text.Should().Be("c"); fixture.Transitions.Should().HaveCount(5);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyClientGeometryUsesTheActualBlankCaret(bool defaultEmptyRun) => Run(() =>
    {
        using var fixture = new Fixture(defaultEmptyRun); AssertEmpty(fixture);
        var before = fixture.Owner.GetCommittedState(); var runs = fixture.Paragraph.Runs.ToArray();
        var (client, snapshot) = Client(fixture.View);
        var caret = Cursor(fixture.View);
        var geometry = client.GetCompositionGeometry(snapshot.LeaseId, snapshot.Revision, new(0, 0));
        geometry.Should().NotBeNull(); geometry!.ActualRange.Should().Be(new TextCompositionRange(0, 0));
        geometry.Rect.X.Should().BeApproximately(caret.X, .001);
        geometry.Rect.Y.Should().BeApproximately(caret.Y, .001);
        geometry.Rect.Width.Should().BeGreaterThan(0); geometry.Rect.Height.Should().BeGreaterThan(0);
        new[] { geometry.Rect.X, geometry.Rect.Y, geometry.Rect.Width, geometry.Rect.Height }
            .Should().OnlyContain(value => double.IsFinite(value));
        client.GetCompositionIndex(snapshot.LeaseId, snapshot.Revision, geometry.Rect.Center).Should().Be(0);
        var rectangle = geometry.Rect;
        foreach (var outside in new[]
        {
            new Point(rectangle.Left - 1, rectangle.Center.Y), new Point(rectangle.Right + 1, rectangle.Center.Y),
            new Point(rectangle.Center.X, rectangle.Top - 1), new Point(rectangle.Center.X, rectangle.Bottom + 1),
            new Point(double.NaN, rectangle.Center.Y), new Point(rectangle.Center.X, double.PositiveInfinity),
        }) client.GetCompositionIndex(snapshot.LeaseId, snapshot.Revision, outside).Should().BeNull();
        client.GetCompositionIndex(snapshot.LeaseId + 1, snapshot.Revision, rectangle.Center).Should().BeNull();
        client.GetCompositionIndex(snapshot.LeaseId, snapshot.Revision + 1, rectangle.Center).Should().BeNull();
        fixture.Paragraph.Runs.Should().Equal(runs); fixture.Owner.GetCommittedState().Should().Be(before);
        fixture.Transitions.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task RepairingTheActiveEmptyRunDoesNotAdmitAnotherUnmappedParagraph() => Run(() =>
    {
        var unrelated = new Paragraph(); var unrelatedRun = new global::FreeW.Core.Model.Run(string.Empty);
        unrelated.Runs.Add(unrelatedRun);
        using var fixture = new Fixture(true, document => document.Blocks.Add(unrelated));
        var before = fixture.Owner.GetCommittedState(); var activeRun = fixture.Paragraph.Runs.Single();
        AssertEmpty(fixture);
        (BaseClient(fixture.View) is ITextCompositionClient).Should().BeFalse(
            "the separately dropped empty run is not the admitted composition source");
        fixture.Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(activeRun);
        unrelated.Runs.Should().ContainSingle().Which.Should().BeSameAs(unrelatedRun);
        fixture.Paragraph.PlainText.Should().BeEmpty(); unrelated.PlainText.Should().BeEmpty();
        fixture.Owner.GetCommittedState().Should().Be(before);
        fixture.Transitions.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task UnsupportedEmptyStyledAndAtomicRunsDoNotGainCompositionAuthority() => Run(() =>
    {
        foreach (var run in new[]
        {
            new global::FreeW.Core.Model.Run(string.Empty) { StyleId = "Strong" },
            global::FreeW.Core.Model.Run.PageBreak(),
        })
        {
            using var fixture = new Fixture(false, document =>
            {
                if (run.StyleId is { } styleId)
                    document.Styles[styleId] = new DocumentStyle { Id = styleId, Name = styleId, Type = StyleType.Character };
                ((Paragraph)document.Blocks[0]).Runs.Add(run);
            });
            var before = fixture.Owner.GetCommittedState();
            var request = new TextInputMethodClientRequestedEventArgs
                { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
            fixture.View.RaiseEvent(request);
            (request.Client is ITextCompositionClient).Should().BeFalse();
            fixture.Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            fixture.Paragraph.PlainText.Should().BeEmpty();
            fixture.Owner.GetCommittedState().Should().Be(before);
            fixture.Transitions.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse();
        }
    });

    private static TextInputMethodClient BaseClient(DocumentView view)
    {
        var request = new TextInputMethodClientRequestedEventArgs
            { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        view.RaiseEvent(request); request.Client.Should().NotBeNull();
        return request.Client!;
    }

    private static (ITextCompositionClient Client, TextCompositionSnapshot Snapshot) Client(DocumentView view)
    {
        var basic = BaseClient(view); basic.Should().BeAssignableTo<ITextCompositionClient>();
        var client = (ITextCompositionClient)basic;
        var snapshot = client.GetCompositionSnapshot(); snapshot.Should().NotBeNull();
        return (client, snapshot!);
    }

    private static Rect Cursor(DocumentView view)
    {
        var caret = BaseClient(view).CursorRectangle;
        caret.X.Should().BeApproximately(view.CaretLeft, .001);
        caret.Y.Should().BeApproximately(view.CaretTop, .001);
        new[] { caret.X, caret.Y, caret.Width, caret.Height }.Should().OnlyContain(value => double.IsFinite(value));
        return caret;
    }

    private static void AssertEmpty(Fixture fixture)
    {
        fixture.Paragraph.PlainText.Should().BeEmpty(); fixture.View.SelectedText.Should().BeEmpty();
        // Observe actual drawing callbacks, without calling the nonempty-only Paint.Capture.
        var text = new List<string>();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is { } glyph && node.Foreground is ISolidColorBrush brush
                && brush.Color == Paint.TextColor) text.Add(glyph.Characters.Span.ToString());
        }))
        {
            var drawing = new DrawingGroup(); using var context = drawing.Open(); fixture.View.Render(context);
        }
        string.Concat(text).Should().BeEmpty();
        var caret = Cursor(fixture.View);
        caret.Width.Should().BeGreaterThan(0); caret.Height.Should().BeGreaterThan(0);
    }

    private static void Layout(DocumentView view)
    { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }

    private sealed class Fixture : IDisposable
    {
        public Paragraph Paragraph { get; }
        public OpenDocumentEditingSession Owner { get; }
        public DocumentView View { get; }
        private readonly Window _window;
        private readonly IDisposable _observe;
        public List<DocumentCommittedTransition> Transitions { get; } = [];
        public Fixture(bool defaultEmptyRun, Action<TextDocument>? configure = null)
        {
            var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear();
            document.DefaultRun = DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
            Paragraph = new Paragraph { StyleId = "Normal" };
            if (defaultEmptyRun) Paragraph.Runs.Add(new(string.Empty));
            document.Blocks.Add(Paragraph); configure?.Invoke(document); Owner = new(document);
            // Single-letter follow-up isolates empty storage admission; normal AutoCorrect parity
            // is independently covered by the existing composition49 suite.
            View = new DocumentView { AutoCorrectEnabled = false }; View.AttachDocument(Owner);
            _window = new Window { Content = View, Width = 900, Height = 800 };
            try
            {
                _window.Show(); Layout(View); View.Focus().Should().BeTrue();
                _observe = Owner.ObserveCommittedTransitions(Transitions.Add, _ => { });
            }
            catch
            {
                _window.Close(); View.Dispose(); Owner.Dispose(); throw;
            }
        }
        public void Dispose()
        {
            try { _window.Close(); View.Dispose(); }
            finally { _observe.Dispose(); Owner.Dispose(); }
        }
    }
}
