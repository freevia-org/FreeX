using System.Text;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private X11TextDropTarget? _x11DropTarget;

    private void ConfigureDocumentDropTarget()
    {
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, OnDocumentDragOver);
        DragDrop.AddDropHandler(this, OnDocumentDrop);
        Opened += (_, _) => _x11DropTarget = X11TextDropTarget.TryCreate(this, CanAcceptX11Drop, DropX11Content);
        Closed += (_, _) => { _x11DropTarget?.Dispose(); _x11DropTarget = null; };
    }

    private bool CanAcceptX11Drop(Point point, bool file) =>
        file || (this.TranslatePoint(point, _editor) is { } local
            && new Rect(_editor.Bounds.Size).Contains(local) && !_editor.IsEditingLocked);

    private bool DropX11Content(Point point, string format, byte[] bytes)
    {
        if (format == "text/uri-list")
        {
            var paths = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Uri.TryCreate(line.Trim(), UriKind.Absolute, out var uri)
                    && uri.IsFile && uri.IsLoopback ? uri.LocalPath : null);
            var path = SelectDroppedDocumentPath(paths, _documentPersistence.CanOpenPath);
            if (path is null) return false;
            RunUiTask(async () => { await OpenRecentPathAsync(path); });
            return true;
        }

        if (this.TranslatePoint(point, _editor) is not { } local)
            return false;
        PlatformClipboardContent content = format switch
        {
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document" =>
                new(CustomData: [PlatformClipboardData.FromBytes("FreeW.Document", bytes, PlatformClipboardFormatScope.Application)]),
            "text/html" or "text/rtf" or "application/rtf" =>
                new(CustomData: [PlatformClipboardData.FromText(format == "application/rtf" ? "text/rtf" : format, Encoding.UTF8.GetString(bytes))]),
            "image/png" => new(Image: new PlatformClipboardImage(bytes)),
            _ => new(Text: (format == "STRING" ? Encoding.Latin1 : Encoding.UTF8).GetString(bytes))
        };
        return _editor.TryDropContent(local, content);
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

    // Finder may grant access through the storage item. Keep the successful item alive
    // with its document window, using the same ownership path as native file activation.
    internal async Task<bool> OpenDroppedNativeFilesAsync(
        IReadOnlyList<IStorageItem> files, IEnumerable<MainWindow>? windows = null)
    {
        var selected = files.OfType<IStorageFile>().FirstOrDefault(file =>
            SelectDroppedDocumentPath([file.TryGetLocalPath()], _documentPersistence.CanOpenPath) is not null);
        foreach (var item in files)
            if (!ReferenceEquals(item, selected))
                item.Dispose();

        if (selected is null)
            return false;

        windows ??= (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?
            .Windows.OfType<MainWindow>() ?? [this];
        if (selected.TryGetLocalPath() is { } path && FindNativeFileWindow(windows, path) is { } existing)
        {
            try { existing.Activate(); }
            finally { selected.Dispose(); }
            return true;
        }

        try
        {
            return await OpenNativeFileAsync(selected);
        }
        catch
        {
            selected.Dispose();
            throw;
        }
    }

    private void OnDocumentDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not { } dropped)
            return;
        var files = dropped.ToArray();
        var path = SelectDroppedDocumentPath(files.Select(file => file.TryGetLocalPath()), _documentPersistence.CanOpenPath);
        e.DragEffects = path is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        if (OperatingSystem.IsMacOS())
            RunUiTask(async () => { await OpenDroppedNativeFilesAsync(files); });
        else if (path is not null)
            RunUiTask(async () => { await OpenRecentPathAsync(path); });
    }
}
