using Free.Shared.AppServices;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWDocumentWindowPlannerTests
{
    [Fact]
    public void Avalonia_renderer_wires_new_windows_through_the_portable_planner()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freew", "FreeW.App.Avalonia", "MainWindow.cs"));

        var binding = File.ReadAllText(Path.Combine(root, "freew", "FreeW.App.Avalonia", "MainWindow.DocumentSession.cs"));
        var openWindow = SourceSection(source, "private void OpenNewWindow()",
            "private async Task<bool> OpenNewWindowWithRecoveredSnapshotAsync(");
        // New Window shares the canonical file/editing owner. The portable planner supplies
        // view numbers; its independent-clone API below remains a separate legacy contract.
        openWindow.Should().Contain("var invocation = CaptureFileInvocation()");
        openWindow.Should().Contain("!IsFileInvocationCurrent(invocation) || invocation.Owner is null");
        openWindow.Should().Contain("documentWindowPlanner: _documentWindowPlanner");
        openWindow.Should().Contain("_documentWindowPlanner.ReserveNextViewNumber()");
        openWindow.Should().Contain("documentFileSession: invocation.Owner");
        openWindow.Should().NotContain(".CreateNext(");
        source.Should().Contain("AttachInitialDocumentOwner(documentFileSession)");
        var attach = SourceSection(binding, "private void AttachInitialDocumentOwner(", "private void InstallDocumentOwner(");
        attach.Should().Contain("owner.AttachWindow()");
        attach.Should().Contain("_editor.AttachDocument(owner.Editing)");
        var chrome = SourceSection(binding, "private void SyncDocumentFileChrome()", "private async ValueTask<DocumentNativeLoadReceipt> ReplaceFreshDocumentAsync(");
        chrome.Should().Contain("var state = owner.State");
        chrome.Should().Contain("_fileWorkflow.Workflow.ApplyDocumentState(state.Path, state.IsDirty)");
        source.Should().Contain("ApplicationWindowTitlePolicy.Compose(");
        source.Should().Contain("FreeWDocumentWindowPlanner.FormatWindowSuffix(_documentWindowNumber)");
    }

    private static string SourceSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return source[start..end];
    }

    [Theory]
    [InlineData(true, " [Read-Only]")]
    [InlineData(false, "")]
    public void FormatReadOnlySuffix_MarksOnlyAReadOnlySource(bool isReadOnly, string expected) =>
        FreeWDocumentWindowPlanner.FormatReadOnlySuffix(isReadOnly).Should().Be(expected);

    [Fact]
    public void CreateNext_ClonesLiveDocumentAndPreservesFileState()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        source.Blocks.Add(new Paragraph("unsaved live text"));
        source.Properties.Title = "Live title";
        var planner = new FreeWDocumentWindowPlanner();

        var plan = planner.CreateNext(source, @"C:\docs\draft.docx", isDirty: true);

        plan.Document.Should().NotBeSameAs(source);
        plan.Document.PlainText.Should().Be(source.PlainText);
        plan.Document.Properties.Title.Should().Be("Live title");
        plan.CurrentPath.Should().Be(@"C:\docs\draft.docx");
        plan.IsDirty.Should().BeTrue();
        plan.WindowNumber.Should().Be(2);
        plan.WindowSuffix.Should().Be(" : 2");

        ((Paragraph)plan.Document.Blocks[0]).Runs[0].Text = "changed copy";
        source.PlainText.Should().Contain("unsaved live text");
    }

    [Fact]
    public void CreateNext_AssignsStableIncreasingWindowNumbers()
    {
        var planner = new FreeWDocumentWindowPlanner();
        var source = TextDocument.CreateEmpty();

        var second = planner.CreateNext(source, null, isDirty: false);
        var third = planner.CreateNext(source, null, isDirty: false);

        second.WindowNumber.Should().Be(2);
        second.WindowSuffix.Should().Be(" : 2");
        third.WindowNumber.Should().Be(3);
        third.WindowSuffix.Should().Be(" : 3");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("   ", false)]
    [InlineData("   ", true)]
    [InlineData(@"C:\docs\draft.docx", false)]
    [InlineData(@"C:\docs\draft.docx", true)]
    public void ApplyDocumentState_RestoresPathAndDirtyMatrix(string? path, bool isDirty)
    {
        var changed = 0;
        var workflow = new FileCommandWorkflow(
            maxRecentEntries: () => 10,
            onChanged: () => changed++,
            promptSaveChanges: _ => SaveChangesPrompt.Cancel,
            save: () => false,
            // Isolated store: without one the workflow loads the MACHINE's real recent-files list, so
            // the "no recent entry was added" assertion below failed the moment anything on this machine
            // had opened a document. Mirrors the isolation the autosave tests already use.
            loadRecentFilesStore: () => RecentFilesStore.Load(
                Path.Combine(Path.GetTempPath(), "freew-tests", Guid.NewGuid().ToString("N") + ".json")));

        workflow.ApplyDocumentState(path, isDirty);

        workflow.CurrentPath.Should().Be(string.IsNullOrWhiteSpace(path) ? null : path);
        workflow.IsDirty.Should().Be(isDirty);
        changed.Should().Be(1);
        workflow.RecentEntries.Should().BeEmpty();
    }
}
