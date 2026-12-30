using Free.Shared.AppServices;

namespace FreeW.App.Avalonia;

internal enum DocumentShareOutcome
{
    Cancelled,
    Unavailable,
    Shown,
    OpenedContainingFolder
}

/// <summary>Shares only the current saved file, rechecking state after an asynchronous save.</summary>
internal static class MacOsDocumentShareWorkflow
{
    private static readonly DocumentShareActionSurface Surface =
        new("macOS Share Sheet", CanShowShareSheet: true, CanOpenContainingFolder: true);

    internal static async Task<DocumentShareOutcome> ExecuteAsync(
        Func<string?> currentPath,
        Func<bool> isDirty,
        Func<string, bool> exists,
        Func<Task<bool>> save,
        Func<Task<bool>> saveAs,
        Func<string, Task<bool>> show,
        Action<string> openContainingFolder)
    {
        DocumentShareActionPlan Plan() =>
            DocumentShareActionPlanner.CreatePlan(currentPath(), Surface, exists);

        var plan = Plan();
        if (plan.Kind == DocumentShareActionPlanKind.SaveAsBeforeShare)
        {
            if (!await saveAs())
                return DocumentShareOutcome.Cancelled;
        }
        else if (isDirty())
        {
            if (!await save())
                return DocumentShareOutcome.Cancelled;
        }

        // Save dialogs can change the path or leave the document dirty. Never share a stale file.
        plan = Plan();
        if (isDirty() || plan.Kind != DocumentShareActionPlanKind.ShareSheet || plan.Path is not { } path)
            return DocumentShareOutcome.Unavailable;
        if (await show(path))
            return DocumentShareOutcome.Shown;

        var fallback = DocumentShareActionPlanner.CreatePlan(path,
            Surface with { CanShowShareSheet = false }, exists);
        if (fallback.Kind != DocumentShareActionPlanKind.OpenContainingFolder
            || fallback.ContainingFolderPath is not { } folder)
            return DocumentShareOutcome.Unavailable;
        openContainingFolder(folder);
        return DocumentShareOutcome.OpenedContainingFolder;
    }
}
