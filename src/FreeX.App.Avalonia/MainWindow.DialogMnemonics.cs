using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FreeX.App.Avalonia;

public partial class MainWindow
{
    // Handle access keys at the dialog boundary so radio buttons are selected as well as focused.
    private static void InstallDialogMnemonics(
        Window dialog,
        IEnumerable<(string Label, Control Target, Action Activate)> targets)
    {
        var bindings = targets
            .Select(target => (Key: GetDialogMnemonic(target.Label), target.Target, target.Activate))
            .Where(binding => binding.Key.HasValue)
            .ToArray();

        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt)
                return;

            foreach (var binding in bindings)
            {
                if (binding.Key != e.Key || !binding.Target.IsEnabled || !binding.Target.IsVisible)
                    continue;

                binding.Activate();
                e.Handled = true;
                return;
            }
        }, RoutingStrategies.Tunnel);
    }

    private static Key? GetDialogMnemonic(string label)
    {
        for (var index = 0; index + 1 < label.Length; index++)
        {
            if (label[index] != '_')
                continue;

            var character = label[++index];
            if (character == '_')
                continue;

            return char.IsAsciiLetter(character) && Enum.TryParse<Key>(character.ToString(), true, out var key)
                ? key
                : null;
        }

        return null;
    }
}
