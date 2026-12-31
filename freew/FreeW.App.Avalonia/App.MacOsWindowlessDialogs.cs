using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Free.Shared.AppServices;
using FreeW.App.Localization;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia;

internal enum MacOsApplicationDialogKind { About, Settings }

/// <summary>Tracks modeless application dialogs opened without a document window.</summary>
internal sealed class MacOsWindowlessDialogHost
{
    private readonly Dictionary<MacOsApplicationDialogKind, Window> _dialogs = [];

    internal bool TryActivate(MacOsApplicationDialogKind kind)
    {
        if (!_dialogs.TryGetValue(kind, out var dialog)) return false;
        dialog.Activate();
        return true;
    }

    internal void Show(MacOsApplicationDialogKind kind, Func<Window> create)
    {
        if (TryActivate(kind)) return;
        var dialog = create();
        _dialogs.Add(kind, dialog);
        dialog.Closed += (_, _) =>
        {
            if (_dialogs.TryGetValue(kind, out var current) && ReferenceEquals(current, dialog))
                _dialogs.Remove(kind);
        };
        try { dialog.Show(); }
        catch
        {
            _dialogs.Remove(kind);
            throw;
        }
    }
}

public sealed partial class App
{
    private readonly MacOsWindowlessDialogHost _windowlessDialogs = new();

    private void OpenMacOsApplicationDialog(MacOsApplicationDialogKind kind)
    {
        if (_windowlessDialogs.TryActivate(kind)) return;
        if (ResolveApplicationMenuOwner() is { } owner)
        {
            if (kind == MacOsApplicationDialogKind.About) owner.OpenAboutFromApplicationMenu();
            else owner.OpenSettingsFromApplicationMenu();
            return;
        }

        _windowlessDialogs.Show(kind, () => kind == MacOsApplicationDialogKind.About
            ? new AboutDialog { WindowStartupLocation = WindowStartupLocation.CenterScreen }
            : CreateWindowlessSettingsDialog());
    }

    private OptionsDialog CreateWindowlessSettingsDialog()
    {
        var store = ApplicationOptionsStore<FreeWOptions>.Create();
        var initial = store.Load();
        return new OptionsDialog(initial, edited =>
        {
            // Each attempt starts with the dialog's opening snapshot, including after a failed save.
            var runtime = new FreeWOptionsRuntimeSession(initial.Clone());
            var outcome = runtime.ApplyAndPersist(edited, store.Save, store.Load);
            if (!outcome.Persisted)
                return store.LastError ?? UiText.Get("Options_SaveFailed_Status");

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var saved = store.Load();
                foreach (var window in desktop.Windows.OfType<MainWindow>())
                    window.ApplyWindowlessApplicationOptions(saved);
            }
            return null;
        }) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
    }
}

public sealed partial class MainWindow
{
    internal void ApplyWindowlessApplicationOptions(FreeWOptions options) =>
        ApplyEditorTypingOptions(_optionsRuntime.Apply(options));
}
