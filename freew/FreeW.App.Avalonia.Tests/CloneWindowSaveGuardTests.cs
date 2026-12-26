namespace FreeW.App.Avalonia.Tests;

public sealed class CloneWindowSaveGuardTests
{
    [Fact]
    public void NewWindow_InitializesItsOwnSaveGuardBeforeShowingTheClone()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freew", "FreeW.App.Avalonia", "MainWindow.cs"));
        var start = source.IndexOf("private void OpenNewWindow()", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = source.IndexOf("// R133-remediation:", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        var method = source[start..end];

        var applyIdentity = method.IndexOf(
            "second._fileWorkflow.Workflow.ApplyDocumentState(plan.CurrentPath, plan.IsDirty);", StringComparison.Ordinal);
        var applyGuard = method.IndexOf(
            "second._documentFileWorkflow.ApplyWindowState(plan.CurrentPath);", StringComparison.Ordinal);
        var show = method.IndexOf("second.Show();", StringComparison.Ordinal);
        applyIdentity.Should().BeGreaterThanOrEqualTo(0);
        applyGuard.Should().BeGreaterThan(applyIdentity,
            "the clone needs its own external-write baseline and read-only state");
        show.Should().BeGreaterThan(applyGuard);
    }
}
