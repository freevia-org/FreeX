using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void ConfigureDocumentDropTarget()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnDocumentDragOver);
        DragDrop.AddDropHandler(this, OnDocumentDrop);
    }

    private string? ResolveDroppedDocument(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles() is { } files
            ? SelectDroppedDocumentPath(files.Select(file => file.TryGetLocalPath()), _documentPersistence.CanOpenPath)
            : null;

    internal static string? SelectDroppedDocumentPath(IEnumerable<string?> paths, Func<string, bool> canOpen) =>
        paths.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path) && canOpen(path));

    private void OnDocumentDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is null)
            return;
        // Hover must not prompt to save or otherwise alter the current document.
        e.DragEffects = ResolveDroppedDocument(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDocumentDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is null)
            return;
        var path = ResolveDroppedDocument(e);
        e.DragEffects = path is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        if (path is not null)
            RunUiTask(async () => { await OpenRecentPathAsync(path); });
    }
}
