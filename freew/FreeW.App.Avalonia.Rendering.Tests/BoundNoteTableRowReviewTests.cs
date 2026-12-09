using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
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

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class BoundNoteTableRowReviewTests
{
    private const int NoteId = 7;
    private const int OtherId = 8;
    private const string Author = "Review";
    private const string Date = "2026-01-01T00:00:00Z";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PublicBoundNoteRowReviewUsesCanonicalHistoryAndRetiresOldProjectionEntries(bool footnote) => Session.Dispatch(() =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(BoundNoteTableRowReviewTests));
        var document = Source(footnote); var table = Roots(document, footnote).OfType<Table>().Single();
        var rows = table.Rows.ToArray(); var roots = Roots(document, footnote).ToArray();
        var noteObject = NoteObject(document, footnote); var body = document.Blocks[0]; var bodyBefore = JsonSerializer.Serialize((object)body);
        var otherBefore = OtherSnapshot(document, footnote); var initialCatalog = document.Styles.ToArray();
        var initialCatalogSnapshot = JsonSerializer.Serialize(initialCatalog);
        AssertPending(table); AssertExport(document, footnote, ["ROW_A", "ROW_B"], pending: true);
        var canonical = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        canonical.Target.Should().Be(RevisionEntryTarget.TableRow); canonical.Kind.Should().Be(RevisionEntryKind.Insertion);
        canonical.Run.Should().BeNull(); canonical.Paragraph.Should().BeSameAs(rows[1].Cells[0].Paragraphs[0]);
        var beforeShell = Snapshot(document, footnote, includeCatalog: false);
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery")); var autosaves = new List<FreeWAutosaveSession>();
        FreeWAutosaveSession CreateAutosave(AutosaveDocumentPorts<TextDocument> ports)
        { var session = new FreeWAutosaveSession(ports, store, "note-row-" + Guid.NewGuid().ToString("N")); autosaves.Add(session); return session; }
        using var owner = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow(), autosave: new(CreateAutosave));
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                documentFileSession: owner, promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                createAutosaveSession: CreateAutosave, suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json"))) { Width = 1400, Height = 1000 };
            window.Show(); Pump(window); window.Editor.Document.Should().BeSameAs(document);
            // The real styles gallery seeds NoSpacing during shell construction. Establish the
            // review baseline afterwards, while proving that loading preserved every source value
            // outside that catalog addition and kept the canonical note/table/row owners.
            Snapshot(document, footnote, includeCatalog: false).Should().Be(beforeShell);
            NoteObject(document, footnote).Should().BeSameAs(noteObject); Roots(document, footnote).Should().Equal(roots);
            table.Rows.Should().Equal(rows);
            foreach (var pair in initialCatalog) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            JsonSerializer.Serialize(initialCatalog).Should().Be(initialCatalogSnapshot);
            document.Styles.Keys.Except(initialCatalog.Select(pair => pair.Key), StringComparer.Ordinal).Should().Equal("NoSpacing");
            var catalog = document.Styles.ToArray(); var pending = Snapshot(document, footnote);
            window.Editor.FindNext("BODY_TRAP").Should().BeTrue();
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(footnote, NoteId); Pump(window);
            var editor = pane.CurrentEditor.Should().NotBeNull().And.BeOfType<DocumentView>().Which;
            editor.IsLiveNoteBindingCurrent.Should().BeTrue(); editor.Document.Should().NotBeSameAs(document);
            var projection = editor.Document; projection.Blocks.Should().Equal(roots);
            editor.FindNext("ROW_B").Should().BeTrue(); editor.Focus().Should().BeTrue(); Pump(window);
            var selected = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
            selected.Paragraph.Should().BeSameAs(rows[1].Cells[0].Paragraphs[0]); editor.SelectedText.Should().Be("ROW_B");
            editor.CaretTableCell()!.Value.Table.Should().BeSameAs(table);
            window.Editor.CanUndo.Should().BeFalse(); editor.CanUndo.Should().BeFalse(); owner.IsDirty.Should().BeFalse();
            Snapshot(document, footnote).Should().Be(pending); var initial = owner.Editing.GetCommittedState(); var saved = owner.SavedIdentity;

            // FIRST bound-editor feature oracle; the canonical root already has a real TableRow
            // source above. No RunFormatting surrogate or generic note-bus command is submitted.
            var entry = editor.Revisions.Should().ContainSingle().Which;
            entry.Target.Should().Be(RevisionEntryTarget.TableRow); entry.Kind.Should().Be(RevisionEntryKind.Insertion);
            entry.Author.Should().Be(Author); entry.DateXml.Should().Be(Date); entry.Run.Should().BeNull();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observe = owner.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
            editor.AcceptRevision(entry).Should().BeTrue(); Pump(window);
            AssertRows(table, ["ROW_A", "ROW_B"], pending: false); AssertEnvelope();
            editor.Document.Should().BeSameAs(projection); editor.Revisions.Should().BeEmpty(); owner.IsDirty.Should().BeTrue();
            owner.SavedIdentity.Should().Be(saved); var accepted = owner.Editing.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
            var acceptedSnapshot = Snapshot(document, footnote); AssertExport(document, footnote, ["ROW_A", "ROW_B"], pending: false);
            transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            window.Editor.Undo(); Pump(window); Snapshot(document, footnote).Should().Be(pending); table.Rows.Should().Equal(rows);
            AssertPending(table); owner.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
            window.Editor.CanUndo.Should().BeFalse(); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue(); owner.IsDirty.Should().BeFalse();
            window.Editor.Redo(); Pump(window); Snapshot(document, footnote).Should().Be(acceptedSnapshot);
            owner.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity); AssertEnvelope();
            window.Editor.Undo(); Pump(window); Snapshot(document, footnote).Should().Be(pending);

            var rejecting = editor.Revisions.Should().ContainSingle().Which;
            editor.RejectRevision(rejecting).Should().BeTrue(); Pump(window);
            AssertRows(table, ["ROW_A"], pending: false); AssertEnvelope(); editor.Revisions.Should().BeEmpty();
            var rejected = owner.Editing.GetCommittedState(); var rejectedSnapshot = Snapshot(document, footnote);
            rejected.Identity.Should().NotBe(initial.Identity); AssertExport(document, footnote, ["ROW_A"], pending: false);
            window.Editor.Undo(); Pump(window); Snapshot(document, footnote).Should().Be(pending); table.Rows.Should().Equal(rows);
            owner.Editing.GetCommittedState().Identity.Should().Be(initial.Identity); editor.CanUndo.Should().BeFalse();
            window.Editor.Redo(); Pump(window); Snapshot(document, footnote).Should().Be(rejectedSnapshot);
            owner.Editing.GetCommittedState().Identity.Should().Be(rejected.Identity); AssertEnvelope();
            window.Editor.Undo(); Pump(window); Snapshot(document, footnote).Should().Be(pending); AssertPending(table);
            transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Undo,
                DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Undo);

            // Permission changes use the real owning editor; record the current baseline after
            // that intentional operation rather than comparing to an earlier history sequence.
            window.Editor.SetProtection(ProtectionMode.ReadOnly); Pump(window);
            var locked = editor.Revisions.Should().ContainSingle().Which; editor.IsEditingLocked.Should().BeTrue();
            var lockedSnapshot = Snapshot(document, footnote); var lockedState = owner.Editing.GetCommittedState(); var lockedEvents = transitions.Count;
            editor.AcceptRevision(locked).Should().BeFalse(); editor.RejectRevision(locked).Should().BeFalse();
            Snapshot(document, footnote).Should().Be(lockedSnapshot); owner.Editing.GetCommittedState().Should().Be(lockedState);
            transitions.Should().HaveCount(lockedEvents); AssertPending(table);
            window.Editor.SetProtection(ProtectionMode.None); Pump(window);

            var stale = editor.Revisions.Should().ContainSingle().Which; var beforeSwitch = Snapshot(document, footnote);
            var switchState = owner.Editing.GetCommittedState(); var switchEvents = transitions.Count;
            pane.ShowAndSelect(footnote, OtherId); Pump(window);
            pane.CurrentEditor.Should().BeSameAs(editor); editor.IsLiveNoteBindingCurrent.Should().BeTrue();
            editor.Document.Should().NotBeSameAs(projection); editor.Document.Blocks.Should().ContainSingle();
            ((Paragraph)editor.Document.Blocks[0]).PlainText.Should().Be("OTHER_ID");
            editor.AcceptRevision(stale).Should().BeFalse(); editor.RejectRevision(stale).Should().BeFalse();
            Snapshot(document, footnote).Should().Be(beforeSwitch); owner.Editing.GetCommittedState().Should().Be(switchState);
            transitions.Should().HaveCount(switchEvents); AssertPending(table); AssertEnvelope(); faults.Should().BeEmpty();
            AssertExport(document, footnote, ["ROW_A", "ROW_B"], pending: true);

            void AssertEnvelope()
            {
                owner.Document.Should().BeSameAs(document); window!.Editor.Document.Should().BeSameAs(document);
                NoteObject(document, footnote).Should().BeSameAs(noteObject); Roots(document, footnote).Should().Equal(roots);
                document.Blocks[0].Should().BeSameAs(body); JsonSerializer.Serialize((object)body).Should().Be(bodyBefore);
                OtherSnapshot(document, footnote).Should().Be(otherBefore); document.Styles.ToArray().Should().Equal(catalog);
                editor.IsLiveNoteBindingCurrent.Should().BeTrue(); owner.SavedIdentity.Should().Be(saved);
            }
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); Pump(window); } catch (Exception error) { cleanup.Add(error); }
            }
            foreach (var autosave in autosaves) try { autosave.Dispose(); } catch (Exception error) { cleanup.Add(error); }
            try { application.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }, CancellationToken.None);

    private static TextDocument Source(bool footnote)
    {
        TextDocument CompareInput(bool both)
        {
            var input = new TextDocument(); var table = Table.Create(both ? 2 : 1, 1); table.ColumnWidthsPt.Add(180);
            for (var index = 0; index < table.Rows.Count; index++) table.Rows[index].Cells[0] = new TableCell(index == 0 ? "ROW_A" : "ROW_B");
            input.Blocks.Add(table); return input;
        }
        var original = CompareInput(false); var revised = CompareInput(true);
        var beforeOriginal = JsonSerializer.Serialize(original.Blocks.Cast<object>().ToArray());
        var beforeRevised = JsonSerializer.Serialize(revised.Blocks.Cast<object>().ToArray());
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        JsonSerializer.Serialize(original.Blocks.Cast<object>().ToArray()).Should().Be(beforeOriginal);
        JsonSerializer.Serialize(revised.Blocks.Cast<object>().ToArray()).Should().Be(beforeRevised);
        var sourceTable = compared.Blocks.OfType<Table>().Should().ContainSingle().Which; AssertPending(sourceTable);
        var table = (Table)DocumentModelCloner.CloneBlock(sourceTable, RevisionClonePolicy.Preserve); AssertPending(table);
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.TrackRevisions = false;
        var body = new Paragraph("BODY_TRAP");
        body.Runs.Add(footnote ? Run.FootnoteReference(NoteId) : Run.EndnoteReference(NoteId));
        body.Runs.Add(footnote ? Run.FootnoteReference(OtherId) : Run.EndnoteReference(OtherId)); document.Blocks.Add(body);
        Block[] roots = [new Paragraph("NOTE_BEFORE"), table, new Paragraph("NOTE_AFTER")];
        if (footnote)
        {
            document.Footnotes[NoteId] = Footnote.FromOrderedBlocks(NoteId, roots);
            document.Footnotes[OtherId] = new Footnote(OtherId) { Content = { new Paragraph("OTHER_ID") } };
            document.Endnotes[NoteId] = new Endnote(NoteId) { Content = { new Paragraph("OTHER_KIND") } };
        }
        else
        {
            document.Endnotes[NoteId] = Endnote.FromOrderedBlocks(NoteId, roots);
            document.Endnotes[OtherId] = new Endnote(OtherId) { Content = { new Paragraph("OTHER_ID") } };
            document.Footnotes[NoteId] = new Footnote(NoteId) { Content = { new Paragraph("OTHER_KIND") } };
        }
        return document;
    }
    private static IReadOnlyList<Block> Roots(TextDocument document, bool footnote) => footnote
        ? document.Footnotes[NoteId].OrderedStory!.OrderedBlocks : document.Endnotes[NoteId].OrderedStory!.OrderedBlocks;
    private static object NoteObject(TextDocument document, bool footnote) => footnote ? document.Footnotes[NoteId] : document.Endnotes[NoteId];
    private static string OtherSnapshot(TextDocument document, bool footnote) => JsonSerializer.Serialize(new
    { otherId = footnote ? document.Footnotes[OtherId].Content : document.Endnotes[OtherId].Content,
        otherKind = footnote ? document.Endnotes[NoteId].Content : document.Footnotes[NoteId].Content });
    private static string Snapshot(TextDocument document, bool footnote, bool includeCatalog = true) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), note = Roots(document, footnote).Cast<object>().ToArray(),
        other = OtherSnapshot(document, footnote), styles = includeCatalog ? document.Styles.ToArray() : [], document.DefaultRun, document.DefaultParagraph,
        document.Protection, document.MarkedAsFinal, document.TrackRevisions, document.DoNotTrackFormatting });
    private static void AssertPending(Table table)
    {
        AssertRows(table, ["ROW_A", "ROW_B"], pending: true);
        table.Rows[1].RowRevisionAuthor.Should().Be(Author); table.Rows[1].RowRevisionDateXml.Should().Be(Date);
    }
    private static void AssertRows(Table table, string[] texts, bool pending)
    {
        table.Rows.Select(row => row.Cells.Single().Paragraphs.Single().PlainText).Should().Equal(texts);
        table.Rows[0].RowRevision.Should().Be(RevisionKind.None);
        if (pending) table.Rows[1].RowRevision.Should().Be(RevisionKind.Inserted);
        else table.Rows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None && row.RowRevisionAuthor == null && row.RowRevisionDateXml == null);
        table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).SelectMany(p => p.Runs)
            .Should().OnlyContain(run => run.Revision == RevisionKind.None && run.FormatRevision == null);
    }
    private static void AssertExport(TextDocument document, bool footnote, string[] texts, bool pending)
    {
        var before = Snapshot(document, footnote); using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry(footnote ? "word/footnotes.xml" : "word/endnotes.xml")!.Open();
            var note = XDocument.Load(input).Descendants(W + (footnote ? "footnote" : "endnote"))
                .Single(element => (string?)element.Attribute(W + "id") == NoteId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var rowTags = note.Descendants(W + "trPr").SelectMany(e => e.Elements()).Where(e => e.Name == W + "ins" || e.Name == W + "del").ToArray();
            rowTags.Should().HaveCount(pending ? 1 : 0);
            if (pending) { rowTags[0].Name.Should().Be(W + "ins"); ((string?)rowTags[0].Attribute(W + "author")).Should().Be(Author); }
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); var table = Roots(fresh, footnote).OfType<Table>().Single();
        AssertRows(table, texts, pending); if (pending) AssertPending(table);
        Snapshot(document, footnote).Should().Be(before);
    }
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
