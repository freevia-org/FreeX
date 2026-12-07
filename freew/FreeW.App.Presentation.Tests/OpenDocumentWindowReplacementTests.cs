using Free.Shared.AppServices;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class OpenDocumentWindowReplacementTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporary = new(nameof(OpenDocumentWindowReplacementTests));
    public void Dispose() => _temporary.Dispose();
    private OpenDocumentFileSession Create(string text) => new(new(Document(text)), new(), autosave: new(ports =>
        new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(Path.Combine(_temporary.Path, Guid.NewGuid().ToString("N"))))));
    private static TextDocument Document(string text) { var d = TextDocument.CreateEmpty(); d.Blocks.Clear(); d.Blocks.Add(new Paragraph(text)); return d; }
    private static OpenDocumentFileOperationHost Host(OpenDocumentFileWindow window) => new(window, () => true,
        ConfirmCloseAsync: _ => ValueTask.FromResult(SaveChangesPrompt.DontSave));
    private static void Edit(DocumentEditingSession view, string text) =>
        view.Commands.Execute(new InsertParagraphCommand(view.Document.Blocks.Count, new Paragraph(text)));

    [Fact]
    public async Task ReplacingOneViewPreservesThePeersCanonicalHistoryAndKeepsTheNewSourceIndependent()
    {
        using var old = Create("old"); using var next = Create("new"); var first = old.AttachWindow(); var peer = old.AttachWindow();
        var view = new DocumentEditingSession(); var peerView = new DocumentEditingSession();
        using var peerLease = old.Editing.AttachBodyView(peerView); var viewLease = old.Editing.AttachBodyView(view);
        Edit(view, "accepted old edit"); var canonical = old.Document; OpenDocumentFileWindow? nextWindow = null; var current = old;
        var result = await old.ReplaceWindowAsync(Host(first), new(
            () => { viewLease.Dispose(); nextWindow = next.AttachWindow(); viewLease = next.Editing.AttachBodyView(view); return true; },
            () => current = next,
            () => { viewLease.Dispose(); viewLease = old.Editing.AttachBodyView(view); current = old; }));
        result.Adopted.Should().BeTrue(); result.Exception.Should().BeNull(); current.Should().BeSameAs(next);
        first.IsCurrent.Should().BeFalse(); peer.IsCurrent.Should().BeTrue(); nextWindow!.IsCurrent.Should().BeTrue();
        old.Document.Should().BeSameAs(canonical); old.WindowCount.Should().Be(1); old.IsDisposed.Should().BeFalse();
        peerView.Commands.Undo().Should().BeTrue(); old.Document.PlainText.Should().NotContain("accepted old edit");
        next.Document.PlainText.Should().Contain("new"); Edit(view, "independent new edit");
        old.Document.PlainText.Should().NotContain("independent new edit"); viewLease.Dispose();
    }

    [Fact]
    public async Task DeclinedStagingRestoresThePreviousAttachmentAndRetainsLastWindowMembership()
    {
        using var old = Create("old"); var window = old.AttachWindow(); var rollbacks = 0; var commits = 0;
        var result = await old.ReplaceWindowAsync(Host(window), new(() => false, () => commits++, () => rollbacks++));
        result.Adopted.Should().BeFalse(); commits.Should().Be(0); rollbacks.Should().Be(1);
        old.IsDisposed.Should().BeFalse(); old.WindowCount.Should().Be(1); window.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task AThrowingNativeStageRestoresTheRealPreviousViewWithoutDiscardingItsAcceptedCommands()
    {
        using var old = Create("old"); using var next = Create("new"); var window = old.AttachWindow();
        var view = new DocumentEditingSession(); var lease = old.Editing.AttachBodyView(view); Edit(view, "retained history");
        var result = await old.ReplaceWindowAsync(Host(window), new(
            () => { lease.Dispose(); lease = next.Editing.AttachBodyView(view); throw new InvalidOperationException("native stage failed"); },
            () => throw new InvalidOperationException("must not commit"),
            () => { lease.Dispose(); lease = old.Editing.AttachBodyView(view); }));
        result.Adopted.Should().BeFalse(); result.Exception.Should().BeOfType<InvalidOperationException>();
        window.IsCurrent.Should().BeTrue(); old.IsDisposed.Should().BeFalse(); view.Document.Should().BeSameAs(old.Document);
        view.Commands.Undo().Should().BeTrue(); old.Document.PlainText.Should().NotContain("retained history"); lease.Dispose();
    }

    [Fact]
    public async Task AcceptedSourceChangeDuringStageRequiresANewDecisionEvenWhenUndoReturnsToTheSameIdentity()
    {
        using var old = Create("old"); var window = old.AttachWindow(); var view = new DocumentEditingSession();
        using var lease = old.Editing.AttachBodyView(view); var identity = old.Editing.GetCommittedState().Identity; var rolledBack = false;
        var result = await old.ReplaceWindowAsync(Host(window), new(
            () => { Edit(view, "reentrant edit"); view.Commands.Undo().Should().BeTrue(); return true; },
            () => throw new InvalidOperationException("stale decision must not commit"), () => rolledBack = true));
        result.Adopted.Should().BeFalse(); rolledBack.Should().BeTrue(); window.IsCurrent.Should().BeTrue();
        old.Editing.GetCommittedState().Identity.Should().Be(identity); old.Document.PlainText.Should().NotContain("reentrant edit");
    }

    [Fact]
    public async Task CanceledLastWindowDecisionDoesNotStageOrStopTheOriginalOwner()
    {
        using var old = Create("old"); var window = old.AttachWindow(); var view = new DocumentEditingSession();
        using var lease = old.Editing.AttachBodyView(view); Edit(view, "unsaved"); var staged = 0;
        var result = await old.ReplaceWindowAsync(Host(window) with { ConfirmCloseAsync = _ => ValueTask.FromResult(SaveChangesPrompt.Cancel) },
            new(() => { staged++; return true; }, () => { }, () => { }));
        result.Adopted.Should().BeFalse(); staged.Should().Be(0); old.IsDirty.Should().BeTrue(); window.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task ARealSaveBeforeFailedStagingKeepsItsActualCheckpointAndOriginalWindow()
    {
        using var old = Create("old"); var window = old.AttachWindow(); var view = new DocumentEditingSession();
        using var lease = old.Editing.AttachBodyView(view); Edit(view, "saved before attachment failure");
        var path = Path.Combine(_temporary.Path, "saved.docx"); var adapter = new DocxFileAdapter();
        var host = Host(window) with { ConfirmCloseAsync = _ => ValueTask.FromResult(SaveChangesPrompt.Save),
            ChooseSaveTargetAsync = _ => ValueTask.FromResult<DocumentSaveTarget?>(new(path, adapter, adapter.Formats[0])) };
        var result = await old.ReplaceWindowAsync(host, new(() => false, () => { }, () => { }));
        result.Adopted.Should().BeFalse(); old.CurrentPath.Should().Be(path); old.IsDirty.Should().BeFalse(); window.IsCurrent.Should().BeTrue();
        DocxReader.Read(path).PlainText.Should().Contain("saved before attachment failure");
        view.Commands.Undo().Should().BeTrue(); old.IsDirty.Should().BeTrue();
    }
}
