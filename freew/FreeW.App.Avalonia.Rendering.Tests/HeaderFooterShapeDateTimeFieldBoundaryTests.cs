using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapeDateTimeFieldBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, "tracking")]
    [InlineData(true, "tracking")]
    [InlineData(false, "track-only")]
    [InlineData(true, "track-only")]
    [InlineData(false, "read-only")]
    [InlineData(true, "read-only")]
    [InlineData(false, "final")]
    [InlineData(true, "final")]
    [InlineData(false, "locked")]
    [InlineData(true, "locked")]
    [InlineData(false, "stale-owner")]
    [InlineData(true, "stale-owner")]
    [InlineData(false, "spanning-field")]
    [InlineData(true, "spanning-field")]
    [InlineData(false, "nested-gesture")]
    [InlineData(true, "nested-gesture")]
    public Task RefusedTextboxFieldCannotMutateDormantBodyOrCreateHistory(bool grouped, string refusal) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph { Runs = { new ModelRun("BODY_TRAP", DocumentEmbeddedFontTests.Formatting()) } };
        document.Blocks.Add(body);
        var paragraph = new Paragraph { Runs = { new ModelRun("TARGET", DocumentEmbeddedFontTests.Formatting()) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF"); shape.TextParagraphs.Add(paragraph);
        var group = new DrawingGroup { WidthPt = 260, HeightPt = 120 };
        group.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12, "#FFFFFF")); group.Children.Add(shape);
        group.ChildOffsets.Add((0, 0)); group.ChildOffsets.Add((20, 5));
        var drawing = grouped ? ModelRun.FromDrawingGroup(group) : ModelRun.FromShape(shape);
        var anchor = new Paragraph { Runs = { new ModelRun("ANCHOR"), drawing } };
        var story = new HeaderFooter { Paragraphs = { anchor } };
        if (grouped) document.Footer = story; else document.Header = story;
        using var owner = new OpenDocumentEditingSession(document); using var view = new DocumentView(); view.AttachDocument(owner);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); Layout(); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue();
            var instance = view.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, shape));
            view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 3).Should().BeTrue();
            view.HeaderFooterShapeCaretInfo!.Value.SourceTarget.Shape.Should().BeSameAs(shape);
            view.CanUndo.Should().BeFalse();
            switch (refusal)
            {
                case "tracking": document.TrackRevisions = true; break;
                case "track-only": document.Protection = new(ProtectionMode.TrackChangesOnly); break;
                case "read-only": document.Protection = new(ProtectionMode.ReadOnly); break;
                case "final": document.MarkedAsFinal = true; break;
                case "locked": paragraph.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked); break;
                case "stale-owner":
                    var replacement = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF");
                    replacement.TextParagraphs.Add(DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve));
                    if (grouped) group.Children[1] = replacement; else drawing.Shape = replacement;
                    instance.SourceTarget.IsCurrent.Should().BeFalse(); break;
                case "spanning-field":
                    paragraph.SpanningFieldStart = paragraph.SpanningFieldOwner = new ComplexField(" IF 1 = 1 ");
                    paragraph.EndsSpanningField = true; break;
                case "nested-gesture":
                    var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                    view.RaiseEvent(key); key.Handled.Should().BeTrue(); view.SelectedText.Should().Be("G"); break;
                default: throw new InvalidOperationException("Unknown fixture policy.");
            }
            // Intentional policy/owner mutation precedes the baseline. The rejected operation
            // must preserve both the current graph and the detached original textbox.
            var bodyBefore = JsonSerializer.Serialize(body); var before = Snapshot(); var state = owner.GetCommittedState(); var detached = JsonSerializer.Serialize(shape);
            var transitions = new List<DocumentCommittedTransition>();
            using var observer = owner.ObserveCommittedTransitions(transitions.Add, fault => throw fault.Exception);
            if (refusal == "nested-gesture")
                view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Outer Font Gesture",
                    () => view.InsertComplexField("DATE \\@ \"yyyy-MM-dd\"", "2040-01-02")).Should().BeTrue();
            else view.InsertComplexField("DATE \\@ \"yyyy-MM-dd\"", "2040-01-02");
            JsonSerializer.Serialize(body).Should().Be(bodyBefore);
            Snapshot().Should().Be(before); JsonSerializer.Serialize(shape).Should().Be(detached);
            owner.GetCommittedState().Should().Be(state); transitions.Should().BeEmpty();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }

        void Layout() { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
        string Snapshot() => JsonSerializer.Serialize(new { document.Blocks, document.Header, document.Footer,
            styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph,
            document.TrackRevisions, document.Protection, document.MarkedAsFinal });
    }, CancellationToken.None);
}
