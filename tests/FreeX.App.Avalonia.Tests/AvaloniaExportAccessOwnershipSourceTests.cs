namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaExportAccessOwnershipSourceTests
{
    [Fact]
    public void FixedLayoutExport_RetainsSelectedItemAccessThroughAtomicPublication()
    {
        var source = File.ReadAllText(TestWorkspaceFileLocator.ResolveFromDirectoryContainingFile(
            "FreeX.slnx", "src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var start = source.IndexOf("private async Task ExportWorkbookFixedLayoutAsync(", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = source.IndexOf("private PortablePdfExportPlan CreatePortableFixedLayoutExportPlan(", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        var method = source[start..end];

        var pickedItem = method.IndexOf("using (storageFile)", StringComparison.Ordinal);
        var identity = method.IndexOf("CreateIdentityAsync(path, storageFile.StorageFile)", StringComparison.Ordinal);
        var access = method.IndexOf("using var exportAccess = await _workbookFileAccessService.BeginAccessAsync(", StringComparison.Ordinal);
        var workflow = method.IndexOf("WorkbookExportWorkflow.ExecuteBooleanAsync(", StringComparison.Ordinal);
        var publication = method.IndexOf(".ExecutePathAsync<string>(", StringComparison.Ordinal);

        pickedItem.Should().BeGreaterThanOrEqualTo(0);
        identity.Should().BeGreaterThan(pickedItem);
        access.Should().BeGreaterThan(identity);
        workflow.Should().BeGreaterThan(access);
        publication.Should().BeGreaterThan(workflow);
    }
}
