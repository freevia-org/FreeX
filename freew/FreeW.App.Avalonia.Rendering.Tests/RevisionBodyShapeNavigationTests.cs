using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using ModelGroup = FreeW.Core.Model.DrawingGroup;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class RevisionBodyShapeNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("direct")]
    [InlineData("inline")]
    [InlineData("rotated")]
    [InlineData("text90")]
    [InlineData("text270")]
    [InlineData("group")]
    [InlineData("nested-group")]
    public Task ComponentPlacesExactShapeAndPublicGeometryMatchesTheActualPainter(string kind) => Run(() =>
    {
        using var fixture = new Fixture(kind); var view = fixture.View;
        var entry = RevisionList.Enumerate(fixture.Document).Single();
        var packet = RevisionList.ResolveNavigationTarget(fixture.Document, entry); packet.Should().NotBeNull();
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var changed = 0;
        fixture.Owner.Changed += () => changed++;
        var away = new Point(view.CaretLeft, view.CaretTop);
        view.TryNavigateRevisionBodyShape(packet!).Should().BeTrue();
        Layout(view);
        view.ShapeTextCaretInfo.Should().NotBeNull();
        view.ShapeTextCaretInfo!.Value.TextParagraphIndex.Should().Be(0);
        view.ShapeTextCaretInfo!.Value.TextRunIndex.Should().Be(0); view.ShapeTextCaretInfo!.Value.Offset.Should().Be(0);
        view.CurrentParagraphStyleId.Should().Be("ShapeTarget");
        var caret = PaintCaret(view);
        view.CaretLeft.Should().BeApproximately(caret.Left, 0.000001);
        view.CaretTop.Should().BeApproximately(caret.Top, 0.000001);
        (Math.Abs(caret.Left - away.X) + Math.Abs(caret.Top - away.Y)).Should().BeGreaterThan(1);
        caret.Width.Should().BeGreaterThan(0); caret.Height.Should().BeGreaterThan(0);
        Snapshot(fixture.Document).Should().Be(before);
        fixture.Owner.GetCommittedState().Should().Be(state); changed.Should().Be(0);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        fixture.Shape.TextParagraphs.Single().Should().BeSameAs(fixture.Target);
        fixture.Target.Runs.Single().Should().BeSameAs(fixture.SourceRun);
    });

    [Fact]
    public Task ViewingDoesNotRequireAvailableCommittedState() => Run(() =>
    {
        using var fixture = new Fixture("direct");
        var packet = RevisionList.ResolveNavigationTarget(fixture.Document, RevisionList.Enumerate(fixture.Document).Single());
        packet.Should().NotBeNull(); fixture.Owner.RecordUnprovenExternalMutation();
        var before = fixture.Owner.GetCommittedState();
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        fixture.View.TryNavigateRevisionBodyShape(packet!).Should().BeTrue();
        fixture.Owner.GetCommittedState().Should().Be(before);
        var caret = PaintCaret(fixture.View);
        fixture.View.CaretLeft.Should().BeApproximately(caret.Left, 0.000001);
        fixture.View.CaretTop.Should().BeApproximately(caret.Top, 0.000001);
    });

    [Theory]
    [InlineData("anchor")]
    [InlineData("paragraph")]
    [InlineData("lease")]
    public Task StaleSourceOrRetiredLeaseRefusesWithoutSelectionOrSourceRepair(string damage) => Run(() =>
    {
        using var fixture = new Fixture("direct"); var view = fixture.View;
        var packet = RevisionList.ResolveNavigationTarget(fixture.Document, RevisionList.Enumerate(fixture.Document).Single()); packet.Should().NotBeNull();
        if (damage == "anchor") fixture.Anchor.Runs[1] = ModelRun.FromShape(fixture.Shape);
        if (damage == "paragraph") fixture.Shape.TextParagraphs[0] = Text("TARGET", "ShapeTarget");
        if (damage == "lease") fixture.Owner.Dispose();
        // Raw fixture replacements are deliberately outside the bus; they grant no saved-state claim.
        var before = Snapshot(fixture.Document); var caret = (view.CaretLeft, view.CaretTop); var shapeCaret = view.ShapeTextCaretInfo;
        view.TryNavigateRevisionBodyShape(packet!).Should().BeFalse();
        Snapshot(fixture.Document).Should().Be(before); view.ShapeTextCaretInfo.Should().Be(shapeCaret);
        (view.CaretLeft, view.CaretTop).Should().Be(caret); view.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task ReentrantCaretObserverCannotLeaveSuccessOnAReplacementViewBinding() => Run(() =>
    {
        using var fixture = new Fixture("direct"); var view = fixture.View;
        var packet = RevisionList.ResolveNavigationTarget(fixture.Document, RevisionList.Enumerate(fixture.Document).Single()); packet.Should().NotBeNull();
        var replacement = DocumentEmbeddedFontTests.Document(); replacement.Blocks.Clear(); replacement.Blocks.Add(Text("replacement", "Normal"));
        using var replacementOwner = new OpenDocumentEditingSession(replacement);
        var reached = false;
        void Rebind()
        {
            if (reached) return; reached = true; view.AttachDocument(replacementOwner);
        }
        view.CaretMoved += Rebind;
        try { view.TryNavigateRevisionBodyShape(packet!).Should().BeFalse(); }
        finally { view.CaretMoved -= Rebind; }
        reached.Should().BeTrue(); view.Document.Should().BeSameAs(replacement);
        view.ShapeTextCaretInfo.Should().BeNull(); fixture.Target.Runs.Single().Should().BeSameAs(fixture.SourceRun);
        fixture.SourceRun.Revision.Should().Be(RevisionKind.Inserted);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("direct")]
    [InlineData("group")]
    public Task ReadOnlyShapeCanBeViewedButOrdinaryTextInputRemainsDenied(string kind) => Run(() =>
    {
        using var fixture = new Fixture(kind, readOnly: true); var view = fixture.View;
        var protection = fixture.Document.Protection;
        protection.Mode.Should().Be(ProtectionMode.ReadOnly); view.IsEditingLocked.Should().BeTrue();
        var entry = RevisionList.Enumerate(fixture.Document).Single();
        var packet = RevisionList.ResolveNavigationTarget(fixture.Document, entry); packet.Should().NotBeNull();
        var before = Snapshot(fixture.Document); var state = fixture.Owner.GetCommittedState(); var changed = 0;
        var receipts = new List<DocumentCommittedTransition>();
        fixture.Owner.Changed += () => changed++;
        using var observer = fixture.Owner.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        view.TryNavigateRevisionBodyShape(packet!).Should().BeTrue(); Layout(view);
        view.IsEditingLocked.Should().BeTrue();
        var caret = PaintCaret(view);
        view.CaretLeft.Should().BeApproximately(caret.Left, 0.000001);
        view.CaretTop.Should().BeApproximately(caret.Top, 0.000001);
        Snapshot(fixture.Document).Should().Be(before); fixture.Owner.GetCommittedState().Should().Be(state);
        var shapeCaret = view.ShapeTextCaretInfo; shapeCaret.Should().NotBeNull();
        var input = new global::Avalonia.Input.TextInputEventArgs
        { RoutedEvent = global::Avalonia.Input.InputElement.TextInputEvent, Text = "BLOCKED" };
        view.RaiseEvent(input); input.Handled.Should().BeTrue();
        Snapshot(fixture.Document).Should().Be(before); fixture.Owner.GetCommittedState().Should().Be(state);
        fixture.Document.Protection.Should().BeSameAs(protection); view.IsEditingLocked.Should().BeTrue();
        view.ShapeTextCaretInfo.Should().Be(shapeCaret); changed.Should().Be(0); receipts.Should().BeEmpty();
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        fixture.Shape.TextParagraphs.Single().Should().BeSameAs(fixture.Target);
        fixture.Target.Runs.Single().Should().BeSameAs(fixture.SourceRun);
        var afterInputCaret = PaintCaret(view);
        view.CaretLeft.Should().BeApproximately(afterInputCaret.Left, 0.000001);
        view.CaretTop.Should().BeApproximately(afterInputCaret.Top, 0.000001);
    });

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal OpenDocumentEditingSession Owner { get; }
        internal DocumentView View { get; }
        internal Window Window { get; }
        internal Paragraph Target { get; }
        internal ModelRun SourceRun { get; }
        internal Shape Shape { get; }
        internal Paragraph Anchor { get; }
        internal Fixture(string kind, bool readOnly = false)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear();
            Document.Styles["ShapeTarget"] = new DocumentStyle { Id = "ShapeTarget", Name = "Shape target", Run = DocumentEmbeddedFontTests.Formatting() };
            Target = Text("TARGET", "ShapeTarget"); SourceRun = Target.Runs.Single();
            Shape = new Shape(ShapeKind.TextBox, 220, 80, "#FFFFFF")
            {
                Placement = kind == "inline" ? null : new FloatingPlacement { Wrapping = ImageWrapping.InFront,
                    HorizontalOffsetPt = 75, VerticalOffsetPt = 90 },
                RotationAngle = kind == "rotated" ? 27 : 0,
                TextDirection = kind == "text90" ? ShapeTextDirection.Rotate90
                    : kind == "text270" ? ShapeTextDirection.Rotate270 : ShapeTextDirection.Horizontal,
            };
            Shape.TextParagraphs.Add(Target); Anchor = Text("anchor", "Normal");
            if (kind is "group" or "nested-group")
            {
                Target.ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review", "2026-01-01T00:00:00Z");
                var group = Group(Shape);
                if (kind == "nested-group") group = Group(group);
                group.RotationAngle = 19; group.FlipH = true; Anchor.Runs.Add(ModelRun.FromDrawingGroup(group));
            }
            else
            {
                SourceRun.Revision = RevisionKind.Inserted; SourceRun.RevisionAuthor = "Review";
                SourceRun.RevisionDateXml = "2026-01-01T00:00:00Z"; Anchor.Runs.Add(ModelRun.FromShape(Shape));
            }
            Document.Blocks.Add(Text("before", "Normal")); Document.Blocks.Add(Anchor); Document.Blocks.Add(Text("AWAY", "Normal"));
            if (readOnly) Document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
            Owner = new OpenDocumentEditingSession(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 };
            Window.Show(); Layout(View); View.Focus().Should().BeTrue(); View.FindNext("AWAY").Should().BeTrue();
            var args = new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Left };
            View.RaiseEvent(args); args.Handled.Should().BeTrue(); Layout(View);
        }
        public void Dispose() { Window.Close(); View.Dispose(); Owner.Dispose(); }
    }

    private static ModelGroup Group(object target)
    {
        var group = new ModelGroup { WidthPt = 360, HeightPt = 200,
            Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront, HorizontalOffsetPt = 75, VerticalOffsetPt = 90 } };
        group.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20, "#FFFFFF")); group.Children.Add(target);
        group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 10)); return group;
    }
    private static Paragraph Text(string text, string style) => new() { StyleId = style,
        Runs = { new ModelRun(text, DocumentEmbeddedFontTests.Formatting()) } };
    private static string Snapshot(TextDocument document) => DocumentEmbeddedFontTests.Hash(System.Text.Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { body = document.Blocks.Cast<Paragraph>().ToArray(), document.Styles,
            document.DefaultRun, document.DefaultParagraph, document.Page, document.Properties, document.TrackRevisions,
            font = DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(document, false).ToArray()) }, new JsonSerializerOptions { IncludeFields = true })));
    private static Rect PaintCaret(DocumentView view)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        return Rectangles(drawing, Matrix.Identity).Should().ContainSingle("one normal focused shape caret must actually paint").Which;
    }
    private static IEnumerable<Rect> Rectangles(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var rect in Rectangles(nested, transform)) yield return rect;
            else if (drawing is GeometryDrawing { Geometry: { } geometry, Pen: null, Brush: ISolidColorBrush brush }
                && brush.Color == Colors.Black) yield return geometry.Bounds.TransformToAABB(transform);
    }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
