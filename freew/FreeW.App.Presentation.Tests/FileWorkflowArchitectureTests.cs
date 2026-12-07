namespace FreeW.App.Presentation.Tests;

public sealed class FileWorkflowArchitectureTests
{
    [Fact]
    public void SharedWorkflowOwnsDocumentExecutionAndLifecyclePublication()
    {
        var source = ReadSource(
            "freew",
            "FreeW.App.Presentation",
            "Shell",
            "FreeWDocumentFileWorkflow.cs");

        source.Should().Contain("public sealed class FreeWDocumentFileWorkflow");
        source.Should().Contain("new DocumentFileExecutionCoordinator(persistence)");
        source.Should().Contain("_lifecycle.MarkSavedWithPath(");
        source.Should().Contain("_lifecycle.MarkDirtyWithPath(result.TargetPath)");
        source.Should().Contain("_persistence.TryResolveSaveTarget(path, filterIndex, out target)");
        source.Should().Contain("_persistence.TryResolveCurrentSaveTarget(path, _ports.GetDocument(), out var target)");
        source.Should().Contain("_persistence.ImportPdfText(path)");
        source.Should().NotContain("System.Windows");
        source.Should().NotContain("Avalonia");
        source.Should().NotContain("DocumentView");
        source.Should().NotContain("OpenFileDialog");
        source.Should().NotContain("SaveFileDialog");
    }

    [Fact]
    public void SharedFeedbackPlannerOwnsFileOutcomeMessagesAndErrorDecisions()
    {
        var source = ReadSource(
            "freew",
            "FreeW.App.Presentation",
            "Shell",
            "FreeWDocumentFileFeedbackPlanner.cs");

        source.Should().Contain("public static class FreeWDocumentFileFeedbackPlanner");
        source.Should().Contain("PlanOpen(");
        source.Should().Contain("PlanImport(");
        source.Should().Contain("PlanSave(");
        source.Should().Contain("PlanSnapshot(");
        source.Should().Contain("SisterAppFileTextPlanner.FormatUnsupportedFileType(");
        source.Should().Contain("SisterAppFileTextPlanner.FormatCommandFailed(");
        source.Should().NotContain("System.Windows");
        source.Should().NotContain("Avalonia");
    }

