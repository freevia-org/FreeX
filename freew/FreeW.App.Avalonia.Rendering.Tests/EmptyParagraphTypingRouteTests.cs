using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Fresh-source and explicit-pending controls through public input and paint; no test hooks.</summary>
public sealed class EmptyParagraphTypingRouteTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly RunFormatting Stale = DocumentEmbeddedFontTests.Formatting();
    private static readonly RunFormatting Mark = Stale with
    {
        FontSizePt = 20, ColorHex = "#7632A4", LanguageTag = "en-GB", NoProof = true,
        KerningMinSizePt = 0, TextEffects = new RunTextEffects().WithContextualAlternates(true)
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ExplicitOwnerPendingTakesPriorityOverMarkInBookmarkedBodyAndCell(bool cell, bool emptyRun) => Run(() =>
    {
        var doc = DocumentEmbeddedFontTests.Document(); doc.Blocks.Clear();
        var paragraph = Empty(emptyRun); var outer = Text("outer");
        if (cell)
        {
            doc.Blocks.Add(outer); var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            doc.Blocks.Add(table);
        }
        else doc.Blocks.Add(paragraph);
        using var view = Load(doc);
        if (cell) view.PlaceCaretInCell(1, 0, 0, 0, 0);
        view.TryExecuteFontFormatting(view.CaptureFontFormattingTarget(), "Font", () => view.SetSelectionFontSize(28)).Should().BeTrue();
        paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); paragraph.MarkFormatting.Should().Be(Mark);
        view.CanUndo.Should().BeFalse(); view.GetSelectionFormatting().Run.FontSizePt.Should().Be(28);
        view.InsertText("X");
        var inserted = paragraph.Runs.Single(run => run.Text == "X");
        inserted.Formatting.Should().Be(Mark with { FontSizePt = 28 });
        paragraph.BookmarkNames.Should().Equal("EmptyOwner"); outer.PlainText.Should().Be("outer");
        view.Undo(); paragraph.PlainText.Should().BeEmpty(); paragraph.MarkFormatting.Should().Be(Mark);
        paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); view.CanUndo.Should().BeFalse();
        view.Redo(); paragraph.Runs.Single(run => run.Text == "X").Formatting.Should().Be(Mark with { FontSizePt = 28 });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EmptyShapeCaretPaintNavigationSplitMergeAndTypingStayInTheShape(bool emptyRun) => Run(() =>
    {
        var (doc, outer, shape, paragraph) = ShapeDocument(emptyRun);
        // The layout must resolve paragraph style without baking it into the authored mark.
        doc.Styles["EmptyStyle"] = new DocumentStyle { Id = "EmptyStyle", Name = "Empty style", Run = Stale };
        paragraph.StyleId = "EmptyStyle";
        paragraph.MarkFormatting = Mark with { FontFamily = null };
        var rawMark = paragraph.MarkFormatting;
        using var view = Load(doc);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); view.SelectFloating(0, 1); view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.Focus().Should().BeTrue(); Layout(view);
            shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); view.CanUndo.Should().BeFalse();
            var firstCaret = PaintShapeCaret(view);
            var expectedHeight = view.Build("Ag", DocumentRunFormattingResolver.Resolve(doc, paragraph, rawMark!)).Height;
            firstCaret.Height.Should().BeApproximately(expectedHeight, 0.000001);
            view.SelectedFloatingInfo!.Value.Rect.Contains(firstCaret.Center).Should().BeTrue();
            var initialCaret = view.ShapeTextCaretInfo;
            foreach (var key in new[] { Key.Left, Key.Right, Key.Home, Key.End, Key.Up, Key.Down, Key.Back, Key.Delete })
            {
                Send(view, key); view.ShapeTextCaretInfo.Should().Be(initialCaret);
                doc.Blocks.Should().ContainSingle().Which.Should().BeSameAs(outer);
                outer.BookmarkNames.Should().Equal("OuterOwner");
                paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); outer.PlainText.Should().Be("outer");
                view.CanUndo.Should().BeFalse();
            }
            Send(view, Key.Enter); shape.TextParagraphs.Should().HaveCount(2);
            doc.Blocks.Should().ContainSingle().Which.Should().BeSameAs(outer);
            outer.Runs[0].Text.Should().Be("outer"); outer.BookmarkNames.Should().Equal("OuterOwner");
            shape.TextParagraphs.Should().OnlyContain(p => p.MarkFormatting == rawMark);
            if (!emptyRun) shape.TextParagraphs.Should().OnlyContain(p => p.Runs.Count == 0);
            view.ShapeTextCaretInfo!.Value.TextParagraphIndex.Should().Be(1);
            view.ShapeTextCaretInfo.Value.Offset.Should().Be(0);
            var splitCaret = view.ShapeTextCaretInfo;
            Layout(view); var secondCaret = PaintShapeCaret(view);
            (secondCaret.Y - firstCaret.Y).Should().BeApproximately(expectedHeight, 0.000001);
            Send(view, Key.Back); shape.TextParagraphs.Should().ContainSingle();
            view.ShapeTextCaretInfo!.Value.TextParagraphIndex.Should().Be(0);
            var mergedCaret = view.ShapeTextCaretInfo;
            view.Undo(); shape.TextParagraphs.Should().HaveCount(2); view.ShapeTextCaretInfo.Should().Be(splitCaret);
            view.Redo(); shape.TextParagraphs.Should().ContainSingle(); view.ShapeTextCaretInfo.Should().Be(mergedCaret);
            view.Undo(); shape.TextParagraphs.Should().HaveCount(2); view.ShapeTextCaretInfo.Should().Be(splitCaret);
            view.Undo(); shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            view.ShapeTextCaretInfo.Should().Be(initialCaret);
            paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); view.CanUndo.Should().BeFalse();
            // Re-enter through the public routed key after undo; the outer bookmarked body stays untouched.
            Send(view, Key.Enter); shape.TextParagraphs.Should().HaveCount(2);
            doc.Blocks.Should().ContainSingle().Which.Should().BeSameAs(outer);
            outer.Runs[0].Text.Should().Be("outer"); outer.BookmarkNames.Should().Equal("OuterOwner");
            view.Undo(); view.ShapeTextCaretInfo.Should().Be(initialCaret);
            shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            view.CanUndo.Should().BeFalse();
            view.InsertText("X");
            shape.TextParagraphs.Single().Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
            shape.TextParagraphs.Single().BookmarkNames.Should().Equal("EmptyOwner");
            var typedCaret = view.ShapeTextCaretInfo;
            Layout(view); var end = PaintShapeCaret(view);
            Send(view, Key.Home); var start = PaintShapeCaret(view); start.X.Should().BeLessThan(end.X);
            Send(view, Key.End); PaintShapeCaret(view).X.Should().BeApproximately(end.X, 0.000001);
            view.ShapeTextCaretInfo.Should().Be(typedCaret);
            outer.PlainText.Should().Be("outerX", "only the drawing mirror, never outer literal text, changes");
            outer.Runs[0].Text.Should().Be("outer");
            view.Undo(); shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            view.ShapeTextCaretInfo.Should().Be(initialCaret);
            paragraph.Runs.Should().HaveCount(emptyRun ? 1 : 0); paragraph.MarkFormatting.Should().Be(rawMark);
            view.CanUndo.Should().BeFalse();
            view.Redo(); shape.TextParagraphs.Single().Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
            view.ShapeTextCaretInfo.Should().Be(typedCaret); outer.BookmarkNames.Should().Equal("OuterOwner");
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData("outer")]
    [InlineData("paragraph")]
    [InlineData("anchor")]
    public Task LockedEmptyShapeOwnerRefusesEntryAndCannotMutateThroughAnExistingCaret(string locked) => Run(() =>
    {
        var (doc, outer, shape, paragraph) = ShapeDocument(false);
        using var view = Load(doc); view.SelectFloating(0, 1); view.EnterSelectedShapeTextEditing().Should().BeTrue();
        var control = new BlockContentControl(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        if (locked == "outer") outer.BlockContentControl = control;
        else if (locked == "paragraph") paragraph.BlockContentControl = control;
        else outer.Runs[1].Control = new FreeW.Core.Model.ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        view.InsertText("X"); Send(view, Key.Enter); Send(view, Key.Back); Send(view, Key.Delete);
        shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        view.ShapeTextCaretInfo.Should().NotBeNull();
        doc.Blocks.Should().ContainSingle().Which.Should().BeSameAs(outer); outer.BookmarkNames.Should().Equal("OuterOwner");
        paragraph.Runs.Should().BeEmpty(); paragraph.MarkFormatting.Should().Be(Mark);
        outer.Runs[0].Text.Should().Be("outer"); view.CanUndo.Should().BeFalse();
        view.ExitShapeTextEditing(); view.EnterSelectedShapeTextEditing().Should().BeFalse();
    });

    [Fact]
    public Task MissingShapeParagraphIsNotMaterializedMerelyToEnterTextMode() => Run(() =>
    {
        var (doc, _, shape, _) = ShapeDocument(false); shape.TextParagraphs.Clear();
        using var view = Load(doc); view.SelectFloating(0, 1);
        view.EnterSelectedShapeTextEditing().Should().BeFalse();
        shape.TextParagraphs.Should().BeEmpty(); view.ShapeTextCaretInfo.Should().BeNull(); view.CanUndo.Should().BeFalse();
    });

    private static Rect PaintShapeCaret(DocumentView view)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        // Copy only scalar geometry. Never replay/read borrowed GlyphRun drawings.
        return Rectangles(drawing, Matrix.Identity).Where(rect => Math.Abs(rect.Width - 1.5) < 0.000001 && rect.Height > 0)
            .Should().ContainSingle("the normal focused painter must emit one owned shape caret").Which;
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
    private static void Send(DocumentView view, Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        view.RaiseEvent(args); args.Handled.Should().BeTrue("the public routed key belongs to shape text, not the outer body");
    }
    private static (TextDocument Doc, Paragraph Outer, Shape Shape, Paragraph Paragraph) ShapeDocument(bool emptyRun)
    {
        var doc = DocumentEmbeddedFontTests.Document(); doc.Blocks.Clear(); var outer = Text("outer"); var paragraph = Empty(emptyRun);
        outer.BookmarkNames.Add("OuterOwner");
        var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF") { Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront } };
        shape.TextParagraphs.Add(paragraph); outer.Runs.Add(new Run(string.Empty, Stale) { Shape = shape }); doc.Blocks.Add(outer);
        return (doc, outer, shape, paragraph);
    }
    private static Paragraph Empty(bool emptyRun)
    { var p = new Paragraph { MarkFormatting = Mark }; p.BookmarkNames.Add("EmptyOwner"); if (emptyRun) p.Runs.Add(new Run(string.Empty, Stale)); return p; }
    private static Paragraph Text(string value) => new() { Runs = { new Run(value, Stale) } };
    private static DocumentView Load(TextDocument document)
    { var view = new DocumentView(); view.LoadDocument(document); Layout(view); return view; }
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
