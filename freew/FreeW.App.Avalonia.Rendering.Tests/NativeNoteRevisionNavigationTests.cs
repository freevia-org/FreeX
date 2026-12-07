using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NativeNoteRevisionNavigationTests
{
    private const int NoteId = 47;
    private const int OtherId = 48;
    private const string Token = "TARGET_NOTE";
    private const string TargetStyle = "NoteNavigationTarget";
    private const string OtherStyle = "NoteNavigationOther";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task OrderedNonfirstNestedCellUsesItsLogicalColumnAndAllowsReadOnlyNavigation(bool footnote, bool readOnly) =>
        InWindow(footnote, ordered: true, duplicate: false, fixture =>
        {
            var document = fixture.Owner.Document; var main = fixture.Window.Editor;
            if (readOnly) main.SetProtection(ProtectionMode.ReadOnly);
            var row = ReviewRow(fixture.Window);
            var packet = RevisionList.ResolveNavigationTarget(document, row.Entry).Should().NotBeNull().And.BeOfType<RevisionNavigationTarget>().Which;
            packet.Note!.IsFootnote.Should().Be(footnote); packet.Note.Id.Should().Be(NoteId);
            packet.Note.Address.Should().NotBeNull(); packet.Note.LegacyParagraphIndex.Should().BeNull();
            packet.RootIndex.Should().Be(1); packet.ParagraphIndex.Should().Be(1);
            packet.TablePath.Should().HaveCount(2); packet.TablePath[^1].CellIndex.Should().Be(1);
            packet.TablePath[^1].LogicalColumn.Should().Be(3);
            var leaf = packet.TablePath[^1].Table;
            var before = Snapshot(document); var state = fixture.Owner.Editing.GetCommittedState();
            var changed = 0; main.DocumentChanged += OnChanged;
            try
            {
                SelectRow(fixture.Window, row);
                var noteEditor = fixture.Notes.CurrentEditor.Should().NotBeNull().And.BeOfType<DocumentView>().Which;
                fixture.Window.FocusManager!.GetFocusedElement().Should().BeSameAs(noteEditor, "the synchronous note host boundary was {0}", fixture.NavigationBoundary);
                noteEditor.IsLiveNoteBindingCurrent.Should().BeTrue(); noteEditor.IsEditingLocked.Should().Be(readOnly);
                noteEditor.CaretTableCell().Should().NotBeNull();
                noteEditor.CaretTableCell()!.Value.Table.Should().BeSameAs(leaf);
                noteEditor.CaretTableCell()!.Value.ColumnIndex.Should().Be(1);
                AssertTargetSelection(noteEditor, row.Entry.Paragraph);
                Snapshot(document).Should().Be(before); fixture.Owner.Editing.GetCommittedState().Should().Be(state);
                main.CanUndo.Should().BeFalse(); main.CanRedo.Should().BeFalse(); changed.Should().Be(0);
            }
            finally { main.DocumentChanged -= OnChanged; }
            void OnChanged() => changed++;
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task LegacyDuplicateParagraphUsesTheCapturedSecondOccurrenceIndex(bool footnote) =>
        InWindow(footnote, ordered: false, duplicate: true, fixture =>
        {
            var document = fixture.Owner.Document;
            var rows = ReviewRows(fixture.Window);
            rows.Should().HaveCount(2);
            rows[0].Entry.Paragraph.Should().BeSameAs(rows[1].Entry.Paragraph);
            var row = rows[1]; var target = row.Entry.Paragraph;
            var first = RevisionList.ResolveNavigationTarget(document, rows[0].Entry)!;
            var second = RevisionList.ResolveNavigationTarget(document, row.Entry)!;
            first.Note!.LegacyParagraphIndex.Should().Be(1); second.Note!.LegacyParagraphIndex.Should().Be(2);
            second.Note.Address.Should().BeNull(); second.TablePath.Should().BeEmpty();
            var before = Snapshot(document); var state = fixture.Owner.Editing.GetCommittedState();
            SelectRow(fixture.Window, row);
            var editor = fixture.Notes.CurrentEditor.Should().NotBeNull().And.BeOfType<DocumentView>().Which;
            fixture.Window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor, "the synchronous note host boundary was {0}", fixture.NavigationBoundary);
            editor.Document.Blocks.Should().HaveCount(3);
            editor.Document.Blocks[1].Should().BeSameAs(target); editor.Document.Blocks[2].Should().BeSameAs(target);
            AssertTargetSelection(editor, target);
            // Shift+End proves the paragraph object; Home then Shift+Up distinguishes its physical
            // occurrence from the earlier alias without manufacturing an internal caret context.
            Press(editor, Key.Home); Press(editor, Key.Up, KeyModifiers.Shift); Layout(fixture.Window);
            editor.GetSelectionRichSnapshot().Ranges.Should().NotBeEmpty().And.OnlyContain(range => ReferenceEquals(range.Paragraph, target));
            editor.SelectedText.Should().Contain(Token);
            Snapshot(document).Should().Be(before); fixture.Owner.Editing.GetCommittedState().Should().Be(state);
            fixture.Window.Editor.CanUndo.Should().BeFalse(); fixture.Window.Editor.CanRedo.Should().BeFalse();
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData("kind")]
    [InlineData("id")]
    [InlineData("body-rebind")]
    public Task CaretCallbackCannotRetargetOldNoteNavigationOrRefocusTheBody(string change) =>
        InWindow(footnote: true, ordered: false, duplicate: false, fixture =>
        {
            var main = fixture.Window.Editor; var document = fixture.Owner.Document;
            var row = ReviewRow(fixture.Window); var notes = fixture.Notes;
            notes.ShowAndSelect(true, OtherId); Layout(fixture.Window);
            var editor = notes.CurrentEditor.Should().NotBeNull().And.BeOfType<DocumentView>().Which;
            var replacement = ReplacementDocument();
            var sourceBefore = Snapshot(document); var replacementBefore = Snapshot(replacement);
            var state = fixture.Owner.Editing.GetCommittedState(); var reentered = false;
            editor.CaretMoved += OnCaret;
            try
            {
                SelectRow(fixture.Window, row, requireRetainedRow: false);
                reentered.Should().BeTrue();
                Snapshot(document).Should().Be(sourceBefore); Snapshot(replacement).Should().Be(replacementBefore);
                if (change == "body-rebind") fixture.Owner.IsDisposed.Should().BeTrue("the unscoped load retires the last old file-window owner");
                else fixture.Owner.Editing.GetCommittedState().Should().Be(state);
                main.CanUndo.Should().BeFalse(); main.CanRedo.Should().BeFalse();
                fixture.Window.FocusManager!.GetFocusedElement().Should().NotBeSameAs(main);
                if (change == "body-rebind")
                {
                    main.Document.Should().BeSameAs(replacement);
                    main.CellCaretInfo.Should().BeNull(); main.SelectedText.Should().BeEmpty();
                }
                else
                {
                    main.Document.Should().BeSameAs(document);
                    notes.CurrentEditor.Should().BeSameAs(editor); editor.IsLiveNoteBindingCurrent.Should().BeTrue();
                    var expected = change == "kind" ? document.Endnotes[NoteId].Content[0] : document.Footnotes[OtherId].Content[0];
                    editor.Document.Blocks[0].Should().BeSameAs(expected);
                    Press(editor, Key.End, KeyModifiers.Shift); Layout(fixture.Window);
                    editor.SelectedText.Should().Contain("OTHER_NOTE").And.NotContain(Token);
                    editor.GetSelectionRichSnapshot().Ranges.Should().NotBeEmpty().And.OnlyContain(range => ReferenceEquals(range.Paragraph, expected));
                }
            }
            finally { editor.CaretMoved -= OnCaret; }
            void OnCaret()
            {
                if (reentered) return;
                reentered = true;
                if (change == "body-rebind") main.LoadDocument(replacement);
                else notes.ShowAndSelect(change != "kind", change == "kind" ? NoteId : OtherId);
            }
            return Task.CompletedTask;
        });

    private static void AssertTargetSelection(DocumentView editor, Paragraph target)
    {
        editor.SelectedText.Should().BeEmpty(); editor.CurrentParagraphStyleId.Should().Be(TargetStyle);
        editor.CaretLeft.Should().BeGreaterThan(0); editor.CaretTop.Should().BeGreaterThan(0);
        Press(editor, Key.End, KeyModifiers.Shift);
        editor.SelectedText.Should().Contain(Token);
        editor.GetSelectionRichSnapshot().Ranges.Should().NotBeEmpty().And.OnlyContain(range => ReferenceEquals(range.Paragraph, target));
    }

    private static TextDocument CreateDocument(bool footnote, bool ordered)
    {
        var document = ReplacementDocument();
        var body = (Paragraph)document.Blocks[0];
        body.Runs.Add(ModelRun.FootnoteReference(NoteId)); body.Runs.Add(ModelRun.FootnoteReference(OtherId));
        body.Runs.Add(ModelRun.EndnoteReference(NoteId)); body.Runs.Add(ModelRun.EndnoteReference(OtherId));
        var target = Text(Token, true); var run = target.Runs.Single();
        run.Revision = RevisionKind.Inserted; run.RevisionAuthor = "Note navigation reviewer"; run.RevisionDateXml = "2026-01-02T03:04:05Z";
        var roots = ordered ? new Block[] { Text("NOTE_ROOT_BEFORE"), Wrap(Leaf(target)), Text("NOTE_ROOT_AFTER") }
            : new Block[] { Text("NOTE_FIRST"), target };
        if (footnote)
            document.Footnotes[NoteId] = ordered ? Footnote.FromOrderedBlocks(NoteId, roots)
                : new Footnote(NoteId) { Content = { (Paragraph)roots[0], target } };
        else
            document.Endnotes[NoteId] = ordered ? Endnote.FromOrderedBlocks(NoteId, roots)
                : new Endnote(NoteId) { Content = { (Paragraph)roots[0], target } };
        if (!footnote) document.Footnotes[NoteId] = new Footnote(NoteId) { Content = { Text("OTHER_NOTE_KIND") } };
        else document.Endnotes[NoteId] = new Endnote(NoteId) { Content = { Text("OTHER_NOTE_KIND") } };
        document.Footnotes[OtherId] = new Footnote(OtherId) { Content = { Text("OTHER_NOTE_ID") } };
        document.Endnotes[OtherId] = new Endnote(OtherId) { Content = { Text("OTHER_NOTE_ID") } };
        return document;
    }
    private static TextDocument ReplacementDocument()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.TrackRevisions = false;
        document.Styles[TargetStyle] = new DocumentStyle { Id = TargetStyle, Name = TargetStyle, Run = DocumentEmbeddedFontTests.Formatting() };
        document.Styles[OtherStyle] = new DocumentStyle { Id = OtherStyle, Name = OtherStyle, Run = DocumentEmbeddedFontTests.Formatting() };
        document.Blocks.Add(Text("BODY_ANCHOR")); document.Blocks.Add(Text("AWAY_BODY")); return document;
    }
    private static Paragraph Text(string value, bool target = false) => new()
    { StyleId = target ? TargetStyle : OtherStyle, Runs = { new ModelRun(value, DocumentEmbeddedFontTests.Formatting()) } };
    private static Table Leaf(Paragraph target)
    {
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 280;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.AddRange([70, 70, 70, 70]);
        table.Rows[0].GridBefore = 1; table.Rows[0].Cells[0].GridSpan = 2;
        table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(Text("CELL_DECOY"));
        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(Text("CELL_FIRST"));
        table.Rows[0].Cells[1].Paragraphs.Add(target); return table;
    }
    private static Table Wrap(Table nested)
    {
        var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 320;
        table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(320);
        var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(Text("OUTER_AFTER"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0); return table;
    }

    private static ReviewingPane.RevisionItemView ReviewRow(MainWindow window) => ReviewRows(window).Should().ContainSingle().Which;
    private static ReviewingPane.RevisionItemView[] ReviewRows(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));
        tabs.ApplyTemplate(); tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        Layout(window); tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review")); Layout(window);
        var button = window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, "freew.reviewing-pane") && item.IsVisible);
        button.IsEnabled.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Layout(window);
        var pane = window.GetVisualDescendants().OfType<ReviewingPane>().Single(); pane.IsVisible.Should().BeTrue();
        var list = pane.GetVisualDescendants().OfType<ListBox>().Single();
        return list.Items.Cast<ReviewingPane.RevisionItemView>().ToArray();
    }
    private static void SelectRow(MainWindow window, ReviewingPane.RevisionItemView row, bool requireRetainedRow = true)
    {
        var list = window.GetVisualDescendants().OfType<ReviewingPane>().Single().GetVisualDescendants().OfType<ListBox>().Single();
        list.SelectedIndex = -1; Layout(window);
        // Resolution buttons are correctly disabled for read-only sources. The ordinary sort
        // control can receive focus without selecting a revision or exercising a mutation route.
        var sort = window.GetVisualDescendants().OfType<ReviewingPane>().Single().GetVisualDescendants().OfType<ComboBox>().Single();
        sort.IsEffectivelyVisible.Should().BeTrue(); sort.IsEnabled.Should().BeTrue(); sort.Focus().Should().BeTrue();
        list.SelectedIndex.Should().Be(-1); list.Items.Cast<object>().Should().Contain(row);
        list.SelectedItem = row; Layout(window);
        if (requireRetainedRow) list.SelectedItem.Should().BeSameAs(row);
    }
    private static void Press(DocumentView editor, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
    private static void Layout(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private sealed record Fixture(MainWindow Window, OpenDocumentFileSession Owner, NotesPane Notes)
    {
        public string NavigationBoundary { get; set; } = "request event was not observed";
    }
    private static Task InWindow(bool footnote, bool ordered, bool duplicate, Func<Fixture, Task> action) => Session.Dispatch<bool>(async () =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(NativeNoteRevisionNavigationTests));
        var path = Path.Combine(temporary.Path, "source.docx"); DocxWriter.Write(CreateDocument(footnote, ordered), path);
        using (var zip = ZipFile.OpenRead(path))
            foreach (var name in new[] { "docProps/core.xml", "docProps/app.xml" })
                if (zip.GetEntry(name) is { } entry)
                {
                    using var stream = entry.Open();
                    XDocument.Load(stream).Descendants().Where(element => element.Name.LocalName is
                        "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                        .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
                }
        var document = DocxReader.Read(path);
        var initial = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        initial.Paragraph.PlainText.Should().Be(Token); initial.Paragraph.StyleId.Should().Be(TargetStyle);
        if (duplicate)
        {
            var content = footnote ? document.Footnotes[NoteId].Content : document.Endnotes[NoteId].Content;
            (footnote ? document.Footnotes[NoteId].OrderedStory : document.Endnotes[NoteId].OrderedStory).Should().BeNull();
            content.Add(initial.Paragraph); // An actual public legacy Content occurrence; DOCX cannot encode reference aliasing.
        }
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        var autosaves = new List<FreeWAutosaveSession>();
        FreeWAutosaveSession CreateAutosave(AutosaveDocumentPorts<TextDocument> ports)
        {
            var session = new FreeWAutosaveSession(ports, store, "note-nav-" + Guid.NewGuid().ToString("N"));
            autosaves.Add(session); return session;
        }
        using var owner = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow(),
            autosave: new(CreateAutosave));
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                documentFileSession: owner, createAutosaveSession: CreateAutosave,
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json"))) { Width = 1920, Height = 1100 };
            window.Show(); Layout(window); window.Editor.Document.Should().BeSameAs(document);
            var notes = window.GetVisualDescendants().OfType<NotesPane>().Single();
            var fixture = new Fixture(window, owner, notes);
            window.Editor.NoteRevisionNavigationRequested += CaptureBoundary;
            try { await action(fixture); }
            finally { window.Editor.NoteRevisionNavigationRequested -= CaptureBoundary; }
            void CaptureBoundary(object? sender, DocumentView.NoteRevisionNavigationRequestedEventArgs request)
            {
                // The owning host subscribed in its constructor; this observes its synchronous
                // result before SelectRow performs the ordinary dispatcher/layout settlement.
                var editor = notes.CurrentEditor;
                var topLevel = editor is null ? null : TopLevel.GetTopLevel(editor);
                fixture.NavigationBoundary = JsonSerializer.Serialize(new
                {
                    request.Handled, request.IsCurrent, editorPresent = editor is not null,
                    noteKind = request.Target.Note?.IsFootnote, noteId = request.Target.Note?.Id,
                    topLevel = topLevel?.GetType().FullName, isOwningWindow = ReferenceEquals(topLevel, window),
                    visualParent = editor?.GetVisualParent()?.GetType().FullName,
                    visible = editor?.IsEffectivelyVisible, enabled = editor?.IsEffectivelyEnabled,
                    focusable = editor?.Focusable, focused = editor?.IsFocused,
                    width = editor?.Bounds.Width, height = editor?.Bounds.Height,
                    measureValid = editor?.IsMeasureValid, arrangeValid = editor?.IsArrangeValid,
                });
            }
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try
                {
                    window.Close(); var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
                    while (window.IsVisible && DateTime.UtcNow < deadline) { Layout(window); await Task.Delay(5); }
                    window.IsVisible.Should().BeFalse();
                }
                catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var session in autosaves) try { session.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { app.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
        return true;
    }, CancellationToken.None);

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.TrackRevisions, document.Protection, document.MarkedAsFinal,
        body = document.Blocks.Select(BlockState).ToArray(),
        foot = document.Footnotes.Select(pair => new { pair.Key, roots = (pair.Value.OrderedBlocks ?? pair.Value.Content.Cast<Block>().ToArray()).Select(BlockState).ToArray() }).ToArray(),
        end = document.Endnotes.Select(pair => new { pair.Key, roots = (pair.Value.OrderedBlocks ?? pair.Value.Content.Cast<Block>().ToArray()).Select(BlockState).ToArray() }).ToArray(),
    });
    private static object BlockState(Block block) => block switch
    {
        Paragraph paragraph => new { paragraph.StyleId, paragraph.Formatting, paragraph.MarkFormatting, paragraph.MarkRevision,
            paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml, paragraph.ParagraphFormatRevision,
            runs = paragraph.Runs.Select(run => new { run.Text, run.StyleId, run.Formatting, run.Revision, run.RevisionAuthor,
                run.RevisionDateXml, run.FormatRevision, run.NoteReferenceMark, run.FootnoteId, run.EndnoteId }).ToArray() },
        Table table => new { table.AutoFit, table.PreferredWidthPt, widths = table.ColumnWidthsPt.ToArray(), rows = table.Rows.Select(row => new
            { row.GridBefore, row.GridAfter, cells = row.Cells.Select(cell => new { cell.GridSpan,
                paragraphs = cell.Paragraphs.Select(BlockState).ToArray(), nested = cell.NestedTables.Select(BlockState).ToArray(),
                offsets = cell.NestedTableParagraphOffsets.ToArray() }).ToArray() }).ToArray() },
        _ => throw new InvalidOperationException("Unexpected note navigation fixture block."),
    };
}
