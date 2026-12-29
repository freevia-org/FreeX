using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    private readonly HashSet<MainWindow> _shownMacOsDocuments = [];
    private NativeMenuItem? _windowlessNew;
    private NativeMenuItem? _windowlessOpen;
    private readonly NativeMenuItemSeparator _windowlessSeparator = new();

    private (NativeMenuItem New, NativeMenuItem Open) CreateWindowlessFileItems()
    {
        _windowlessNew = CreateWindowlessFileItem("Common_New", Key.N, false);
        _windowlessOpen = CreateWindowlessFileItem("File_OpenCommand", Key.O, true);
        UpdateWindowlessFileItems();
        return (_windowlessNew, _windowlessOpen);
    }

    private NativeMenuItem CreateWindowlessFileItem(string label, Key key, bool open) => new()
    {
        Header = UiText.Get(label),
        Gesture = new KeyGesture(key, KeyModifiers.Meta),
        Command = new ApplicationMenuCommand(() =>
            AvaloniaUiTaskGuard.Run(() => ExecuteMacOsFileActionAsync(open)))
    };

    internal void TrackMacOsDocumentWindow(MainWindow window)
    {
        window.Opened += (_, _) =>
        {
            _shownMacOsDocuments.Add(window);
            UpdateWindowlessFileItems();
        };
        window.Closed += (_, _) =>
        {
            _shownMacOsDocuments.Remove(window);
            UpdateWindowlessFileItems();
        };
    }

    private void UpdateWindowlessFileItems()
    {
        var available = _shownMacOsDocuments.Count == 0;
        _windowlessSeparator.IsVisible = available;
        if (_windowlessNew is not null)
        {
            _windowlessNew.IsVisible = available;
            _windowlessNew.Gesture = available ? new KeyGesture(Key.N, KeyModifiers.Meta) : null;
        }
        if (_windowlessOpen is not null)
        {
            _windowlessOpen.IsVisible = available;
            _windowlessOpen.Gesture = available ? new KeyGesture(Key.O, KeyModifiers.Meta) : null;
        }
    }

    private async Task ExecuteMacOsFileActionAsync(bool open)
    {
        await _nativeFileActivationGate.WaitAsync();
        try
        {
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            await MacOsWindowlessFileActions.ExecuteAsync(
                open,
                ResolveApplicationMenuOwner,
                () => CreateNativeDocumentWindow(desktop),
                window => window.Show(),
                window => window.NewFromMacOsApplicationMenu(),
                window => window.OpenFromMacOsApplicationMenuAsync(),
                window => window.IsPristineForMacOsApplicationMenu,
                window => window.TryCloseForApplicationQuitAsync());
        }
        finally
        {
            _nativeFileActivationGate.Release();
        }
    }
}
