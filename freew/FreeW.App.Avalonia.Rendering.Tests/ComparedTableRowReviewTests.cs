using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Normal public editor/review routes and native DOCX values; no physical Cocoa or Word UI claim.
public sealed class ComparedTableRowReviewTests
{
    private const string Author = "Review";
    private const string Date = "2026-01-01T00:00:00Z";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ComparedTrailingRowIsPubliclyReviewableWithoutInventingCellRunRevisions(bool append) => Session.Dispatch(() =>
    {
        var original = Document(includeLast: !append); var revised = Document(includeLast: append);
        var originalWitness = new InputWitness(original); var revisedWitness = new InputWitness(revised);
        Rows(original).Select(Text).Should().Equal(append ? new[] { "ROW_A" } : new[] { "ROW_A", "ROW_B" });
        Rows(revised).Select(Text).Should().Equal(append ? new[] { "ROW_A", "ROW_B" } : new[] { "ROW_A" });
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        originalWitness.AssertCurrent(); revisedWitness.AssertCurrent();
        var kind = append ? RevisionKind.Inserted : RevisionKind.Deleted;
        var table = compared.Blocks[0].Should().BeOfType<Table>().Which; var pendingRows = table.Rows.ToArray();
        pendingRows.Select(Text).Should().Equal("ROW_A", "ROW_B"); AssertPending(compared, kind);
        pendingRows[0].Should().NotBeSameAs(Rows(original)[0]).And.NotBeSameAs(Rows(revised)[0]);
        AssertDocx(compared, ["ROW_A", "ROW_B"], kind);
        var before = Snapshot(compared);
        using var owner = new OpenDocumentEditingSession(compared);
        using var view = new DocumentView(); view.AttachDocument(owner);
        var window = new Window { Width = 900, Height = 750, Content = view }; window.Show(); Layout(view, window);
        try
        {
            view.Focus().Should().BeTrue(); view.ApplyDisplayForReview(ReviewDisplayMode.AllMarkup);
            view.FindNext("AWAY").Should().BeTrue(); view.SelectedText.Should().Be("AWAY");
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            Snapshot(compared).Should().Be(before); originalWitness.AssertCurrent(); revisedWitness.AssertCurrent();
            var initial = owner.GetCommittedState();

            // FIRST feature oracle: Compare already produced a genuine row mark above. A fake
            // cell Run.Revision would test a different existing capability and is forbidden here.
            var entry = view.Revisions.Should().ContainSingle().Which;
            entry.Kind.Should().Be(append ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion);
            entry.Author.Should().Be(Author); entry.DateXml.Should().Be(Date); entry.Run.Should().BeNull();
            entry.Paragraph.Should().BeSameAs(pendingRows[1].Cells[0].Paragraphs[0]);
            view.HasRevisions.Should().BeTrue(); view.CanResolveRevisions.Should().BeTrue();
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observe = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);
            view.NavigateToRevision(entry); Layout(view, window);
            view.CellCaretInfo.Should().NotBeNull(); view.CellCaretInfo!.Value.Should().Be((0, 1, 0, 0, 0));
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(table); view.SelectedText.Should().BeEmpty();
            double.IsFinite(view.CaretTop).Should().BeTrue(); double.IsFinite(view.CaretLeft).Should().BeTrue();
            view.CaretTop.Should().BeGreaterThan(0); view.CaretLeft.Should().BeGreaterThan(0);
            Snapshot(compared).Should().Be(before); owner.GetCommittedState().Should().Be(initial); transitions.Should().BeEmpty();

            view.AcceptRevision(entry).Should().BeTrue(); Layout(view, window);
            AssertResolved(compared, append ? ["ROW_A", "ROW_B"] : ["ROW_A"]);
            AssertDocx(compared, append ? ["ROW_A", "ROW_B"] : ["ROW_A"], RevisionKind.None);
            var accepted = owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
            var acceptedGraph = table.Rows.ToArray(); var acceptedSnapshot = Snapshot(compared);
            view.Revisions.Should().BeEmpty(); view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            view.Undo(); Layout(view, window); Snapshot(compared).Should().Be(before); table.Rows.Should().Equal(pendingRows);
            AssertPending(compared, kind); owner.GetCommittedState().Identity.Should().Be(initial.Identity);
            view.CanUndo.Should().BeFalse("resolving the row is one public owner-history edit"); view.CanRedo.Should().BeTrue();
            view.Redo(); Layout(view, window); Snapshot(compared).Should().Be(acceptedSnapshot); table.Rows.Should().Equal(acceptedGraph);
            owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
            view.Undo(); Layout(view, window); Snapshot(compared).Should().Be(before); table.Rows.Should().Equal(pendingRows);

            var rejecting = view.Revisions.Should().ContainSingle().Which;
            view.NavigateToRevision(rejecting); Layout(view, window);
            view.CellCaretInfo!.Value.Should().Be((0, 1, 0, 0, 0));
            view.RejectRevision(rejecting).Should().BeTrue(); Layout(view, window);
            AssertResolved(compared, append ? ["ROW_A"] : ["ROW_A", "ROW_B"]);
            AssertDocx(compared, append ? ["ROW_A"] : ["ROW_A", "ROW_B"], RevisionKind.None);
            var rejected = owner.GetCommittedState(); var rejectedGraph = table.Rows.ToArray(); var rejectedSnapshot = Snapshot(compared);
            rejected.Identity.Should().NotBe(initial.Identity); view.Revisions.Should().BeEmpty(); view.CanRedo.Should().BeFalse();
            view.Undo(); Layout(view, window); Snapshot(compared).Should().Be(before); table.Rows.Should().Equal(pendingRows);
            owner.GetCommittedState().Identity.Should().Be(initial.Identity); view.CanUndo.Should().BeFalse();
            view.Redo(); Layout(view, window); Snapshot(compared).Should().Be(rejectedSnapshot); table.Rows.Should().Equal(rejectedGraph);
            owner.GetCommittedState().Identity.Should().Be(rejected.Identity);
            view.Undo(); Layout(view, window); Snapshot(compared).Should().Be(before); AssertPending(compared, kind);

            // An equal replacement is not the physical row captured by an earlier public entry.
            var stale = view.Revisions.Should().ContainSingle().Which;
            view.FindNext("AWAY").Should().BeTrue();
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left }); Layout(view, window);
            view.CellCaretInfo.Should().BeNull(); var top = view.CaretTop; var left = view.CaretLeft;
            var replacement = ((Table)DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve)).Rows[1];
            table.Rows[1] = replacement; var afterIntentionalReplacement = Snapshot(compared); var state = owner.GetCommittedState();
            view.NavigateToRevision(stale); view.AcceptRevision(stale).Should().BeFalse(); view.RejectRevision(stale).Should().BeFalse();
            Snapshot(compared).Should().Be(afterIntentionalReplacement); table.Rows[1].Should().BeSameAs(replacement);
            owner.GetCommittedState().Should().Be(state); view.CellCaretInfo.Should().BeNull();
            view.CaretTop.Should().BeApproximately(top, .01); view.CaretLeft.Should().BeApproximately(left, .01);
            AssertDocx(compared, ["ROW_A", "ROW_B"], kind); AssertPending(compared, kind);
            transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Undo,
                DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo,
                DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Undo);
            faults.Should().BeEmpty(); originalWitness.AssertCurrent(); revisedWitness.AssertCurrent();
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static void AssertPending(TextDocument document, RevisionKind kind)
    {
        var rows = Rows(document); rows.Should().HaveCount(2); rows[0].RowRevision.Should().Be(RevisionKind.None);
        rows[1].RowRevision.Should().Be(kind); rows[1].RowRevisionAuthor.Should().Be(Author); rows[1].RowRevisionDateXml.Should().Be(Date);
        rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs).SelectMany(p => p.Runs)
            .Should().OnlyContain(run => run.Revision == RevisionKind.None && run.FormatRevision == null);
        rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
            .Should().OnlyContain(p => p.MarkRevision == RevisionKind.None && p.ParagraphFormatRevision == null);
        TrackChanges.HasRevisions(document).Should().BeTrue();
    }
    private static void AssertResolved(TextDocument document, string[] texts)
    {
        Rows(document).Select(Text).Should().Equal(texts); Rows(document).Should().OnlyContain(row => row.RowRevision == RevisionKind.None
            && row.RowRevisionAuthor == null && row.RowRevisionDateXml == null); TrackChanges.HasRevisions(document).Should().BeFalse();
    }
    private static void AssertDocx(TextDocument document, string[] texts, RevisionKind pending)
    {
        var before = Snapshot(document); using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(input);
            var rows = xml.Descendants(W + "tr").ToArray(); rows.Should().HaveCount(texts.Length);
            var markers = rows.SelectMany(row => row.Element(W + "trPr")?.Elements() ?? [])
                .Where(e => e.Name == W + "ins" || e.Name == W + "del").ToArray();
            if (pending == RevisionKind.None) markers.Should().BeEmpty();
            else
            {
                var marker = markers.Should().ContainSingle().Which;
                marker.Name.Should().Be(W + (pending == RevisionKind.Inserted ? "ins" : "del"));
                ((string?)marker.Attribute(W + "author")).Should().Be(Author); ((string?)marker.Attribute(W + "date")).Should().Be(Date);
                rows[1].Element(W + "trPr")!.Elements().Should().Contain(marker);
            }
            xml.Descendants(W + "p").SelectMany(e => e.Descendants()).Should().NotContain(e => e.Name == W + "ins" || e.Name == W + "del");
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); Rows(fresh).Select(Text).Should().Equal(texts);
        if (pending == RevisionKind.None) AssertResolved(fresh, texts); else AssertPending(fresh, pending);
        Snapshot(document).Should().Be(before);
    }
    private static TextDocument Document(bool includeLast)
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { FontFamily = "Cambria", FontSizePt = 11 } };
        var table = Table.Create(includeLast ? 2 : 1, 1); table.ColumnWidthsPt.Add(180); table.PreferredWidthPt = 180;
        for (var index = 0; index < table.Rows.Count; index++)
        {
            table.Rows[index].HeightPt = index == 0 ? 20 : 27;
            table.Rows[index].Cells[0] = new TableCell(index == 0 ? "ROW_A" : "ROW_B");
            var paragraph = table.Rows[index].Cells[0].Paragraphs[0];
            paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true };
            paragraph.Runs[0].Formatting = new RunFormatting { FontFamily = "Cambria", FontSizePt = 11,
                Italic = index != 0, ColorHex = index == 0 ? "#112233" : "#445566" };
        }
        document.Blocks.Add(table); document.Blocks.Add(new Paragraph("AWAY")); return document;
    }
    private static List<TableRow> Rows(TextDocument document) => ((Table)document.Blocks[0]).Rows;
    private static string Text(TableRow row) => row.Cells.Single().Paragraphs.Single().PlainText;
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
    private static void Layout(DocumentView view, Window window)
    { window.UpdateLayout(); view.Measure(new Size(900, 750)); view.Arrange(new Rect(0, 0, 900, 750)); }
    private sealed class InputWitness
    {
        private readonly TextDocument _document;
        private readonly Block[] _blocks;
        private readonly TableRow[] _rows;
        private readonly TableCell[] _cells;
        private readonly Paragraph[] _paragraphs;
        private readonly Run[] _runs;
        private readonly RunFormatting[] _formats;
        private readonly ParagraphFormatting[] _paragraphFormats;
        private readonly string _snapshot;
        internal InputWitness(TextDocument document)
        {
            _document = document; _blocks = document.Blocks.ToArray(); _rows = Rows(document).ToArray();
            _cells = _rows.SelectMany(row => row.Cells).ToArray(); _paragraphs = _cells.SelectMany(cell => cell.Paragraphs).ToArray();
            _runs = _paragraphs.SelectMany(p => p.Runs).ToArray(); _formats = _runs.Select(run => run.Formatting).ToArray();
            _paragraphFormats = _paragraphs.Select(p => p.Formatting).ToArray(); _snapshot = Snapshot(document);
        }
        internal void AssertCurrent()
        {
            Snapshot(_document).Should().Be(_snapshot); _document.Blocks.Should().Equal(_blocks); Rows(_document).Should().Equal(_rows);
            _rows.SelectMany(row => row.Cells).Should().Equal(_cells); _cells.SelectMany(cell => cell.Paragraphs).Should().Equal(_paragraphs);
            _paragraphs.SelectMany(p => p.Runs).Should().Equal(_runs); _rows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
            for (var index = 0; index < _runs.Length; index++) _runs[index].Formatting.Should().BeSameAs(_formats[index]);
            for (var index = 0; index < _paragraphs.Length; index++) _paragraphs[index].Formatting.Should().BeSameAs(_paragraphFormats[index]);
        }
    }
}
