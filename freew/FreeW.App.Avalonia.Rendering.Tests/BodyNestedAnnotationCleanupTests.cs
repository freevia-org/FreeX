using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BodyNestedAnnotationCleanupTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task WholeNoteAnchorDeleteOrPastePrunesOnlyItsNoteAndRestoresOriginalIdentity(bool endnote, bool paste) => InNotes(endnote, (view, document, cell, sources, note, unrelated) =>
    {
        Select(view, sources); var before = Snapshot(document); var noteContent = NoteContent(document, endnote, 47);
        Apply(view, paste).Should().BeTrue(); cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(paste ? "before X after" : "before  after");
        HasNote(document, endnote, 47).Should().BeFalse(); Note(document, endnote, 99).Should().BeSameAs(unrelated);
        cell.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run => run.FootnoteId == 47 || run.EndnoteId == 47);
        var after = Snapshot(document); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); view.Undo(); Snapshot(document).Should().Be(before);
        Note(document, endnote, 47).Should().BeSameAs(note); NoteContent(document, endnote, 47).Should().Be(noteContent);
        cell.Paragraphs[0].Should().BeSameAs(sources[0]); cell.Paragraphs[1].Should().BeSameAs(sources[1]);
        view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(document).Should().Be(after); view.CanRedo.Should().BeFalse();
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task WholeOrPartialCommentRangeFollowsTheExistingAnnotationPolicyAndOneHistory(bool partial, bool paste) => Session.Dispatch(() =>
    {
        var document = BaseDocument(); var thread = new Comment(7, "Range annotation"); var unrelated = new Comment(99, "Unrelated point annotation");
        document.Comments[7] = thread; document.Comments[99] = unrelated;
        var first = P(""); first.Runs.Clear(); var last = P(""); last.Runs.Clear();
        if (partial) { first.Runs.Add(new Run("before LEFT", Format) { CommentId = 7 }); last.Runs.Add(new Run("RIGHT after", Format) { CommentId = 7 }); }
        else { first.Runs.AddRange([new Run("before ", Format), new Run("LEFT", Format) { CommentId = 7 }]); last.Runs.AddRange([new Run("RIGHT", Format) { CommentId = 7 }, new Run(" after", Format)]); }
        var leaf = TableOf(first, last); var cell = leaf.Rows[0].Cells[0]; Attach(document, leaf);
        WithView(document, view =>
        {
            Select(view, [first, last]); var before = Snapshot(document); var original = JsonSerializer.Serialize(new[] { first, last });
            Apply(view, paste).Should().BeTrue(); cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(paste ? "before X after" : "before  after");
            document.Comments.ContainsKey(7).Should().Be(partial); document.Comments[99].Should().BeSameAs(unrelated);
            if (partial)
            {
                document.Comments[7].Should().BeSameAs(thread);
                if (paste) cell.Paragraphs[0].Runs.Should().ContainSingle(run => run.Text == "X").Which.CommentId.Should().Be(7);
            }
            JsonSerializer.Serialize(new[] { first, last }).Should().Be(original); var after = Snapshot(document);
            view.CanUndo.Should().BeTrue(); view.Undo(); Snapshot(document).Should().Be(before); document.Comments[7].Should().BeSameAs(thread);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); view.Redo(); Snapshot(document).Should().Be(after); view.CanRedo.Should().BeFalse();
        });
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CleanupUndoOrRedoCannotOverwriteAForeignNoteWithTheSameId(bool redo) => InNotes(false, (view, document, cell, sources, note, unrelated) =>
    {
        Select(view, sources); Apply(view, true).Should().BeTrue(); document.Footnotes.Should().NotContainKey(47);
        if (redo) { view.Undo(); document.Footnotes[47].Should().BeSameAs(note); }
        var foreign = new Footnote(47, "Foreign note"); document.Footnotes[47] = foreign; var before = Snapshot(document);
        Action replay = redo ? () => view.Redo() : () => view.Undo(); replay.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); document.Footnotes[47].Should().BeSameAs(foreign); document.Footnotes[99].Should().BeSameAs(unrelated);
    });

    private static bool Apply(DocumentView view, bool paste) => paste ? view.PastePlainText("X") : view.TryDeleteSelection();
    private static void Select(DocumentView view, Paragraph[] sources)
    {
        view.FindNext("RIGHT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var endSource, out var endProjection).Should().BeTrue(); endSource.Should().BeSameAs(sources[1]);
        var leading = endProjection.DisplayText[..endProjection.DisplayStart];
        view.FindNext("LEFT").Should().BeTrue(); view.TryGetDisplaySelectionProjection(out var first, out _).Should().BeTrue(); first.Should().BeSameAs(sources[0]);
        Send(view, Key.Left); for (var index = 0; index < 4 + 1 + leading.Length + 5; index++) Send(view, Key.Right, KeyModifiers.Shift);
        view.SelectedText.Should().Be("LEFT\n" + leading + "RIGHT"); var ranges = view.GetSelectionRichSnapshot().Ranges;
        ranges.Should().HaveCount(2); ranges[0].Paragraph.Should().BeSameAs(sources[0]); ranges[1].Paragraph.Should().BeSameAs(sources[1]);
        ranges[1].StartOffset.Should().Be(0); ranges[1].EndOffset.Should().Be(sources[1].Runs.TakeWhile(run => run.FootnoteId is not null || run.EndnoteId is not null).Sum(run => run.Text.Length) + 5);
    }
    private static Task InNotes(bool endnote, Action<DocumentView, TextDocument, TableCell, Paragraph[], object, object> test) => Session.Dispatch(() =>
    {
        var document = BaseDocument(); object note; object unrelated;
        if (endnote) { var n = new Endnote(47, "Referenced note"); var other = new Endnote(99, "Unrelated unreferenced note"); document.Endnotes[47] = n; document.Endnotes[99] = other; note = n; unrelated = other; }
        else { var n = new Footnote(47, "Referenced note"); var other = new Footnote(99, "Unrelated unreferenced note"); document.Footnotes[47] = n; document.Footnotes[99] = other; note = n; unrelated = other; }
        var first = P("before LEFT"); var last = P(""); last.Runs.Clear();
        last.Runs.Add(endnote ? Run.EndnoteReference(47) : Run.FootnoteReference(47)); last.Runs.Add(new Run("RIGHT after", Format));
        var leaf = TableOf(first, last); Attach(document, leaf); WithView(document, view => test(view, document, leaf.Rows[0].Cells[0], [first, last], note, unrelated));
    }, CancellationToken.None);
    private static TextDocument BaseDocument()
    { var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); return document; }
    private static void Attach(TextDocument document, Table leaf)
    { var root = TableOf(P("OUTERBEFORE"), P("OUTERAFTER")); root.Rows[0].Cells[0].NestedTables.Add(leaf); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1); document.Blocks.Add(root); }
    private static void WithView(TextDocument document, Action<DocumentView> test)
    {
        using var view = BodyTableGlyphPdfSaveTests.Layout(document); var window = new Window { Width = 816, Height = 1200, WindowState = WindowState.Normal, ShowActivated = false, Content = view };
        try { window.Show(); view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); Dispatcher.UIThread.RunJobs(); view.Focus().Should().BeTrue(); window.FocusManager!.GetFocusedElement().Should().BeSameAs(view); test(view); }
        finally { window.Close(); }
    }
    private static bool HasNote(TextDocument document, bool endnote, int id) => endnote ? document.Endnotes.ContainsKey(id) : document.Footnotes.ContainsKey(id);
    private static object Note(TextDocument document, bool endnote, int id) => endnote ? document.Endnotes[id] : document.Footnotes[id];
    private static string NoteContent(TextDocument document, bool endnote, int id) => endnote ? JsonSerializer.Serialize(document.Endnotes[id].Content) : JsonSerializer.Serialize(document.Footnotes[id].Content);
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        blocks = document.Blocks.Cast<object>().ToArray(),
        footnotes = document.Footnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.Content, pair.Value.HasAutomaticReferenceMark }),
        endnotes = document.Endnotes.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.Content, pair.Value.HasAutomaticReferenceMark }),
        comments = document.Comments.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.Content }),
    });
    private static RunFormatting Format => DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" };
    private static Paragraph P(string text) { var paragraph = new Paragraph { MarkFormatting = Format, Formatting = new() { SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true } }; if (text.Length > 0) paragraph.Runs.Add(new Run(text, Format)); return paragraph; }
    private static void Send(DocumentView view, Key key, KeyModifiers modifiers = KeyModifiers.None)
    { var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }; view.RaiseEvent(e); e.Handled.Should().BeTrue(); Dispatcher.UIThread.RunJobs(); }
    private static Table TableOf(params Paragraph[] paragraphs)
    { var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(360); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.AddRange(paragraphs); return table; }
}
