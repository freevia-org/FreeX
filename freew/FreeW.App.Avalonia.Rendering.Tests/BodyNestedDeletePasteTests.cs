using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedDeletePasteTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, "delete")]
    [InlineData(false, "paste-one")]
    [InlineData(false, "paste-lines")]
    [InlineData(true, "delete")]
    [InlineData(true, "paste-one")]
    [InlineData(true, "paste-lines")]
    public Task PublicDeleteOrPasteEditsTheCanonicalRangePreservingMetadataAndOneHistory(bool field, string action) => InView(field, false, false, (view, f) =>
    {
        Select(view, f, false); var before = Snapshot(f.Document); var outside = f.Outside(); var originals = JsonSerializer.Serialize(f.Sources);
        var fieldJson = field ? JsonSerializer.Serialize(f.First.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber)) : null;
        Invoke(view, action).Should().BeTrue();
        var prefix = field ? "before cached-source " : "before ";
        f.Current().Select(paragraph => paragraph.PlainText).Should().Equal(action == "paste-lines" ? new[] { prefix + "X", "Y after" }
            : new[] { prefix + (action == "delete" ? "" : "X") + " after" });
        var accepted = f.Current();
        accepted.Should().OnlyContain(paragraph => paragraph.StyleId == "EditStyle" && ReferenceEquals(paragraph.BlockContentControl, f.Group)
            && ReferenceEquals(paragraph.BlockCustomXml, f.Xml));
        accepted[0].BookmarkNames.Should().Contain("region_start");
        accepted[0].BookmarkBoundaries.Should().Contain(boundary => boundary.PairKey == "scope" && boundary.Kind == BookmarkBoundaryKind.Start && boundary.RunIndex == 0);
        var final = accepted[accepted.Count - 1];
        final.BookmarkBoundaries.Should().Contain(boundary => boundary.PairKey == "scope" && boundary.Kind == BookmarkBoundaryKind.End && boundary.RunIndex == final.Runs.Count);
        var fields = accepted.SelectMany(paragraph => paragraph.Runs).Where(run => run.FieldKind == RunFieldKind.PageNumber).ToArray();
        if (field) { fields.Should().ContainSingle(); JsonSerializer.Serialize(fields[0]).Should().Be(fieldJson); } else fields.Should().BeEmpty();
        JsonSerializer.Serialize(f.Sources).Should().Be(originals); f.Outside().Should().Be(outside); var after = Snapshot(f.Document);
        view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); view.Undo(); Snapshot(f.Document).Should().Be(before);
        var restored = f.Current(); restored.Should().HaveCount(2); restored[0].Should().BeSameAs(f.First); restored[1].Should().BeSameAs(f.Last);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(f.Document).Should().Be(after); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData("foreign", "delete")]
    [InlineData("foreign", "paste-one")]
    [InlineData("foreign", "paste-lines")]
    [InlineData("barrier", "delete")]
    [InlineData("barrier", "paste-one")]
    [InlineData("barrier", "paste-lines")]
    public Task RefusedOwnerOrChildBoundaryReportsFalseWithoutMutationOrHistory(string refusal, string action) => InView(false, refusal == "barrier", false, (view, f) =>
    {
        Select(view, f, refusal == "barrier");
        if (refusal == "foreign") f.Cell!.Paragraphs[0] = P("before LEFT");
        var before = Snapshot(f.Document); var original = JsonSerializer.Serialize(f.Sources); var children = f.Cell!.NestedTables.ToArray();
        var accepted = Invoke(view, action);
        Snapshot(f.Document).Should().Be(before); JsonSerializer.Serialize(f.Sources).Should().Be(original);
        f.Cell.NestedTables.Should().Equal(children); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        accepted.Should().BeFalse("a refused operation must not report a successful paste or deletion");
    });

    [Theory]
    [InlineData("delete")]
    [InlineData("paste-one")]
    [InlineData("paste-lines")]
    public Task OrdinaryBodyControlUsesTheSamePublicDeleteAndPasteRoutes(string action) => InView(false, false, true, (view, f) =>
    {
        Select(view, f, false); var before = Snapshot(f.Document); Invoke(view, action).Should().BeTrue();
        f.Current().Select(paragraph => paragraph.PlainText).Should().Equal(action == "paste-lines" ? new[] { "before X", "Y after" }
            : new[] { "before " + (action == "delete" ? "" : "X") + " after" });
        var after = Snapshot(f.Document); view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(f.Document).Should().Be(before);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(f.Document).Should().Be(after);
    });

    private static bool Invoke(DocumentView view, string action) => action == "delete" ? view.TryDeleteSelection()
        : view.PastePlainText(action == "paste-lines" ? "X\nY" : "X");
    private static void Select(DocumentView view, Fixture f, bool child)
    {
        view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(f.First);
        Send(view, Key.Left); for (var index = 0; index < 4 + 1 + (child ? 5 + 1 : 0) + 5; index++) Send(view, Key.Right, KeyModifiers.Shift);
        if (child) view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        else { view.SelectedText.Should().Be("LEFT\nRIGHT"); view.GetSelectionRichSnapshot().Ranges.Should().HaveCount(2); }
    }
    private sealed record Fixture(TextDocument Document, Paragraph First, Paragraph Last, TableCell? Cell, BlockContentControl? Group, BlockCustomXml? Xml,
        Func<IReadOnlyList<Paragraph>> Current, Func<string> Outside)
    { public Paragraph[] Sources => [First, Last]; }
    private static Task InView(bool field, bool barrier, bool ordinary, Action<DocumentView, Fixture> test) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles["EditStyle"] = new DocumentStyle { Id = "EditStyle", Name = "Edit", NextStyleId = "EditStyle" };
        var first = P(""); first.Runs.Clear(); first.Runs.Add(new Run("before ", Format));
        if (field) first.Runs.Add(new Run("cached-source", Format) { FieldKind = RunFieldKind.PageNumber });
        first.Runs.Add(new Run(field ? " LEFT" : "LEFT", Format)); var last = P("RIGHT after");
        TableCell? cell = null; BlockContentControl? group = null; BlockCustomXml? xml = null;
        Func<IReadOnlyList<Paragraph>> current; Func<string> outside;
        if (ordinary)
        {
            document.Blocks.AddRange([first, last]); current = () => document.Blocks.Cast<Paragraph>().ToArray(); outside = () => "";
        }
        else
        {
            group = new(BlockContentControlKind.Group, Tag: "source-region"); xml = new("item", "urn:fixture");
            foreach (var paragraph in new[] { first, last }) { paragraph.BlockContentControl = group; paragraph.BlockCustomXml = xml; }
            first.BookmarkNames.Add("region_start"); first.BookmarkBoundaries.Add(new("scope", BookmarkBoundaryKind.Start, 0));
            last.BookmarkBoundaries.Add(new("scope", BookmarkBoundaryKind.End, 1));
            var leaf = TableOf(first, last); cell = leaf.Rows[0].Cells[0];
            if (barrier) { cell.NestedTables.Add(TableOf(P("CHILD"))); cell.NestedTableParagraphOffsets.Add(1); }
            var root = TableOf(P("OUTERBEFORE"), P("OUTERAFTER")); root.Rows[0].Cells[0].NestedTables.Add(leaf);
            root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
            current = () => cell.Paragraphs.ToArray(); outside = () => JsonSerializer.Serialize(new { root.Rows[0].Cells[0].Paragraphs, root.Rows[0].Cells[0].NestedTableParagraphOffsets });
        }
        var f = new Fixture(document, first, last, cell, group, xml, current, outside); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs(); view.Focus().Should().BeTrue();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(view); test(view, f);
        }
        finally { window.Close(); }
    }, CancellationToken.None);
    private static RunFormatting Format => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
    private static Paragraph P(string text)
    { var paragraph = new Paragraph { StyleId = "EditStyle", MarkFormatting = Format, Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } }; if (text.Length > 0) paragraph.Runs.Add(new Run(text, Format)); return paragraph; }
    private static void Send(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
