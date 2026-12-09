using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using ModelGroup = FreeW.Core.Model.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapeSelectionSourceTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public Task SelectionQueriesAndPlainPasteUseTheActualTextboxSourceAndRespectReadOnly(bool grouped, bool readOnly) => Run(() =>
    {
        using var fixture = new Fixture(grouped, readOnly);
        var view = fixture.View;
        var before = fixture.Owner.GetCommittedState();
        var sourceRuns = fixture.Target.Runs.ToArray();
        var changed = 0;
        fixture.Owner.Changed += () => changed++;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance.SourceTarget, 0, 0, 1).Should().BeTrue();
        Press(view, Key.Right, KeyModifiers.Shift);

        var snapshot = view.GetSelectionRichSnapshot();
        snapshot.Document.Should().BeSameAs(fixture.Document);
        var range = snapshot.Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(fixture.Target);
        range.StartOffset.Should().Be(1); range.EndOffset.Should().Be(2);
        range.IncludesParagraphMark.Should().BeFalse(); view.SelectedText.Should().Be("B");
        view.ShapeTextCaretInfo.Should().BeNull();
        view.HasUnsupportedRichDisplaySelection().Should().BeTrue("source queries do not enable rich clipboard mutation");
        view.CanOpenFontDialogForCurrentTextTarget().Should().Be(!readOnly);
        view.CurrentParagraphStyleId.Should().Be("Target");
        // The editable selected character route is covered by the general-font suite. This
        // query/plain-paste control retains the genuine read-only execution refusal.
        if (readOnly) view.ToggleBold();
        fixture.Owner.GetCommittedState().Should().Be(before); changed.Should().Be(0);
        if (readOnly)
            view.PastePlainText("BLOCKED").Should().BeFalse();
        else
        {
            view.PastePlainText("EDITED").Should().BeTrue();
            fixture.Target.PlainText.Should().Be("AEDITEDCD"); fixture.Body.PlainText.Should().Be("BODY");
            fixture.Owner.GetCommittedState().Identity.Should().NotBe(before.Identity);
            view.CanUndo.Should().BeTrue(); changed.Should().Be(1);
            view.Undo(); Layout(view);
            fixture.Owner.GetCommittedState().Identity.Should().Be(before.Identity);
            view.SelectedText.Should().Be("B"); changed.Should().Be(2);
        }
        fixture.Target.Runs.Should().Equal(sourceRuns);
        fixture.Target.PlainText.Should().Be("ABCD"); fixture.Body.PlainText.Should().Be("BODY");
        fixture.Owner.GetCommittedState().Identity.Should().Be(before.Identity);
        if (readOnly) { fixture.Owner.GetCommittedState().Should().Be(before); changed.Should().Be(0); }
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().Be(!readOnly);
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task AReplacedTextboxParagraphCannotFallBackToDormantBodySelection(bool grouped) => Run(() =>
    {
        using var fixture = new Fixture(grouped, false);
        var view = fixture.View;
        view.PlaceCaretInHeaderFooterShape(fixture.Instance.SourceTarget, 0, 0, 1).Should().BeTrue();
        Press(view, Key.Right, KeyModifiers.Shift);
        view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(fixture.Target);
        var foreign = new Paragraph("ABCD"); fixture.Shape.TextParagraphs[0] = foreign;
        var before = fixture.Owner.GetCommittedState();

        view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        view.SelectedText.Should().BeEmpty(); view.HasUnsupportedRichDisplaySelection().Should().BeTrue();
        fixture.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(foreign);
        fixture.Body.PlainText.Should().Be("BODY"); fixture.Target.PlainText.Should().Be("ABCD");
        fixture.Owner.GetCommittedState().Should().Be(before); view.CanUndo.Should().BeFalse();
    });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal Paragraph Body { get; }
        internal Paragraph Target { get; }
        internal Shape Shape { get; }
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; }
        private Window Window { get; }
        internal DocumentView.HeaderFooterShapeRenderInstance Instance => View.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, Shape));
        internal Fixture(bool grouped, bool readOnly)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear();
            Body = new Paragraph("BODY"); Document.Blocks.Add(Body);
            Target = new Paragraph { StyleId = "Target", Runs = { new FreeW.Core.Model.Run("ABCD", DocumentEmbeddedFontTests.Formatting()) } };
            Shape = new Shape(ShapeKind.TextBox, 220, 90); Shape.TextParagraphs.Add(Target);
            FreeW.Core.Model.Run drawing;
            if (grouped)
            {
                var group = new ModelGroup { WidthPt = 260, HeightPt = 110 };
                group.Children.Add(Shape); group.ChildOffsets.Add((0, 0));
                group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12)); group.ChildOffsets.Add((240, 0));
                drawing = FreeW.Core.Model.Run.FromDrawingGroup(group);
            }
            else drawing = FreeW.Core.Model.Run.FromShape(Shape);
            var anchor = new Paragraph(); anchor.Runs.Add(drawing);
            Document.Header = new HeaderFooter { Paragraphs = { anchor } };
            if (readOnly) Document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 }; Window.Show();
            Layout(View); View.Focus().Should().BeTrue();
            View.FindNext("BODY").Should().BeTrue();
        }
        public void Dispose() { Window.Close(); View.Dispose(); Owner.Dispose(); }
    }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
    private static void Press(DocumentView view, Key key, KeyModifiers modifiers)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
        view.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(view);
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
