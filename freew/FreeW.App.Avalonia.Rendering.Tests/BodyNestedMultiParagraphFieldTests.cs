using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedMultiParagraphFieldTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualNativeRangeEditKeepsRawFieldCacheDistinctStylesBookmarksAndAcceptedCaret(bool enter) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        document.Styles["First"] = new DocumentStyle { Id = "First", Name = "First" };
        document.Styles["Last"] = new DocumentStyle { Id = "Last", Name = "Last" };
        document.Styles["FieldStyle"] = new DocumentStyle { Id = "FieldStyle", Name = "Field", Type = StyleType.Character };
        document.Styles["TextStyle"] = new DocumentStyle { Id = "TextStyle", Name = "Text", Type = StyleType.Character };
        var format = DocumentEmbeddedFontTests.Formatting(); var group = new BlockContentControl(BlockContentControlKind.Group, Tag: "shared-owner");
        var xml = new BlockCustomXml("item", "urn:fixture");
        var first = new Paragraph { StyleId = "First", MarkFormatting = format with { Bold = true }, BlockContentControl = group, BlockCustomXml = xml,
            Formatting = new() { SpaceBeforePt = 7, SpaceBeforeIsSet = true } };
        first.Runs.AddRange([new Run("before ", format), new Run("cached-source", format) { FieldKind = RunFieldKind.PageNumber, StyleId = "FieldStyle" },
            new Run(" LEFT", format) { StyleId = "TextStyle" }]);
        var last = new Paragraph("RIGHT after") { StyleId = "Last", MarkFormatting = format with { Italic = true }, BlockContentControl = group, BlockCustomXml = xml,
            Formatting = new() { SpaceAfterPt = 11, SpaceAfterIsSet = true } };
        first.BookmarkBoundaries.Add(new("scope", BookmarkBoundaryKind.Start, 0)); last.BookmarkBoundaries.Add(new("scope", BookmarkBoundaryKind.End, 1));
        var leaf = TableOf(first, last); var cell = leaf.Rows[0].Cells[0]; var root = TableOf(new Paragraph("OUTERBEFORE"), new Paragraph("OUTERAFTER"));
        root.Rows[0].Cells[0].NestedTables.Add(leaf); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root);
        var fieldJson = JsonSerializer.Serialize(first.Runs[1]); var originalJson = JsonSerializer.Serialize(new[] { first, last });
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs(); view.Focus().Should().BeTrue();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(view);
            view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var source, out var projection).Should().BeTrue();
            source.Should().BeSameAs(first); projection.DisplayText.Should().Be("before 1 LEFT"); projection.DisplayStart.Should().Be(9);
            Send(view, Key.Left); for (var index = 0; index < 4 + 1 + 5; index++) Send(view, Key.Right, KeyModifiers.Shift);
            view.SelectedText.Should().Be("LEFT\nRIGHT"); var selected = view.GetSelectionRichSnapshot().Ranges;
            selected.Should().HaveCount(2); selected[0].StartOffset.Should().Be("before cached-source ".Length); selected[1].EndOffset.Should().Be(5);
            var before = Snapshot(document); var outside = JsonSerializer.Serialize(root.Rows[0].Cells[0].Paragraphs);
            if (enter) Send(view, Key.Enter); else view.InsertText("X");
            cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(enter ? new[] { "before cached-source ", " after" } : new[] { "before cached-source X after" });
            var accepted = cell.Paragraphs.ToArray(); accepted[0].Should().NotBeSameAs(first); accepted[0].StyleId.Should().Be("First"); accepted[0].Formatting.Should().Be(first.Formatting);
            accepted[^1].MarkFormatting.Should().Be(last.MarkFormatting); if (enter) accepted[^1].StyleId.Should().Be("Last");
            foreach (var paragraph in accepted) { paragraph.BlockContentControl.Should().BeSameAs(group); paragraph.BlockCustomXml.Should().BeSameAs(xml); }
            var field = accepted.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber).Which;
            JsonSerializer.Serialize(field).Should().Be(fieldJson); JsonSerializer.Serialize(new[] { first, last }).Should().Be(originalJson);
            accepted[0].BookmarkBoundaries.Should().Contain(boundary => boundary.PairKey == "scope" && boundary.Kind == BookmarkBoundaryKind.Start && boundary.RunIndex == 0);
            var finalParagraph = accepted[accepted.Length - 1];
            finalParagraph.BookmarkBoundaries.Should().Contain(boundary => boundary.PairKey == "scope" && boundary.Kind == BookmarkBoundaryKind.End && boundary.RunIndex == finalParagraph.Runs.Count);
            JsonSerializer.Serialize(root.Rows[0].Cells[0].Paragraphs).Should().Be(outside); var after = Snapshot(document);
            Send(view, enter ? Key.Right : Key.Left, KeyModifiers.Shift); view.SelectedText.Should().Be(enter ? " " : "X");
            var caretRange = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
            caretRange.Paragraph.Should().BeSameAs(accepted[^1]); caretRange.StartOffset.Should().Be(enter ? 0 : "before cached-source ".Length);
            view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(document).Should().Be(before); cell.Paragraphs[0].Should().BeSameAs(first); cell.Paragraphs[1].Should().BeSameAs(last);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(document).Should().Be(after);
            for (var index = 0; index < accepted.Length; index++) cell.Paragraphs[index].Should().BeSameAs(accepted[index]);
            view.CanRedo.Should().BeFalse();
        }
        finally { window.Close(); }
    }, CancellationToken.None);
    private static void Send(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
