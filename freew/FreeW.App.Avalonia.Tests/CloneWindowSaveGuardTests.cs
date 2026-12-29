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

        var loadShared = method.IndexOf(
            "second._editor.LoadSharedDocumentFrom(_editor)", StringComparison.Ordinal);
        var applyIdentity = method.IndexOf(
            "second._fileWorkflow.ApplyDocumentState(_fileWorkflow.CurrentPath, _fileWorkflow.IsDirty);", StringComparison.Ordinal);
        var applyGuard = method.IndexOf(
            "second._documentFileWorkflow.CopyWindowStateFrom(_documentFileWorkflow);", StringComparison.Ordinal);
        var join = method.IndexOf("group.Add(second);", StringComparison.Ordinal);
        var show = method.IndexOf("second.Show();", StringComparison.Ordinal);
        loadShared.Should().BeGreaterThanOrEqualTo(0);
        applyIdentity.Should().BeGreaterThan(loadShared);
        applyGuard.Should().BeGreaterThan(applyIdentity,
            "the new view needs the current external-write baseline and read-only state");
        join.Should().BeGreaterThan(applyGuard);
        show.Should().BeGreaterThan(join);
    }
}
