using System.Windows.Input;
using Avalonia.Controls;
using Free.Shared.AppServices;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private NativeMenuItem CreateMacOsOpenRecentItem()
    {
        var recent = new NativeMenu();
        // NativeMenu.NeedsUpdate also runs before keyboard-driven menu access. Reading here
        // keeps the menu current after saves, opens, and changes made in another window.
        recent.NeedsUpdate += (_, _) =>
        {
            if (_fileWorkflow is not null)
                RefreshMacOsOpenRecentMenu(
                    recent, _fileWorkflow.RecentEntries, path => RunUiTask(() => OpenRecentPathAsync(path)));
        };
        recent.Items.Add(new NativeMenuItem
        {
            Header = UiText.Get("FreeW_Backstage_Recent_EmptyText"),
            IsEnabled = false
        });
        return new NativeMenuItem { Header = UiText.Get("MacMenu_OpenRecent"), Menu = recent };
    }

    internal static void RefreshMacOsOpenRecentMenu(
        NativeMenu menu, IEnumerable<RecentFileEntry> entries, Action<string> open)
    {
        // Use the same native file identity as Finder activation. This removes aliases and
        // symlink duplicates while preserving the original path used by the open workflow.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var paths = entries
            .OrderByDescending(entry => entry.IsPinned)
            .ThenByDescending(entry => entry.LastOpened)
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Path) && File.Exists(entry.Path))
            .Where(entry => CanonicalNativePath(entry.Path) is { } identity && seen.Add(identity))
            .Select(entry => entry.Path)
            .ToArray();
        var duplicateNames = paths.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        menu.Items.Clear();
        if (paths.Length == 0)
        {
            menu.Items.Add(new NativeMenuItem
            {
                Header = UiText.Get("FreeW_Backstage_Recent_EmptyText"),
                IsEnabled = false
            });
            return;
        }

        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            var item = new NativeMenuItem
            {
                Header = duplicateNames.Contains(name) ? path : name,
                Command = new OpenRecentDocumentCommand(path, open)
            };
            menu.Items.Add(item);
        }
    }

    private sealed class OpenRecentDocumentCommand(string path, Action<string> open) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => open(path);
    }
}
