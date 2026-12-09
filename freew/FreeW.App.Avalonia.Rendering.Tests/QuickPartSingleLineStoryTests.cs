using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class QuickPartSingleLineStoryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("note")]
    [InlineData("cell")]
    [InlineData("body-shape")]
    [InlineData("header-shape")]
    public Task AcceptedSingleLineUsesTheActualStoryAndOneCanonicalHistoryGesture(string surface) => Run(() =>
    {
        using var fixture = new Fixture(surface);
        var view = fixture.View; var original = fixture.CurrentParagraph; var runs = original.Runs.ToArray();
        var initial = fixture.Owner.GetCommittedState();
        if (surface == "note")
        {
            Press(view, Key.End);
            var target = view.CaptureNamedStyleTarget(); target.Should().NotBeNull();
            view.ApplyNamedStyle(target!, "Strong").Should().Be("Strong");
            fixture.CurrentParagraph.PlainText.Should().Be("TARGET"); view.CanUndo.Should().BeFalse();
        }
        var invocation = view.CaptureQuickPartSingleLineInsertion(); invocation.Should().NotBeNull();
        var text = surface == "note" ? " more" : "fresh literal";
        var expected = surface == "note" ? "TARGET more" : text;
        var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        var observedBeforeUndo = string.Empty;
        using var observe = fixture.Owner.ObserveCommittedTransitions(change =>
        {
            transitions.Add(change);
            if (surface == "body-shape" && change.Kind == DocumentCommittedTransitionKind.HistoryCommit)
            {
                observedBeforeUndo = fixture.CurrentParagraph.PlainText;
                fixture.Body.Undo(); // Accepted outcome must survive an observer Undo after Apply.
            }
        }, faults.Add);
        view.TryInsertQuickPartSingleLine(invocation!, text).Should().BeTrue(); Layout(view);
        fixture.BodyTrap.PlainText.Should().Be("BODY_TRAP");
        if (surface == "body-shape")
        {
            observedBeforeUndo.Should().Be(expected); fixture.CurrentParagraph.Should().BeSameAs(original);
            fixture.CurrentParagraph.Runs.Should().Equal(runs);
            fixture.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
            transitions.Select(c => c.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo);
            view.CanRedo.Should().BeTrue(); view.Redo(); Layout(view);
        }
        fixture.CurrentParagraph.PlainText.Should().Be(expected);
        if (surface == "note")
            fixture.CurrentParagraph.Runs.Where(r => r.Text.Contains("more", StringComparison.Ordinal))
                .Should().NotBeEmpty().And.OnlyContain(r => r.StyleId == "Strong");
        var accepted = fixture.Owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
        faults.Should().BeEmpty();
        view.Undo(); Layout(view);
        fixture.CurrentParagraph.Should().BeSameAs(original); fixture.CurrentParagraph.Runs.Should().Equal(runs);
        fixture.CurrentParagraph.PlainText.Should().Be("TARGET");
        fixture.Owner.GetCommittedState().Identity.Should().Be(initial.Identity); view.CanUndo.Should().BeFalse();
        view.Redo(); Layout(view); fixture.CurrentParagraph.PlainText.Should().Be(expected);
        fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.BodyTrap.PlainText.Should().Be("BODY_TRAP"); faults.Should().BeEmpty();
        transitions.Count(c => c.Kind == DocumentCommittedTransitionKind.HistoryCommit).Should().Be(1);
    });

    [Fact]
    public Task AtomicNoteSelectionRefusesWithoutClaimingSuccessOrBorrowingBody() => Run(() =>
    {
        using var fixture = new Fixture("note", atomic: true);
        var view = fixture.View; var paragraph = fixture.CurrentParagraph; var runs = paragraph.Runs.ToArray();
        view.SelectAllText(); view.SelectedText.Should().NotBeNullOrEmpty();
        var invocation = view.CaptureQuickPartSingleLineInsertion(); invocation.Should().NotBeNull();
        var initial = fixture.Owner.GetCommittedState(); var changes = 0;
        fixture.Owner.Changed += () => changes++;
        view.TryInsertQuickPartSingleLine(invocation!, "replacement").Should().BeFalse();
        paragraph.PlainText.Should().Be("TARGET"); paragraph.Runs.Should().Equal(runs);
        paragraph.Runs[0].FieldKind.Should().Be(RunFieldKind.Date);
        fixture.BodyTrap.PlainText.Should().Be("BODY_TRAP"); fixture.Owner.GetCommittedState().Should().Be(initial);
        view.CanUndo.Should().BeFalse(); changes.Should().Be(0);
    });

    [Theory]
    [InlineData("selection")]
    [InlineData("pending")]
    public Task CapturedStoryCannotBorrowLaterSelectionOrPendingFormatting(string change) => Run(() =>
    {
        using var fixture = new Fixture("note"); var view = fixture.View;
        Press(view, Key.End); var invocation = view.CaptureQuickPartSingleLineInsertion(); invocation.Should().NotBeNull();
        var stamp = view.CaptureClipboardSelectionStamp();
        if (change == "selection") Press(view, Key.Left);
        else
        {
            view.ToggleBold();
            view.MatchesClipboardSelectionStamp(stamp).Should().BeTrue("the old clipboard stamp alone does not capture pending formatting");
        }
        var initial = fixture.Owner.GetCommittedState(); var original = fixture.CurrentParagraph.Runs.ToArray();
        view.TryInsertQuickPartSingleLine(invocation!, "not accepted").Should().BeFalse();
        fixture.CurrentParagraph.PlainText.Should().Be("TARGET"); fixture.CurrentParagraph.Runs.Should().Equal(original);
        fixture.BodyTrap.PlainText.Should().Be("BODY_TRAP"); fixture.Owner.GetCommittedState().Should().Be(initial);
        view.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData("cell")]
    [InlineData("body-shape")]
    public Task OriginalLiteralOwnerRefusesALateContentLockWithoutPredeleteOrHistory(string surface) => Run(() =>
    {
        using var fixture = new Fixture(surface); var view = fixture.View;
        var paragraph = fixture.CurrentParagraph; var runs = paragraph.Runs.ToArray();
        var invocation = view.CaptureQuickPartSingleLineInsertion(); invocation.Should().NotBeNull();
        var locked = new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        runs[0].Control = locked;
        var initial = fixture.Owner.GetCommittedState(); var changes = 0; fixture.Owner.Changed += () => changes++;
        view.TryInsertQuickPartSingleLine(invocation!, "refused").Should().BeFalse();
        fixture.CurrentParagraph.Should().BeSameAs(paragraph); paragraph.Runs.Should().Equal(runs);
        paragraph.Runs[0].Control.Should().BeSameAs(locked); paragraph.PlainText.Should().Be("TARGET");
        fixture.BodyTrap.PlainText.Should().Be("BODY_TRAP"); fixture.Owner.GetCommittedState().Should().Be(initial);
        changes.Should().Be(0); view.CanUndo.Should().BeFalse();
    });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal Paragraph BodyTrap { get; }
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView Body { get; }
        internal DocumentView View { get; }
        private readonly Window _window;
        private readonly Paragraph _original;
        private readonly TableCell? _cell;
        private readonly Shape? _shape;
        internal Paragraph CurrentParagraph => _cell?.Paragraphs[0] ?? _shape?.TextParagraphs[0] ?? _original;
        internal Fixture(string surface, bool atomic = false)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear();
            Document.Styles["Strong"] = BuiltInStyles.Find("Strong")!.Create();
            Document.Blocks.Add(BodyTrap = new Paragraph("BODY_TRAP"));
            _original = new Paragraph { Runs = { new ModelRun("TARGET", DocumentEmbeddedFontTests.Formatting())
                { FieldKind = atomic ? RunFieldKind.Date : RunFieldKind.None } } };
            if (surface == "note")
            {
                Document.Footnotes[7] = new Footnote(7) { Content = { _original } };
                Document.Blocks.Add(new Paragraph { Runs = { ModelRun.FootnoteReference(7) } });
            }
            else if (surface == "cell")
            {
                var table = Table.Create(1, 1); _cell = table.Rows[0].Cells[0];
                _cell.Paragraphs.Clear(); _cell.Paragraphs.Add(_original); Document.Blocks.Add(table);
            }
            else
            {
                _shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF")
                { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 15, VerticalOffsetPt = 25 } };
                _shape.TextParagraphs.Add(_original);
                var anchor = new Paragraph { Runs = { new ModelRun("ANCHOR"), new ModelRun(_shape.PlainText) { Shape = _shape } } };
                if (surface == "body-shape") Document.Blocks.Add(anchor);
                else Document.FinalSectionHeadersFooters.Header = new HeaderFooter { Paragraphs = { anchor } };
            }
            Owner = new OpenDocumentEditingSession(Document); Body = new DocumentView(); Body.AttachDocument(Owner); Layout(Body);
            Body.FindNext("BODY_TRAP").Should().BeTrue();
            if (surface == "note") { View = new DocumentView(); View.AttachNoteDocument(new TextDocument(), Owner, 7, true, "1"); }
            else View = Body;
            _window = new Window { Content = View, Width = 900, Height = 800 }; _window.Show(); Layout(View);
            if (surface == "body-shape") { View.SelectFloating(1, 1); View.EnterSelectedShapeTextEditing().Should().BeTrue(); View.SelectAllText(); }
            else if (surface == "header-shape")
            {
                var instance = View.HeaderFooterShapeRenderInstances.Single(i => ReferenceEquals(i.SourceTarget.Shape, _shape));
                View.PlaceCaretInHeaderFooterShape(instance.SourceTarget, instance.PhysicalPageIndex, 0, 0).Should().BeTrue(); View.SelectAllText();
            }
            else if (!atomic) View.FindNext("TARGET").Should().BeTrue();
            Layout(View);
        }
        public void Dispose() { _window.Close(); if (!ReferenceEquals(View, Body)) View.Dispose(); Body.Dispose(); Owner.Dispose(); }
    }

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
    private static void Press(DocumentView view, Key key)
    { var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }; view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view); }
}
