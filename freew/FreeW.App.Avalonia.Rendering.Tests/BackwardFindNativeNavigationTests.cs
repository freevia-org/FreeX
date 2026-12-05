using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media;
using DrawingGroup = Avalonia.Media.DrawingGroup;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BackwardFindNativeNavigationTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task PreviousVisitsActualOrdinaryAndRecursiveSourcesAcrossTwoWraps(int depth) => Session.Dispatch(() =>
    {
        var (document, sources, _) = Create(depth); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        view.FindNext("END").Should().BeTrue(); var before = Snapshot(document);
        foreach (var expected in sources.Reverse().Concat(sources.Reverse()))
        {
            view.FindPrevious("TOKEN").Should().BeTrue(); AssertSource(view, expected);
            Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
        view.FindNext("TOKEN").Should().BeTrue(); AssertSource(view, sources[1]);
    }, CancellationToken.None);

    [Fact]
    public Task ReverseLiteralResumeKeepsRawFieldCacheBoundariesAndAtomicFieldMetadata() => Session.Dispatch(() =>
    {
        var document = Base(); var paragraph = P(""); paragraph.Runs.Clear();
        var field = new Run("cached-source", Format) { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field); paragraph.Runs.Add(new Run("TOKEN gap TOKEN END", Format)); document.Blocks.Add(paragraph);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); view.FindNext("END").Should().BeTrue();
        var before = Snapshot(document);
        foreach (var rawStart in new[] { field.Text.Length + 10, field.Text.Length })
        {
            view.FindPrevious("TOKEN").Should().BeTrue(); AssertSource(view, paragraph);
            view.GetSelectionRichSnapshot().Ranges[0].StartOffset.Should().Be(rawStart);
            paragraph.Runs[0].Should().BeSameAs(field); field.Text.Should().Be("cached-source");
            Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse();
        }
    }, CancellationToken.None);

    [Fact]
    public Task ReverseParentMatchUsesTheSamePhysicalEndpointAsAnIndependentPointerHit() => Session.Dispatch(() =>
    {
        var (document, sources, _) = Create(1); var source = sources[^2];
        using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var window = new Window { Width = 816, Height = 1200, Content = view, WindowState = WindowState.Normal, ShowActivated = false };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            var paint = BodyTableGlyphPdfSaveTests.Capture(view.Render); var start = paint.Text.IndexOf(source.PlainText, StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0); var endpoint = start + source.PlainText.Length; var cursor = 0;
            BodyTableGlyphPdfSaveTests.PaintedRun? found = null; var local = 0;
            foreach (var run in paint.Runs)
            { if (endpoint > cursor && endpoint <= cursor + run.Text.Length) { found = run; local = endpoint - cursor; break; } cursor += run.Text.Length; }
            found.Should().NotBeNull(); var painted = found!; painted.Glyphs.Length.Should().Be(painted.Text.Length);
            var x = painted.Baseline.X + painted.Glyphs.Take(local).Sum(glyph => glyph.GlyphAdvance);
            var point = view.TranslatePoint(new Point(x - .1, painted.Baseline.Y - painted.EmSizeDip * .5), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left); Dispatcher.UIThread.RunJobs();
            var expected = CaretPaint(view);
            view.FindNext("END").Should().BeTrue(); view.FindPrevious("TOKEN").Should().BeTrue(); view.FindPrevious("TOKEN").Should().BeTrue(); AssertSource(view, source);
            var right = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right }; view.RaiseEvent(right); right.Handled.Should().BeTrue();
            var actual = CaretPaint(view); actual.X.Should().BeApproximately(expected.X, .01); actual.Y.Should().BeApproximately(expected.Y, .01);
            actual.Width.Should().BeApproximately(expected.Width, .01); actual.Height.Should().BeApproximately(expected.Height, .01); view.CanUndo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChangedQueryCollapsesBeforeTheActualLeadingBreakInsteadOfRevisitingIt(bool nested)
        => Session.Dispatch(() =>
    {
        var document = Base(); var before = P("BEFORE"); before.StyleId = "BeforeBreak"; before.Runs.Insert(0, Run.PageBreak());
        var target = P("TOKEN"); target.StyleId = "TargetBreak"; target.Runs.Insert(0, Run.PageBreak());
        foreach (var id in new[] { "BeforeBreak", "TargetBreak" }) document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Paragraph };
        if (nested)
        {
            var root = TableOf(before, P("AFTER")); var cell = root.Rows[0].Cells[0]; cell.NestedTables.Add(TableOf(target)); cell.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        }
        else document.Blocks.AddRange([before, target]);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); var raw = Snapshot(document);
        view.FindNext("^mTOKEN").Should().BeTrue(); view.CurrentParagraphStyleId.Should().Be("TargetBreak");
        view.FindPrevious("^m").Should().BeTrue(); view.CurrentParagraphStyleId.Should().Be("BeforeBreak");
        Snapshot(document).Should().Be(raw); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task ChangedQueryUsesTheSelectedChildStartAndFormattingKeepsItsOwnHistory() => Session.Dispatch(() =>
    {
        var (document, sources, _) = Create(1); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        view.FindNext("CHILD TOKEN").Should().BeTrue();
        view.FindPrevious("TOKEN").Should().BeTrue(); AssertSource(view, sources[1]);
        var before = Snapshot(document); view.ToggleBold();
        sources[1].Runs.Should().Contain(run => run.Text == "TOKEN" && run.Formatting.Bold);
        sources.Where(source => !ReferenceEquals(source, sources[1])).SelectMany(source => source.Runs).Should().OnlyContain(run => !run.Formatting.Bold);
        view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(document).Should().Be(before); AssertSource(view, sources[1]);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); sources[1].Runs.Should().Contain(run => run.Text == "TOKEN" && run.Formatting.Bold);
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChangedOrForeignObservedChildDoesNotRetargetPrevious(bool foreign) => Session.Dispatch(() =>
    {
        var (document, sources, leaf) = Create(1); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        view.FindNext("CHILD TOKEN").Should().BeTrue();
        if (foreign) leaf!.Paragraphs[0] = P("CHILD TOKEN"); else sources[2].Runs.Add(new Run("changed", Format));
        var before = Snapshot(document); view.FindPrevious("TOKEN").Should().BeFalse();
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DirectionChangeCannotAcquireAForeignOrdinaryOrHeaderParagraph(bool header) => Session.Dispatch(() =>
    {
        var document = Base(); document.Blocks.Add(P("BODY TOKEN")); document.Header = new HeaderFooter("HEADER TOKEN");
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); view.FindNext(header ? "HEADER TOKEN" : "BODY TOKEN").Should().BeTrue();
        if (header) document.Header.Paragraphs[0] = P("HEADER TOKEN"); else document.Blocks[0] = P("BODY TOKEN");
        var before = JsonSerializer.Serialize(new { document.Blocks, document.Header });
        view.FindPrevious("TOKEN").Should().BeFalse(); JsonSerializer.Serialize(new { document.Blocks, document.Header }).Should().Be(before);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, CancellationToken.None);

    [Fact]
    public Task ReverseWrapVisitsFooterHeaderThenBodyWithoutEditingStories() => Session.Dispatch(() =>
    {
        var document = Base(); var body = P("BODY TOKEN"); document.Blocks.Add(body);
        document.Header = new HeaderFooter("HEADER TOKEN"); document.Footer = new HeaderFooter("FOOTER TOKEN");
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); view.FindNext("TOKEN").Should().BeTrue();
        var before = JsonSerializer.Serialize(new { document.Blocks, document.Header, document.Footer });
        foreach (var source in new[] { document.Footer.Paragraphs[0], document.Header.Paragraphs[0], body })
        {
            view.FindPrevious("TOKEN").Should().BeTrue(); view.SelectedText.Should().Be("TOKEN");
            view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(source);
            JsonSerializer.Serialize(new { document.Blocks, document.Header, document.Footer }).Should().Be(before);
        }
        view.CanUndo.Should().BeFalse();
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LiveNotePreviousUsesAuthoredParentChildOrderAndKeepsTheCanonicalOwner(bool endnote) => Session.Dispatch(() =>
    {
        var document = Base(); var body = P("BODY TOKEN"); body.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47)); document.Blocks.Add(body);
        var before = P("PARENTBEFORE TOKEN"); before.Runs.Insert(0, new Run("", Format) { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote });
        var after = P("PARENTAFTER TOKEN END"); var child = P("CHILD TOKEN");
        var root = TableOf(before, after); var nested = TableOf(child); var cell = root.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        if (endnote) document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [root]); else document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [root]);
        using var owner = BodyTableGlyphPdfSaveTests.Layout(document); var pane = new NotesPane(owner);
        var window = new Window { Width = 900, Height = 750, WindowState = WindowState.Normal, ShowActivated = false,
            Content = new StackPanel { Children = { owner, pane } } }; window.Styles.Add(new FluentTheme());
        try
        {
            window.Show(); pane.ShowAndSelect(!endnote, 47); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single(); draft.Focus().Should().BeTrue();
            draft.FindNext("END").Should().BeTrue();
            var raw = JsonSerializer.Serialize(root);
            foreach (var expected in new[] { after, child, before, after })
            {
                draft.FindPrevious("TOKEN").Should().BeTrue(); AssertSource(draft, expected);
                JsonSerializer.Serialize(root).Should().Be(raw); draft.CanUndo.Should().BeFalse(); owner.CanUndo.Should().BeFalse();
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    [Fact]
    public Task VisiblePreviousActionUsesTheRealHostAndCloseKeepsItsOwnAction() => Session.Dispatch(() =>
    {
        var (document, sources, _) = Create(0); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var window = new Window { Width = 816, Height = 1000, Content = view, WindowState = WindowState.Normal, ShowActivated = false };
        var dialog = new FindReplaceDialog(view); window.Styles.Add(new FluentTheme()); dialog.Styles.Add(new FluentTheme());
        try
        {
            window.Show(); dialog.Show(window); Dispatcher.UIThread.RunJobs();
            dialog.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetAutomationId(box) == "FindReplaceFindTextBox").Text = "TOKEN";
            Click(FindReplaceDialogActionKind.FindNext); Click(FindReplaceDialogActionKind.FindNext); AssertSource(view, sources[1]);
            Click(FindReplaceDialogActionKind.FindPrevious); AssertSource(view, sources[0]); view.CanUndo.Should().BeFalse();
            Click(FindReplaceDialogActionKind.Close); dialog.IsVisible.Should().BeFalse();
        }
        finally { dialog.Close(); window.Close(); }
        void Click(FindReplaceDialogActionKind kind)
        {
            var id = FindReplaceDialogPlanner.Surface.Actions.Single(action => action.Kind == kind).AutomationId;
            var button = dialog.GetVisualDescendants().OfType<Button>().Single(item => AutomationProperties.GetAutomationId(item) == id);
            button.IsVisible.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        }
    }, CancellationToken.None);

    private static Rect CaretPaint(DocumentView view)
    {
        var drawing = new DrawingGroup(); using (var context = drawing.Open()) view.Render(context);
        var carets = Rectangles(drawing, Matrix.Identity).Where(rect => rect.Width >= 1 && rect.Width <= 2 && rect.Height >= 10).ToArray();
        carets.Should().ContainSingle(); return carets[0];
        static IEnumerable<Rect> Rectangles(DrawingGroup group, Matrix parent)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested) foreach (var rect in Rectangles(nested, transform)) yield return rect;
                else if (child is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: { } geometry } && brush.Color == Colors.Black)
                    yield return geometry.Bounds.TransformToAABB(transform);
        }
    }

    private static void AssertSource(DocumentView view, Paragraph expected)
    {
        view.SelectedText.Should().Be("TOKEN"); view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(expected);
        view.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue(); source.Should().BeSameAs(expected); projection.SelectedText.Should().Be("TOKEN");
    }
    private static (TextDocument Document, Paragraph[] Sources, TableCell? Leaf) Create(int depth)
    {
        var document = Base(); var lead = P("LEAD TOKEN"); var tail = P("TAIL TOKEN END");
        if (depth == 0) { document.Blocks.AddRange([lead, tail]); return (document, [lead, tail], null); }
        var before = P("PARENTBEFORE TOKEN"); var after = P("PARENTAFTER TOKEN"); var child = P("CHILD TOKEN");
        var root = TableOf(before, after); var nested = TableOf(child); var cell = root.Rows[0].Cells[0]; cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var leaf = nested.Rows[0].Cells[0]; Paragraph[] sources = [lead, before, child, after, tail];
        if (depth == 2)
        {
            var deep = P("DEEP TOKEN"); var childAfter = P("CHILDAFTER TOKEN"); leaf.Paragraphs.Add(childAfter); leaf.NestedTables.Add(TableOf(deep)); leaf.NestedTableParagraphOffsets.Add(1);
            sources = [lead, before, child, deep, childAfter, after, tail];
        }
        document.Blocks.AddRange([lead, root, tail]); return (document, sources, leaf);
    }
    private static TextDocument Base() { var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); return document; }
    private static RunFormatting Format => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
    private static Paragraph P(string text) { var paragraph = new Paragraph { MarkFormatting = Format }; paragraph.Runs.Add(new Run(text, Format)); return paragraph; }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
