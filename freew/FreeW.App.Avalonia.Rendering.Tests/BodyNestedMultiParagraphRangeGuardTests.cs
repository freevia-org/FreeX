using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedMultiParagraphRangeGuardTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PlainArrowCollapsesTheThreeParagraphRangeToItsActualDirectionalSource(bool right) => InView((view, document, cell, sources) =>
    {
        Select(view, cell, sources[0]); var before = Snapshot(document);
        Send(view, right ? Key.Right : Key.Left); view.SelectedText.Should().BeEmpty();
        Send(view, right ? Key.Left : Key.Right, KeyModifiers.Shift);
        view.SelectedText.Should().Be(right ? "T" : "L");
        var range = view.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        range.Paragraph.Should().BeSameAs(right ? sources[2] : sources[0]);
        range.StartOffset.Should().Be(right ? 4 : 7); range.EndOffset.Should().Be(right ? 5 : 8);
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false, "enter")]
    [InlineData(false, "literal")]
    [InlineData(false, "bold")]
    [InlineData(false, "find")]
    [InlineData(true, "enter")]
    [InlineData(true, "literal")]
    [InlineData(true, "bold")]
    [InlineData(true, "find")]
    public Task DelayedForeignOwnerOrChangedRawMiddleCannotRetargetTheNativeRange(bool foreign, string action) => InView((view, document, cell, sources) =>
    {
        Select(view, cell, sources[0]);
        if (foreign) cell.Paragraphs[1] = P("MIDDLE"); else sources[1].Runs[0].Text = "CHANGED";
        var before = Snapshot(document);
        view.SelectedText.Should().BeEmpty(); view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        if (action == "enter") Send(view, Key.Enter);
        else if (action == "literal") view.InsertText("X");
        else if (action == "bold") view.ToggleBold();
        else view.FindNext("RIGHT").Should().BeFalse();
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChangedChildIdentityOrPreviouslyAbsentRawHintInvalidatesTheObservedRange(bool hintOnly) => InView((view, document, cell, sources) =>
    {
        Select(view, cell, sources[0]);
        if (hintOnly) cell.NestedTableParagraphOffsets.Add(2);
        else cell.NestedTables[0] = TableOf(P("CHILD"));
        var before = Snapshot(document); view.SelectedText.Should().BeEmpty(); view.GetSelectionRichSnapshot().Ranges.Should().BeEmpty();
        view.FindNext("RIGHT").Should().BeFalse(); view.ToggleBold(); Send(view, Key.Enter); view.InsertText("X");
        Snapshot(document).Should().Be(before); view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
    }, childBefore: true);

    private static void Select(DocumentView view, TableCell cell, Paragraph first)
    {
        view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var source, out _).Should().BeTrue(); source.Should().BeSameAs(first);
        Send(view, Key.Left);
        for (var index = 0; index < 4 + 1 + 6 + 1 + 5; index++) Send(view, Key.Right, KeyModifiers.Shift);
        view.SelectedText.Should().Be("LEFT\nMIDDLE\nRIGHT");
        view.GetSelectionRichSnapshot().Ranges.Select(range => range.Paragraph).Should().Equal(cell.Paragraphs);
    }
    private static Task InView(Action<DocumentView, TextDocument, TableCell, Paragraph[]> test, bool childBefore = false) => Session.Dispatch(() =>
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); var sources = new[] { P("before LEFT"), P("MIDDLE"), P("RIGHT after") };
        var child = TableOf(sources);
        if (childBefore) child.Rows[0].Cells[0].NestedTables.Add(TableOf(P("CHILD"))); // Absent hint retains authored default zero.
        var root = TableOf(P("OUTERBEFORE"), P("OUTERAFTER")); root.Rows[0].Cells[0].NestedTables.Add(child);
        root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root); using var view = BodyTableGlyphPdfSaveTests.Layout(document);
        var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try
        {
            window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs();
            view.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(view);
            test(view, document, child.Rows[0].Cells[0], sources);
        }
        finally { window.Close(); }
    }, CancellationToken.None);
    private static void Send(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Paragraph P(string text) => new(text);
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
}
