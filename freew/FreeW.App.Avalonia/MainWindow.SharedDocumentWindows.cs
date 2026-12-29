using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private SharedDocumentWindows? _sharedDocumentWindows;

    // A group owns file identity and serializes saves. Each window retains its own
    // selection, dialogs, autosave host and file-command UI.
    private sealed class SharedDocumentWindows(TextDocument document)
    {
        private readonly HashSet<MainWindow> _windows = [];
        private bool _publishing;
        internal SemaphoreSlim SaveGate { get; } = new(1, 1);
        internal int Count
        {
            get
            {
                foreach (var window in _windows.ToArray())
                    if (!IsCurrent(window)) Remove(window);
                return _windows.Count;
            }
        }
        internal bool IsCurrent(MainWindow window)
            => ReferenceEquals(document, window._mailMerge?.Session.Template ?? window._editor.Document);

        internal void CommitPendingNotes()
        {
            foreach (var window in _windows.ToArray())
                window._notesPane.CommitPending();
        }

        internal void CancelTransientPreviews()
        {
            foreach (var window in _windows.ToArray())
                window._editor.CancelTransientPreviews();
        }

        internal void Add(MainWindow window)
        {
            _windows.Add(window);
            window._sharedDocumentWindows = this;
        }

        internal void Remove(MainWindow window)
        {
            _windows.Remove(window);
            if (ReferenceEquals(window._sharedDocumentWindows, this))
                window._sharedDocumentWindows = null;
        }

        internal void PublishFileState(MainWindow source)
        {
            if (_publishing) return;
            _publishing = true;
            try
            {
                foreach (var target in _windows.ToArray())
                {
                    if (ReferenceEquals(source, target) || !IsCurrent(source) || !IsCurrent(target))
                        continue;
                    target._documentFileWorkflow.CopyWindowStateFrom(source._documentFileWorkflow);
                    target._fileWorkflow.ApplyDocumentState(source._fileWorkflow.CurrentPath, source._fileWorkflow.IsDirty);
                }
            }
            finally { _publishing = false; }
        }
    }

    private void LeaveSharedDocumentWindows() => _sharedDocumentWindows?.Remove(this);

    private async Task<bool> RunSharedSaveAsync(Func<Task<bool>> save)
    {
        var group = _sharedDocumentWindows;
        if (group is null)
        {
            _editor.CancelTransientPreviews();
            return await save();
        }
        if (!group.IsCurrent(this))
        {
            group.Remove(this);
            return await save();
        }
        await group.SaveGate.WaitAsync();
        try
        {
            // A queued save must never target a document opened while it waited.
            if (!ReferenceEquals(group, _sharedDocumentWindows)) return false;
            if (!group.IsCurrent(this)) return false;
            group.CancelTransientPreviews();
            group.CommitPendingNotes();
            return await save();
        }
        finally { group.SaveGate.Release(); }
    }

    internal DocumentView SharedWindowEditor => _editor;
    internal string? SharedWindowPath => _fileWorkflow.CurrentPath;
    internal bool SharedWindowIsDirty => _fileWorkflow.IsDirty;
    internal Task<bool> SaveSharedWindowToPathAsync(string path)
        => RunSharedSaveAsync(() => _fileCommands.SavePathAsync(path, 0));
}
