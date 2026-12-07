using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NativeBodyRevisionNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task PhysicalCellPathCreatesARealCollapsedCaretAndSelectionWithoutEditing(bool nested, bool readOnly) => Run(() =>
    {
        var fixture = Create(nested);
        if (readOnly) fixture.Document.Protection = new(ProtectionMode.ReadOnly);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            var entry = editor.Revisions.Should().ContainSingle().Which;
            var target = RevisionList.ResolveNavigationTarget(fixture.Document, entry);
            target.Should().NotBeNull(); target!.IsCurrent(fixture.Document).Should().BeTrue();
            target.TablePath.Should().HaveCount(nested ? 2 : 1);
            target.TablePath[^1].CellIndex.Should().Be(1);
            target.TablePath[^1].LogicalColumn.Should().Be(2, "physical cell index differs after the preceding merged cell");
            target.ParagraphIndex.Should().Be(1, "navigation must not select the leaf cell's first paragraph");
            editor.FindNext("AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            var state = Snapshot(fixture.Document); var before = open.GetCommittedState();
            var blocks = fixture.Document.Blocks.ToArray(); var runs = fixture.Target.Runs.ToArray();
            var changed = 0; editor.DocumentChanged += OnChanged;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
                editor.CaretTableCell().Should().NotBeNull();
                editor.CaretTableCell()!.Value.Table.Should().BeSameAs(fixture.Leaf);
                editor.CaretTableCell()!.Value.ColumnIndex.Should().Be(1);
                editor.SelectedText.Should().BeEmpty();
                if (!nested)
                {
                    editor.CellCaretInfo.Should().NotBeNull();
                    editor.CellCaretInfo!.Value.Should().Be((1, 0, 2, 1, 0));
                }
                Press(editor, Key.Right, KeyModifiers.Shift); Layout(window);
                editor.SelectedText.Should().Be("T");
                editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(fixture.Target);
                Snapshot(fixture.Document).Should().Be(state);
                fixture.Document.Blocks.Should().Equal(blocks); fixture.Target.Runs.Should().Equal(runs);
                open.GetCommittedState().Should().Be(before);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse(); changed.Should().Be(0);
            }
            finally { editor.DocumentChanged -= OnChanged; }
            void OnChanged() => changed++;
        });
    });

    [Theory]
    [InlineData("replace-cell")]
    [InlineData("relocated-alias")]
    [InlineData("replace-run")]
    [InlineData("rebind")]
    public Task StaleBodySourceCannotMoveTheCurrentNativeCaret(string change) => Run(() =>
    {
        var fixture = Create(false);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var other = new OpenDocumentEditingSession(OtherDocument());
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            var entry = editor.Revisions.Should().ContainSingle().Which;
            RevisionList.ResolveNavigationTarget(fixture.Document, entry).Should().NotBeNull();
            // Establish native intent while this source is still admitted. Deliberately stale
            // ownership below must not require another Available-gated Find/capture to run.
            editor.FindNext("AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            if (change == "replace-cell")
            {
                var replacement = Table.Create(1, 1).Rows[0].Cells[0];
                replacement.Paragraphs.Clear(); replacement.Paragraphs.AddRange(fixture.Leaf.Rows[0].Cells[1].Paragraphs);
                fixture.Leaf.Rows[0].Cells[1] = replacement;
            }
            else if (change == "relocated-alias")
            {
                // The old paragraph still exists elsewhere, but the captured physical cell
                // occurrence was replaced. Navigation must not search for that surviving alias.
                fixture.Document.Blocks.Add(fixture.Target);
                fixture.Leaf.Rows[0].Cells[1].Paragraphs[1] = new Paragraph(fixture.Target.PlainText);
            }
            else if (change == "replace-run")
            {
                var run = fixture.Target.Runs[0];
                fixture.Target.Runs[0] = new Run(run.Text, run.Formatting)
                    { Revision = run.Revision, RevisionAuthor = run.RevisionAuthor, RevisionDateXml = run.RevisionDateXml };
            }
            else
            {
                editor.AttachDocument(other);
                editor.FindNext("AWAY").Should().BeTrue(); Press(editor, Key.Left); Layout(window);
            }
            var document = editor.Document; var sourceState = Snapshot(fixture.Document); var currentState = Snapshot(document);
            var caret = (editor.CaretLeft, editor.CaretTop); var focus = window.FocusManager!.GetFocusedElement();
            var currentSession = change == "rebind" ? other : open;
            // The pure canonical query retains availability as observed; no nullable invocation
            // or assumed Available identity is required after unreported foreign source writes.
            var checkpoint = currentSession.GetCommittedState(); var originalCheckpoint = open.GetCommittedState();
            var scroll = 0; editor.ScrollToCaretRequested += OnScroll;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                editor.Document.Should().BeSameAs(document); editor.CellCaretInfo.Should().BeNull();
                editor.CaretTableCell().Should().BeNull(); editor.SelectedText.Should().BeEmpty();
                (editor.CaretLeft, editor.CaretTop).Should().Be(caret); scroll.Should().Be(0);
                window.FocusManager!.GetFocusedElement().Should().BeSameAs(focus);
                Snapshot(fixture.Document).Should().Be(sourceState); Snapshot(document).Should().Be(currentState);
                currentSession.GetCommittedState().Should().Be(checkpoint);
                open.GetCommittedState().Should().Be(originalCheckpoint);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            }
            finally { editor.ScrollToCaretRequested -= OnScroll; }
            void OnScroll() => scroll++;
        });
    });

    [Fact]
    public Task CaretObserverRebindingDoesNotPublishOldNavigationIntoTheReplacementSource() => Run(() =>
    {
        var fixture = Create(false);
        using var open = new OpenDocumentEditingSession(fixture.Document);
        using var other = new OpenDocumentEditingSession(OtherDocument());
        using var editor = new DocumentView(); editor.AttachDocument(open);
        InWindow(editor, window =>
        {
            var entry = editor.Revisions.Should().ContainSingle().Which;
            var before = Snapshot(fixture.Document); var replacement = Snapshot(other.Document);
            var reentered = false; var scroll = 0;
            editor.CaretMoved += OnCaret; editor.ScrollToCaretRequested += OnScroll;
            try
            {
                editor.NavigateToRevision(entry); Layout(window);
                reentered.Should().BeTrue(); editor.Document.Should().BeSameAs(other.Document);
                editor.CaretTableCell().Should().BeNull(); editor.SelectedText.Should().BeEmpty(); scroll.Should().Be(0);
                Snapshot(fixture.Document).Should().Be(before); Snapshot(other.Document).Should().Be(replacement);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            }
            finally { editor.CaretMoved -= OnCaret; editor.ScrollToCaretRequested -= OnScroll; }
            void OnCaret()
            {
                if (reentered) return;
                reentered = true; editor.AttachDocument(other);
            }
            void OnScroll() => scroll++;
        });
    });

    private sealed record Fixture(TextDocument Document, Paragraph Target, Table Leaf);
    private static Fixture Create(bool nested)
    {
        var target = Text("TARGET"); target.Runs[0].Revision = RevisionKind.Inserted;
        target.Runs[0].RevisionAuthor = "Navigation reviewer"; target.Runs[0].RevisionDateXml = "2026-01-02T03:04:05Z";
        var leaf = Table.Create(1, 2); leaf.AutoFit = AutoFitMode.Fixed; leaf.PreferredWidthPt = 280;
        leaf.ColumnWidthsPt.Clear(); leaf.ColumnWidthsPt.AddRange([70, 70, 140]); leaf.Rows[0].Cells[0].GridSpan = 2;
        leaf.Rows[0].Cells[0].Paragraphs.Clear(); leaf.Rows[0].Cells[0].Paragraphs.Add(Text("DECOY"));
        leaf.Rows[0].Cells[1].Paragraphs.Clear(); leaf.Rows[0].Cells[1].Paragraphs.Add(Text("LEAF_FIRST"));
        leaf.Rows[0].Cells[1].Paragraphs.Add(target);
        var root = leaf;
        if (nested)
        {
            root = Table.Create(1, 1); root.AutoFit = AutoFitMode.Fixed; root.PreferredWidthPt = 300;
            root.ColumnWidthsPt.Clear(); root.ColumnWidthsPt.Add(300);
            var outer = root.Rows[0].Cells[0]; outer.Paragraphs.Clear(); outer.Paragraphs.Add(Text("OUTER_FINAL"));
            outer.NestedTables.Add(leaf); outer.NestedTableParagraphOffsets.Add(0);
        }
        var document = OtherDocument(); document.Blocks.Insert(1, root);
        return new(document, target, leaf);
    }
    private static TextDocument OtherDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.TrackRevisions = false; document.Blocks.Clear();
        document.Blocks.Add(Text("BODY_FIRST")); document.Blocks.Add(Text("AWAY")); return document;
    }
    private static Paragraph Text(string value) => new() { Runs = { new Run(value, DocumentEmbeddedFontTests.Formatting()) } };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.TrackRevisions, document.Protection, blocks = document.Blocks.Select(BlockState).ToArray(),
    });
    private static object BlockState(Block block) => block switch
    {
        Paragraph paragraph => new { paragraph.StyleId, paragraph.Formatting, paragraph.MarkRevision,
            runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.Revision, run.RevisionAuthor, run.RevisionDateXml }).ToArray() },
        Table table => new { rows = table.Rows.Select(row => new { row.GridBefore, row.GridAfter,
            cells = row.Cells.Select(cell => new { cell.GridSpan, paragraphs = cell.Paragraphs.Select(BlockState).ToArray(),
                nested = cell.NestedTables.Select(BlockState).ToArray(), offsets = cell.NestedTableParagraphOffsets.ToArray() }).ToArray() }).ToArray() },
        _ => throw new InvalidOperationException("Unexpected navigation fixture block."),
    };
    private static void Press(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
    private static void Layout(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static void InWindow(DocumentView editor, Action<Window> action)
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme);
        var window = new Window { Content = editor, Width = 900, Height = 1100 };
        try { window.Show(); Layout(window); action(window); }
        finally { window.Close(); app.Styles.Remove(theme); }
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
