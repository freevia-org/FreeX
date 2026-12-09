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
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Options;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteSelectedClearFormattingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("legacy", true, false, false)]
    [InlineData("ordered", true, true, false)]
    [InlineData("cell", false, true, true)]
    public Task PublicSelectedNoteClearUsesCanonicalFormattingHistoryAndReview(
        string location, bool styled, bool track, bool suppress) => Session.Dispatch(() =>
    {
        using var temporary = new TestTemporaryDirectory(nameof(NoteSelectedClearFormattingTests));
        var source = Create(location, styled, track, suppress); var document = source.Document;
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        var autosaves = new List<FreeWAutosaveSession>();
        FreeWAutosaveSession CreateAutosave(AutosaveDocumentPorts<TextDocument> ports)
        {
            var session = new FreeWAutosaveSession(ports, store, "note-format-" + Guid.NewGuid().ToString("N"));
            autosaves.Add(session); return session;
        }
        using var owner = new OpenDocumentFileSession(new OpenDocumentEditingSession(document), new DocumentPersistenceWorkflow(),
            autosave: new(CreateAutosave));
        var application = global::Avalonia.Application.Current!; var theme = new FluentTheme(); application.Styles.Add(theme);
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                documentFileSession: owner, promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
                createAutosaveSession: CreateAutosave,
                suppressStartupRecoveryOffer: true,
                loadDocumentRecentFilesStore: () => RecentFilesStore.Load(Path.Combine(temporary.Path, "recent.json")))
                { Width = 1400, Height = 1000 };
            window.Show(); Pump(window); window.Editor.Document.Should().BeSameAs(document);
            window.Editor.RevisionAuthor = "Note Reviewer";
            window.Editor.FindNext("BODY_TRAP").Should().BeTrue();
            var pane = window.GetVisualDescendants().OfType<NotesPane>().Single();
            pane.ShowAndSelect(true, 7); Pump(window); pane.IsVisible.Should().BeTrue();
            var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single();
            editor.FindNext("TAIL").Should().BeTrue(); editor.Focus().Should().BeTrue(); Pump(window);
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            var original = source.Paragraph.Runs.ToArray(); var before = Snapshot(source.Paragraph);
            var body = Snapshot(source.Body); var other = Snapshot(source.Other);
            var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(styles);
            var noteOwner = NoteStoryOwner.Capture(document, 7, true);
            var roots = noteOwner.Roots.ToArray(); var note = document.Footnotes[7];
            var initial = owner.Editing.GetCommittedState(); var saved = owner.SavedIdentity;
            var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
            using var observe = owner.Editing.ObserveCommittedTransitions(transitions.Add, faults.Add);
            original[2].StyleId.Should().Be(styled ? "CaseUnderline" : null);
            if (styled) original[2].Formatting.Should().BeSameAs(RunFormatting.Default);
            DocumentRunFormattingResolver.Resolve(document, source.Paragraph, original[2]).Underline.Should().BeTrue();
            AssertSelection(); AssertEnvelope(); Export(cleared: false, null);
            owner.IsDirty.Should().BeFalse(); editor.CanUndo.Should().BeFalse(); window.Editor.SelectedText.Should().Be("BODY_TRAP");

            // A public selected literal gesture in the live note, never staged Apply or an IME client.
            editor.ClearFormatting(); Pump(window);
            var accepted = source.Paragraph.Runs.Single(run => run.Text == "TAIL"); var revision = accepted.FormatRevision;
            var shouldTrack = track && !suppress; var after = Snapshot(source.Paragraph);
            AssertCleared(); AssertEnvelope(); AssertSelection();
            var acceptedState = owner.Editing.GetCommittedState(); acceptedState.Identity.Should().NotBe(initial.Identity);
            owner.IsDirty.Should().BeTrue(); owner.SavedIdentity.Should().Be(saved);
            transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit); faults.Should().BeEmpty();
            Export(cleared: true, revision);
            if (shouldTrack)
            {
                var entry = editor.Revisions.Should().ContainSingle().Which;
                entry.Kind.Should().Be(RevisionEntryKind.Formatting); entry.Run.Should().BeSameAs(accepted);
                editor.RejectRevision(entry).Should().BeTrue(); Pump(window);
                Snapshot(source.Paragraph).Should().Be(before); AssertEnvelope(); Export(cleared: false, null);
                var rejectedState = owner.Editing.GetCommittedState(); rejectedState.Identity.Should().NotBe(acceptedState.Identity);
                window.Editor.Undo(); Pump(window); AssertCleared(); Snapshot(source.Paragraph).Should().Be(after);
                accepted.FormatRevision.Should().BeSameAs(revision); owner.Editing.GetCommittedState().Identity.Should().Be(acceptedState.Identity);
                UndoClear(); RedoClear(); window.Editor.Redo(); Pump(window);
                Snapshot(source.Paragraph).Should().Be(before); owner.Editing.GetCommittedState().Identity.Should().Be(rejectedState.Identity);
                owner.IsDirty.Should().BeTrue(); AssertEnvelope(); Export(cleared: false, null);
                transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                    DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo,
                    DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.Redo);
            }
            else
            {
                editor.Revisions.Should().BeEmpty(); UndoClear(); RedoClear();
                transitions.Select(value => value.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                    DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            }
            window.Editor.CanRedo.Should().BeFalse(); faults.Should().BeEmpty();

            void UndoClear()
            {
                window!.Editor.Undo(); Pump(window); source.Paragraph.Runs.Should().Equal(original);
                Snapshot(source.Paragraph).Should().Be(before); owner.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
                owner.IsDirty.Should().BeFalse(); owner.SavedIdentity.Should().Be(saved);
                window.Editor.CanUndo.Should().BeFalse(); window.Editor.CanRedo.Should().BeTrue(); AssertEnvelope(); Export(false, null);
            }
            void RedoClear()
            {
                window!.Editor.Redo(); Pump(window); source.Paragraph.Runs.Single(run => run.Text == "TAIL").Should().BeSameAs(accepted);
                AssertCleared(); Snapshot(source.Paragraph).Should().Be(after);
                owner.Editing.GetCommittedState().Identity.Should().Be(acceptedState.Identity); owner.IsDirty.Should().BeTrue();
                owner.SavedIdentity.Should().Be(saved); AssertEnvelope(); Export(true, revision);
            }
            void AssertCleared()
            {
                accepted.StyleId.Should().NotBe("CaseUnderline"); accepted.Formatting.Should().Be(RunFormatting.Default);
                DocumentRunFormattingResolver.Resolve(document, source.Paragraph, accepted).Underline.Should().BeFalse();
                if (shouldTrack)
                {
                    accepted.FormatRevision.Should().NotBeNull(); accepted.FormatRevision!.PreviousStyleId.Should().Be(styled ? "CaseUnderline" : null);
                    accepted.FormatRevision.PreviousFormatting.Should().Be(original[2].Formatting);
                    accepted.FormatRevision.Author.Should().NotBeNullOrWhiteSpace(); accepted.FormatRevision.DateXml.Should().NotBeNullOrWhiteSpace();
                }
                else accepted.FormatRevision.Should().BeNull();
            }
            void AssertSelection()
            {
                editor.SelectedText.Should().Be("TAIL");
                var range = editor.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(source.Paragraph); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(8);
                range.IncludesParagraphMark.Should().BeFalse();
                if (location == "cell")
                {
                    source.Cell.Should().NotBeNull();
                    var address = noteOwner.ParagraphAddress(range.Paragraph);
                    address.Container.Cell.Should().BeSameAs(source.Cell);
                    noteOwner.ContainerBlocks(address.Container).Should().Contain(source.Paragraph);
                    source.Cell!.Paragraphs.Single().Should().BeSameAs(source.Paragraph);
                }
            }
            void AssertEnvelope()
            {
                owner.Document.Should().BeSameAs(document); document.Footnotes[7].Should().BeSameAs(note);
                document.Blocks[0].Should().BeSameAs(source.Body); document.Footnotes[8].Content.Single().Should().BeSameAs(source.Other);
                NoteStoryOwner.Capture(document, 7, true).Roots.Should().Equal(roots);
                NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(source.Paragraph).IsCurrent.Should().BeTrue();
                source.Paragraph.PlainText.Should().Be("DROPTAIL"); Snapshot(source.Body).Should().Be(body); Snapshot(source.Other).Should().Be(other);
                source.Paragraph.MarkFormatting.Should().BeSameAs(source.Mark);
                source.Paragraph.Runs[0].NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Footnote);
                source.Paragraph.Runs[0].StyleId.Should().Be("MarkerCharacter"); source.Paragraph.Runs[0].Formatting.Should().BeSameAs(original[0].Formatting);
                source.Paragraph.Runs.Single(run => run.Text == "DROP").Formatting.Should().BeSameAs(original[1].Formatting);
                document.Styles.ToArray().Should().Equal(styles); JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
                document.TrackRevisions.Should().Be(track); document.DoNotTrackFormatting.Should().Be(suppress);
                if (source.Cell is not null) source.Cell.Paragraphs.Single().Should().BeSameAs(source.Paragraph);
            }
            void Export(bool cleared, FormatRevision? expectedRevision)
            {
                var raw = Snapshot(source.Paragraph); using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
                using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
                {
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    using var stream = zip.GetEntry("word/footnotes.xml")!.Open(); var xml = XDocument.Load(stream);
                    var run = xml.Descendants(w + "r").Single(element => (string?)element.Element(w + "t") == "TAIL");
                    var properties = run.Element(w + "rPr"); var style = (string?)properties?.Element(w + "rStyle")?.Attribute(w + "val");
                    if (cleared) style.Should().NotBe("CaseUnderline"); else style.Should().Be(styled ? "CaseUnderline" : null);
                    var changes = properties?.Elements(w + "rPrChange").ToArray() ?? [];
                    changes.Should().HaveCount(expectedRevision is null ? 0 : 1);
                    if (expectedRevision is not null)
                        ((string?)changes[0].Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val"))
                            .Should().Be(styled ? "CaseUnderline" : null);
                }
                bytes.Position = 0; var fresh = DocxReader.Read(bytes);
                var loaded = TextDocumentStoryTraversal.EnumerateParagraphs(fresh, TextDocumentStorySubset.Footnotes,
                    TextDocumentStoryTraversalOptions.IncludeNestedTables).Single(paragraph => paragraph.PlainText == "DROPTAIL");
                var tail = loaded.Runs.Single(run => run.Text == "TAIL");
                if (cleared) tail.StyleId.Should().NotBe("CaseUnderline"); else tail.StyleId.Should().Be(styled ? "CaseUnderline" : null);
                DocumentRunFormattingResolver.Resolve(fresh, loaded, tail).Underline.Should().Be(!cleared);
                tail.Formatting.Italic.Should().Be(!cleared && !styled);
                if (expectedRevision is null) tail.FormatRevision.Should().BeNull();
                else
                {
                    tail.FormatRevision.Should().NotBeNull(); tail.FormatRevision!.PreviousStyleId.Should().Be(expectedRevision.PreviousStyleId);
                    tail.FormatRevision.PreviousFormatting.Should().Be(expectedRevision.PreviousFormatting);
                    tail.FormatRevision.Author.Should().Be(expectedRevision.Author); tail.FormatRevision.DateXml.Should().Be(expectedRevision.DateXml);
                }
                Snapshot(source.Paragraph).Should().Be(raw);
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

    private sealed record Source(TextDocument Document, Paragraph Body, Paragraph Paragraph, Paragraph Other, TableCell? Cell, RunFormatting Mark);
    private static Source Create(string location, bool styled, bool track, bool suppress)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting(); document.TrackRevisions = track; document.DoNotTrackFormatting = suppress;
        document.Styles["CaseUnderline"] = new DocumentStyle { Id = "CaseUnderline", Name = "Case Underline",
            Type = StyleType.Character, Run = new() { Underline = true } };
        document.Styles["MarkerCharacter"] = new DocumentStyle { Id = "MarkerCharacter", Name = "Marker Character", Type = StyleType.Character };
        var body = new Paragraph("BODY_TRAP"); body.Runs.Add(ModelRun.FootnoteReference(7)); body.Runs.Add(ModelRun.FootnoteReference(8)); document.Blocks.Add(body);
        var mark = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 16 };
        var paragraph = new Paragraph { MarkFormatting = mark };
        paragraph.Runs.Add(new ModelRun("", DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 7 })
            { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "MarkerCharacter" });
        paragraph.Runs.Add(new ModelRun("DROP", DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#235F91" }));
        paragraph.Runs.Add(new ModelRun("TAIL", styled ? RunFormatting.Default : RunFormatting.Default with { Underline = true, Italic = true })
            { StyleId = styled ? "CaseUnderline" : null });
        TableCell? cell = null; Block root = paragraph;
        if (location == "cell")
        {
            var table = Table.Create(1, 1); table.AutoFit = AutoFitMode.Fixed; table.PreferredWidthPt = 300;
            table.ColumnWidthsPt.Clear(); table.ColumnWidthsPt.Add(300);
            cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(paragraph); root = table;
        }
        document.Footnotes[7] = location == "legacy" ? new Footnote(7) { Content = { paragraph } } : Footnote.FromOrderedBlocks(7, [root]);
        var other = new Paragraph("OTHER_NOTE"); document.Footnotes[8] = new Footnote(8) { Content = { other } };
        return new(document, body, paragraph, other, cell, mark);
    }
    private static string Snapshot(Paragraph paragraph) => JsonSerializer.Serialize(paragraph);
    private static void Pump(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
}
