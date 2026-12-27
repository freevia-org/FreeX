using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

/// <summary>Avalonia projection of the shared Word-style Change Case picker.</summary>
internal sealed class ChangeCaseDialog : FreeWDialogWindow
{
    private ChangeCaseDialog()
    {
        Title = UiText.Get("Ribbon_Command_ChangeCase_Label");
        Width = 232;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        ShowInTaskbar = false;

        var panel = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 4,
        };
        foreach (var choice in ChangeCaseDialogPlanner.Choices)
        {
            var captured = choice;
            var button = new Button
            {
                Content = choice.Label,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            button.Click += (_, _) => Close(captured.Kind);
            panel.Children.Add(button);
        }

        // The choices form a vertical picker. Arrow keys move focus without
        // applying a case until the user activates the focused choice.
        panel.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None)
                return;
            var current = Enumerable.Range(0, panel.Children.Count)
                .FirstOrDefault(index => panel.Children[index].IsFocused, -1);
            if (current < 0)
                return;
            var next = e.Key switch
            {
                Key.Up => Math.Max(0, current - 1),
                Key.Down => Math.Min(panel.Children.Count - 1, current + 1),
                Key.Home => 0,
                Key.End => panel.Children.Count - 1,
                _ => -1,
            };
            if (next < 0)
                return;
            panel.Children[next].Focus(NavigationMethod.Directional);
            e.Handled = true;
        };

        Content = panel;
        Opened += (_, _) => panel.Children[0].Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            Close(null);
            e.Handled = true;
        };
    }

    public static Task<CaseKind?> ShowAsync(Window owner) =>
        new ChangeCaseDialog().ShowDialog<CaseKind?>(owner);
}
