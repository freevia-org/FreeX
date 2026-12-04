using Free.Shared.AppServices;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

/// <summary>
/// Exercises the document/dirty-generation ports used by the normal Avalonia autosave adapter.
/// Snapshot calls represent successive periodic ticks; this does not exercise a native timer or prompt.
/// </summary>
public sealed class FreeWLiveNoteAutosaveLifecycleTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporaryDirectory = new(nameof(FreeWLiveNoteAutosaveLifecycleTests));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PeriodicSnapshotsIncludeLaterAcceptedNoteEditsAndUndoWhileTheDocumentStaysDirty(bool footnote)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var body = new Paragraph("BODY");
        body.Runs.Add(footnote ? Run.FootnoteReference(47) : Run.EndnoteReference(47));
        document.Blocks.Add(body);
        var bodyText = body.PlainText; // The body reference's raw Text caches its source ID.
        var kind = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote;
        var marker = RunFormatting.Default with { FontSizePt = 7, VerticalAlign = VerticalAlign.Superscript };
        var typing = RunFormatting.Default with { FontSizePt = 20, ColorHex = "#235F91" };
        var initial = NoteParagraph("initial");
        if (footnote) document.Footnotes.Add(47, new Footnote(47) { Content = { initial } });
        else document.Endnotes.Add(47, new Endnote(47) { Content = { initial } });
        var owner = new DocumentEditingSession();
        owner.LoadDocument(document);
        var note = new DocumentEditingSession();
        note.BindNoteDocument(TextDocument.CreateEmpty(), owner, 47, footnote);
        var dirtyNotifications = 0;
        var workflow = new FileCommandWorkflow(
            maxRecentEntries: () => 10,
            onChanged: () => dirtyNotifications++,
            promptSaveChanges: _ => SaveChangesPrompt.Cancel,
            save: () => false,
            loadRecentFilesStore: () => new RecentFilesStore(Path.Combine(_temporaryDirectory.Path, "recent.json")));
        // Same notification and dirty-generation binding as MainWindow and AutosaveAdapter.
        owner.Changed += workflow.RecordContentChange;
        var store = new AutosaveSnapshotStore(_temporaryDirectory.Path);
        var writes = 0;
        using var autosave = new FreeWAutosaveSession(
            new AutosaveDocumentPorts<TextDocument>(
                GetOriginalFilePath: () => workflow.CurrentPath,
                GetDisplayName: () => "live-note",
                GetIsDirty: () => workflow.IsDirty,
                GetDirtyGeneration: () => workflow.DirtyGeneration,
                ExecuteWithDocument: write => { writes++; write(owner.Document); }),
            store, "live-note");

        workflow.IsDirty.Should().BeFalse();
        autosave.Snapshot();
        File.Exists(store.GetSnapshotPath("live-note")).Should().BeFalse();

        note.Commands.Execute(new ReplaceBlocksCommand(0, 1, [NoteParagraph("first edit")]));
        workflow.IsDirty.Should().BeTrue();
        dirtyNotifications.Should().Be(1);
        AcceptedText().Should().Be("first edit");
        autosave.Snapshot();
        AssertRecovery("first edit");
        writes.Should().Be(1);
        autosave.Snapshot();
        writes.Should().Be(1, "a tick with no new edit should not rewrite the snapshot");

        note.Commands.Execute(new ReplaceBlocksCommand(0, 1, [NoteParagraph("second edit")]));
        workflow.IsDirty.Should().BeTrue();
        dirtyNotifications.Should().Be(1, "another accepted edit does not change the dirty-state UI");
        AcceptedText().Should().Be("second edit");
        autosave.Snapshot();
        AssertRecovery("second edit");
        writes.Should().Be(2);

        owner.Commands.Undo().Should().BeTrue();
        workflow.IsDirty.Should().BeTrue();
        AcceptedText().Should().Be("first edit");
        autosave.Snapshot();
        AssertRecovery("first edit");
        writes.Should().Be(3);

        owner.Commands.Redo().Should().BeTrue();
        autosave.Snapshot();
        AssertRecovery("second edit");
        writes.Should().Be(4);
        dirtyNotifications.Should().Be(1);

        Paragraph NoteParagraph(string text)
        {
            var paragraph = new Paragraph { MarkFormatting = typing };
            paragraph.Runs.Add(new Run(string.Empty, marker) { NoteReferenceMark = kind });
            paragraph.Runs.Add(new Run(text, typing));
            return paragraph;
        }

        string AcceptedText() => (footnote ? document.Footnotes[47].Content : document.Endnotes[47].Content)
            .Single().PlainText;

        void AssertRecovery(string text)
        {
            var recovered = FreeWAutosaveProfile.Session.ReadSnapshot(store.GetSnapshotPath("live-note"));
            recovered.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>()
                .Which.PlainText.Should().Be(bodyText);
            var paragraph = (footnote ? recovered.Footnotes[47].Content : recovered.Endnotes[47].Content).Single();
            paragraph.PlainText.Should().Be(text);
            paragraph.MarkFormatting.Should().Be(typing);
            paragraph.Runs.Should().HaveCount(2);
            paragraph.Runs[0].Text.Should().BeEmpty();
            paragraph.Runs[0].NoteReferenceMark.Should().Be(kind);
            paragraph.Runs[0].Formatting.Should().Be(marker);
            paragraph.Runs[1].Formatting.Should().Be(typing);
            if (footnote) recovered.Endnotes.Should().BeEmpty();
            else recovered.Footnotes.Should().BeEmpty();
        }
    }

    public void Dispose() => _temporaryDirectory.Dispose();
}
