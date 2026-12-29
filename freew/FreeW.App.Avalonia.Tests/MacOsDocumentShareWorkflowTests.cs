using FreeW.App.Avalonia;
using FreeW.App.Presentation.Backstage;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsDocumentShareWorkflowTests
{
    [Fact]
    public async Task DirtyDocumentIsSavedBeforeSharingTheRefreshedPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "old.docx");
        var newPath = Path.Combine(Path.GetTempPath(), "new #.docx");
        var dirty = true;
        var events = new List<string>();
        var outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => path, () => dirty, _ => true,
            () => { events.Add("save"); path = newPath; dirty = false; return Task.FromResult(true); },
            () => throw new InvalidOperationException(),
            file => { events.Add(file); return Task.FromResult(true); },
            _ => throw new InvalidOperationException());

        outcome.Should().Be(DocumentShareOutcome.Shown);
        events.Should().Equal("save", newPath);
    }

    [Fact]
    public async Task UnsavedCancellationAndIncompleteSaveNeverShare()
    {
        var saves = 0;
        var shares = 0;
        var outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => null, () => true, _ => false,
            () => throw new InvalidOperationException(),
            () => { saves++; return Task.FromResult(false); },
            _ => { shares++; return Task.FromResult(true); },
            _ => throw new InvalidOperationException());
        outcome.Should().Be(DocumentShareOutcome.Cancelled);
        saves.Should().Be(1);
        shares.Should().Be(0);

        outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => Path.Combine(Path.GetTempPath(), "still-dirty.docx"), () => true, _ => true,
            () => Task.FromResult(true), () => throw new InvalidOperationException(),
            _ => { shares++; return Task.FromResult(true); },
            _ => throw new InvalidOperationException());
        outcome.Should().Be(DocumentShareOutcome.Unavailable);
        shares.Should().Be(0);
    }

    [Fact]
    public async Task PickerFailureFallsBackOnlyForAnExistingSavedFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "folder", "document.docx");
        string? opened = null;
        var outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => path, () => false, _ => true,
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            _ => Task.FromResult(false), folder => opened = folder);
        outcome.Should().Be(DocumentShareOutcome.OpenedContainingFolder);
        opened.Should().Be(Path.GetDirectoryName(path));

        var exists = true;
        opened = null;
        outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => path, () => false, _ => exists,
            () => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            _ => { exists = false; return Task.FromResult(false); }, folder => opened = folder);
        outcome.Should().Be(DocumentShareOutcome.Unavailable);
        opened.Should().BeNull();
    }

    [Fact]
    public void BackstageOffersNativeShareOnlyWhenHostProvidesIt()
    {
        var calls = 0;
        var path = Path.Combine(Path.GetTempPath(), "document.docx");
        var rows = BackstageSharePanePlanner.Build(path, _ => true, () => { }, _ => { }, () => { }, () => { },
            () => calls++);
        var action = rows[0].Actions[0];
        action.Label.Should().Be("Share…");
        action.Invoke();
        calls.Should().Be(1);

        var fallback = BackstageSharePanePlanner.Build(path, _ => true, () => { }, _ => { }, () => { }, () => { });
        fallback[0].Actions[0].Label.Should().Be("Open Containing Folder");
    }
}
