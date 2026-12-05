using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedParagraphSpliceOwnershipTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task FieldEndpointEnterKeepsActualBookmarkSidesAndRecapturesOnlyAcceptedParagraphs() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "source-region");
        var source = P(""); source.BlockContentControl = wrapper; source.BookmarkNames.Add("owner");
        source.Runs.AddRange([new Run("before "), new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }, new Run("after")]);
        source.BookmarkBoundaries.AddRange([new("scope", BookmarkBoundaryKind.Start, 0), new("scope", BookmarkBoundaryKind.End, 2),
            new("point", BookmarkBoundaryKind.Start, 2), new("point", BookmarkBoundaryKind.End, 2)]);
        var child = TableOf(source); var cell = child.Rows[0].Cells[0]; var root = TableOf(P("outer-before"), P("outer-after"));
        root.Rows[0].Cells[0].NestedTables.Add(child); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        var rawSource = JsonSerializer.Serialize(source); var rawField = JsonSerializer.Serialize(source.Runs[1]);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () =>
        {
            view.FindNext("after").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var found, out var projection).Should().BeTrue();
            found.Should().BeSameAs(source); projection.DisplayText.Should().Be("before 1after"); projection.DisplayStart.Should().Be(8);
            SendKey(view, Key.Left); var before = Snapshot(document); SendKey(view, Key.Enter);
            cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before cached-source", "after");
            var head = cell.Paragraphs[0]; var tail = cell.Paragraphs[1]; head.Should().NotBeSameAs(source); tail.Should().NotBeSameAs(source);
            head.BlockContentControl.Should().BeSameAs(wrapper); tail.BlockContentControl.Should().BeSameAs(wrapper);
            head.BookmarkNames.Should().Equal("owner"); tail.BookmarkNames.Should().BeEmpty();
            head.BookmarkBoundaries.Should().HaveCount(2); head.BookmarkBoundaries.Should().Contain(boundary => boundary.PairKey == "scope" && boundary.Kind == BookmarkBoundaryKind.End && boundary.RunIndex == 2);
            tail.BookmarkBoundaries.Should().HaveCount(2).And.OnlyContain(boundary => boundary.PairKey == "point" && boundary.RunIndex == 0);
            JsonSerializer.Serialize(head.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)).Should().Be(rawField);
            JsonSerializer.Serialize(source).Should().Be(rawSource); var after = Snapshot(document);
            view.FindNext("after").Should().BeTrue(); AssertSelectedSource(view, tail);
            view.Undo(); Snapshot(document).Should().Be(before); cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(source);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); Snapshot(document).Should().Be(after); cell.Paragraphs[1].Should().BeSameAs(tail);
            view.FindNext("after").Should().BeTrue(); AssertSelectedSource(view, tail);
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData("missing")]
    [InlineData("explicit")]
    [InlineData("tied")]
    public Task NativeEnterPreservesRawIndependentChildHintsAndAuthoredPaintOrder(string hints) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var source = P("LEFT|RIGHT");
        var table = TableOf(source, P("AFTER")); var cell = table.Rows[0].Cells[0]; cell.NestedTables.Add(TableOf(P("CHILD")));
        if (hints != "missing") cell.NestedTableParagraphOffsets.Add(1);
        if (hints == "tied") { cell.NestedTables.Add(TableOf(P("SECOND"))); cell.NestedTableParagraphOffsets.Add(1); }
        document.Blocks.Add(table); var rawSource = JsonSerializer.Serialize(source);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () =>
        {
            view.FindNext("|").Should().BeTrue(); SendKey(view, Key.Left); var before = Snapshot(document); SendKey(view, Key.Enter);
            cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("LEFT", "|RIGHT", "AFTER");
            cell.NestedTableParagraphOffsets.Should().Equal(hints == "missing" ? Array.Empty<int>() : hints == "tied" ? new[] { 2, 2 } : new[] { 2 });
            BodyTableGlyphPdfSaveTests.Capture(view.Render).Text.Should().Be(hints == "missing" ? "CHILDLEFT|RIGHTAFTER"
                : hints == "tied" ? "LEFT|RIGHTCHILDSECONDAFTER" : "LEFT|RIGHTCHILDAFTER");
            JsonSerializer.Serialize(source).Should().Be(rawSource); var accepted = cell.Paragraphs[1]; var after = Snapshot(document);
            view.FindNext("|").Should().BeTrue(); AssertSelectedSource(view, accepted);
            view.Undo(); Snapshot(document).Should().Be(before); cell.Paragraphs[0].Should().BeSameAs(source);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue();
            view.Redo(); Snapshot(document).Should().Be(after); cell.Paragraphs[1].Should().BeSameAs(accepted);
        });
    }, CancellationToken.None);

    [Fact]
    public Task RetiredNestedSourceCannotRouteEnterOrReplacementIntoItsLookalike() => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var original = P("TARGET");
        var child = TableOf(original); var root = TableOf(P("before"), P("after")); root.Rows[0].Cells[0].NestedTables.Add(child);
        root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () =>
        {
            view.FindNext("TARGET").Should().BeTrue(); var foreign = P("TARGET"); child.Rows[0].Cells[0].Paragraphs[0] = foreign;
            var before = Snapshot(document); SendKey(view, Key.Enter); Snapshot(document).Should().Be(before);
            var result = view.ReplaceNextDetailed(new("TARGET", "changed", new())); result.Refused.Should().BeTrue();
            Snapshot(document).Should().Be(before); original.PlainText.Should().Be("TARGET"); foreign.PlainText.Should().Be("TARGET");
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CrossParagraphReplacementUsesTheCanonicalRangeAndOneOwnedHistory(bool formatOnly) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var first = P("headLEFT"); var last = P("RIGHTtail");
        var child = TableOf(first, last); var cell = child.Rows[0].Cells[0]; var root = TableOf(P("before"), P("after"));
        root.Rows[0].Cells[0].NestedTables.Add(child); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); WithWindow(view, () =>
        {
            view.FindNext("LEFT^pRIGHT").Should().BeTrue(); var before = Snapshot(document);
            var result = view.ReplaceNextDetailed(new("LEFT^pRIGHT", formatOnly ? "" : "joined", new(), ReplaceFormat: formatOnly ? new FindFormat { Bold = true } : null));
            result.Applied.Should().BeTrue(); cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(formatOnly ? new[] { "headLEFT", "RIGHTtail" } : new[] { "headjoinedtail" });
            if (formatOnly) { cell.Paragraphs[0].Runs.Should().ContainSingle(run => run.Text == "LEFT").Which.Formatting.Bold.Should().BeTrue(); cell.Paragraphs[1].Runs.Should().ContainSingle(run => run.Text == "RIGHT").Which.Formatting.Bold.Should().BeTrue(); }
            var after = Snapshot(document); view.Undo(); Snapshot(document).Should().Be(before); cell.Paragraphs[0].Should().BeSameAs(first); cell.Paragraphs[1].Should().BeSameAs(last);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(document).Should().Be(after);
        });
    }, CancellationToken.None);

    private static void AssertSelectedSource(DocumentView view, Paragraph expected)
    { view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(expected); }
    private static void WithWindow(DocumentView view, Action action)
    {
        var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try { window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs(); view.Focus().Should().BeTrue(); action(); }
        finally { window.Close(); }
    }
    private static void SendKey(DocumentView view, Key key)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Paragraph P(string text)
    { var paragraph = new Paragraph { Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } }; if (text.Length > 0) paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" })); return paragraph; }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