    [Fact]
    public void RenderersDelegateFileResultAndTargetHandling()
    {
        var session = ReadSource(
            "freew",
            "FreeW.App.Presentation",
            "Shell",
            "FreeWDocumentFileCommandSession.cs");
        var wpf = ReadSource("freew", "FreeW.App.Host", "FileCommands.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "MainWindow.cs");
        var nativeFiles = ReadSource("freew", "FreeW.App.Avalonia", "MainWindow.DocumentSession.cs");
        var canonicalFiles = ReadSource("freew", "FreeW.App.Presentation", "Shell", "OpenDocumentFileSession.cs");

        session.Should().Contain("public sealed class FreeWDocumentFileCommandSession");
        session.Should().Contain("_workflow.OpenPathAsync(path, suppressRecentFiles, templateMode: templateMode)");
        session.Should().Contain("_workflow.ImportPdfTextPathAsync(path)");
        session.Should().Contain("_workflow.SaveCurrentPathAsync(path)");
        session.Should().Contain("_workflow.SavePathAsync(path, filterIndex, kind)");
        session.Should().Contain("FreeWDocumentFileFeedbackPlanner.PlanOpen(");
        session.Should().Contain("FreeWDocumentFileFeedbackPlanner.PlanImport(");
        session.Should().Contain("FreeWDocumentFileFeedbackPlanner.PlanSave(");
        session.Should().Contain("public Task<bool> SaveAsFormatAsync(string preferredExtension)");

        // WPF retains the original portable file-command session. Native New/Open/Import uses
        // that session too, while Save follows the shared canonical document owner and projects
        // its result through the same portable feedback planner.
        wpf.Should().Contain("FreeWDocumentFileCommandSession");
        wpf.Should().Contain("FreeWDocumentFileCommandPorts");
        wpf.Should().Contain("FreeWFileCommandLifecyclePorts");
        wpf.Should().Contain("_fileCommands.SaveAsFormatAsync(");
        wpf.Should().NotContain("FreeWDocumentFileFeedbackPlanner.PlanSave(");
        avalonia.Should().Contain("FreeWDocumentFileCommandSession _fileCommands => CreateCurrentFileCommands()");
        var factory = SourceSection(nativeFiles, "private FreeWDocumentFileCommandSession CreateCurrentFileCommands()",
            "private OpenDocumentFileOperationHost CreateDocumentOperationHost(");
        factory.Should().Contain("var invocation = CaptureFileInvocation()");
        factory.Should().Contain("CreateNativeDocumentWorkflow(invocation)");
        // The return type and named port fields bind both target-typed constructor arguments;
        // requiring a redundant constructor type-name literal would not verify this route.
        factory.Should().Contain("return new(files, new(");
        factory.Should().Contain("CurrentPath: () => invocation.Owner?.CurrentPath");
        factory.Should().Contain("NewAsync:").And.Contain("OpenAsync:");
        factory.Should().Contain("SaveAsync: (_, _) => SaveCurrentDocumentOwnerAsync()");
        factory.Should().Contain("LoadNewDocumentAsync:").And.Contain("PickOpenPathAsync:")
            .And.Contain("PickPdfImportPathAsync:").And.Contain("PickSaveTargetAsync:");
        factory.Should().Contain("PresentFeedback: feedback => ApplyFileFeedback(feedback)");
        avalonia.Should().Contain("_fileCommands.OpenAsync()");
        avalonia.Should().Contain("_fileCommands.ImportPdfTextAsync()");
        avalonia.Should().Contain("SaveAsync() => SaveCurrentDocumentOwnerAsync()");
        avalonia.Should().Contain("SaveAsAsync() => SaveDocumentOwnerAsAsync()");
        avalonia.Should().Contain("SaveDocumentOwnerAsAsync(extension, filterIndex)");
        var save = SourceSection(nativeFiles, "private async Task<bool> SaveCurrentDocumentOwnerAsync()",
            "private bool CompleteDocumentOwnerSave(");
        save.Should().Contain("CaptureFileInvocation()").And.Contain("IsFileInvocationCurrent(invocation)");
        save.Should().Contain("invocation.Owner.SaveAsync(CreateDocumentOperationHost(invocation))");
        save.Should().Contain("invocation.Owner.SaveAsAsync(host, kind)");
        save.Should().Contain("owner.TryResolveSaveTarget(path, filterIndex, out var target)");
        save.Should().Contain("owner.SaveTargetAsync(CreateDocumentOperationHost(invocation), target, kind)");
        var feedback = SourceSection(nativeFiles, "private bool CompleteDocumentOwnerSave(",
            "private void PresentMailMergeDocument(");
        feedback.Should().Contain("IsFileInvocationCurrent(invocation)");
        feedback.Should().Contain("ApplyFileFeedback(FreeWDocumentFileFeedbackPlanner.PlanSave(");
        canonicalFiles.Should().Contain("_persistence.TryResolveCurrentSaveTarget(_path, Document, out var current)");
        canonicalFiles.Should().Contain("_execution.SaveAsync(new DocumentSaveExecutionRequest(Document, target, kind,");

        foreach (var renderer in new[] { wpf, avalonia + nativeFiles })
        {
            renderer.Should().NotContain("FreeWDocumentFileFeedbackPlanner.PlanOpen(");
            renderer.Should().NotContain("FreeWDocumentFileFeedbackPlanner.PlanImport(");
        }

        foreach (var renderer in new[] { wpf, avalonia + nativeFiles })
        {
            renderer.Should().NotContain("new DocumentOpenExecutionRequest(");
            renderer.Should().NotContain("new DocumentSaveExecutionRequest(");
            renderer.Should().NotContain("_persistence.Save(");
            renderer.Should().NotContain("_documentPersistence.Save(");
            renderer.Should().NotContain("DocumentFileFormatResolver.FindSaveAdapter(");
            renderer.Should().NotContain("RecentFilesStore.Load(");
            renderer.Should().NotContain("execution.Outcome == DocumentFileExecutionOutcome.UnsupportedFormat");
            renderer.Should().NotContain("HandleSaveResult(");
        }

        (avalonia + nativeFiles).Should().NotContain("SaveAsWithFormatAsync(");
        (avalonia + nativeFiles).Should().NotContain("_documentPersistence.TryGetSaveFormat(");
    }

    // r174-shared-protection-readonly F2 (host wiring): both renderers must actually SHOW the
    // read-only state DocumentPersistenceWorkflow.Open now computes. Before this, the flag reached
    // FreeWDocumentFileWorkflow and stopped there -- a read-only document looked identical to an
    // editable one in both shells. The suffix itself is unit-tested in
    // FreeWDocumentWindowPlannerTests; this pins that each host composes it into its title.
    [Fact]
    public void RenderersSurfaceTheReadOnlySourceMarkerInTheWindowTitle()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "MainWindow.cs");
        var wpfFileCommands = ReadSource("freew", "FreeW.App.Host", "FileCommands.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "MainWindow.cs");

        wpfFileCommands.Should().Contain(
            "public bool IsFileSystemReadOnly => _documentWorkflow.IsCurrentFileReadOnly;");
        wpf.Should().Contain(
            "FreeWDocumentWindowPlanner.FormatReadOnlySuffix(_file.IsFileSystemReadOnly)");
        avalonia.Should().Contain(
            "FreeWDocumentWindowPlanner.FormatReadOnlySuffix(IsCurrentDocumentReadOnly())");
        avalonia.Should().Contain(
            "_documentSession?.IsReadOnly == true",
            "the title refresh precedes the initial canonical owner attachment, so its lookup must remain null-safe");
        var binding = ReadSource("freew", "FreeW.App.Avalonia", "MainWindow.DocumentSession.cs");
        var canonicalFiles = ReadSource("freew", "FreeW.App.Presentation", "Shell", "OpenDocumentFileSession.cs");
        binding.Should().Contain("new(result.SavedPath, IsReadOnly: result.IsFileSystemReadOnly,");
        binding.Should().Contain("new(result.TargetPath, InitiallyDirty: true, IsReadOnly: result.IsFileSystemReadOnly,");
        canonicalFiles.Should().Contain("_readOnly = origin.IsReadOnly && _path is not null");
        canonicalFiles.Should().Contain("public bool IsReadOnly => _readOnly");
        binding.Should().Contain("membership.ObserveState(_ => SyncDocumentFileChrome())");
        var chrome = SourceSection(binding, "private void SyncDocumentFileChrome()",
            "private async ValueTask<DocumentNativeLoadReceipt> ReplaceFreshDocumentAsync(");
        chrome.Should().Contain("var state = owner.State");
        chrome.Should().Contain("_fileWorkflow.Workflow.ApplyDocumentState(state.Path, state.IsDirty)");
    }

    private static string SourceSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return source[start..end];
    }

    private static string ReadSource(params string[] parts)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        return File.ReadAllText(Path.Combine([root, .. parts]));
    }
}
