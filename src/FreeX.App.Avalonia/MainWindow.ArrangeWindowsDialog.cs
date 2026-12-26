using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    internal sealed record ArrangeWindowsDialogChoice(WorkbookWindowArrangement Arrangement, bool ActiveWorkbookOnly);

    // View ▸ Window ▸ Arrange All opens Excel's Arrange Windows dialog, like the WPF host:
    // Tiled / Horizontal / Vertical / Cascade plus "Windows of active workbook".
    private void ShowArrangeWindowsDialog() => RunGuarded(ShowArrangeWindowsDialogAsync);

    private async Task ShowArrangeWindowsDialogAsync()
    {
        var choice = await PromptArrangeWindowsAsync(_session.Workbook.WindowArrangement);
        if (choice is not null)
            ArrangeAllWindows(choice.Arrangement, choice.ActiveWorkbookOnly);
    }

    internal async Task<ArrangeWindowsDialogChoice?> PromptArrangeWindowsAsync(WorkbookWindowArrangement current)
    {
        var style = InsertDeleteCellsDialogChromeStyle;
        RadioButton Option(string textKey, string automationId, WorkbookWindowArrangement arrangement)
        {
            var button = new RadioButton
            {
                Content = StripDisplayMnemonic(UiText.Get(textKey)),
                GroupName = "ArrangeWindows",
                IsChecked = arrangement == current,
                Tag = arrangement,
                Margin = new Thickness(0, 0, 0, 2),
            };
            AutomationProperties.SetAutomationId(button, automationId);
            AvaloniaCompactDialogChrome.ApplyRadioButton(button, style);
            button.MinHeight = 20;
            button.MaxHeight = 20;
            return button;
        }

        RadioButton[] options =
        [
            Option("ArrangeWindows_Tiled", "ArrangeWindowsTiled", WorkbookWindowArrangement.Tiled),
            Option("ArrangeWindows_Horizontal", "ArrangeWindowsHorizontal", WorkbookWindowArrangement.Horizontal),
            Option("ArrangeWindows_Vertical", "ArrangeWindowsVertical", WorkbookWindowArrangement.Vertical),
            Option("ArrangeWindows_Cascade", "ArrangeWindowsCascade", WorkbookWindowArrangement.Cascade),
        ];
        if (!options.Any(option => option.IsChecked == true))
            options[0].IsChecked = true;

        var optionPanel = new StackPanel { Margin = new Thickness(8, 4, 8, 6) };
        foreach (var option in options)
            optionPanel.Children.Add(option);
        var group = new GroupBox
        {
            Header = UiText.Get("ArrangeWindows_ArrangeGroup"),
            Padding = new Thickness(0),
            Content = optionPanel,
        };
        ApplyPlainWindowGroupBoxChrome(group, style);

        var activeWorkbookOnly = new CheckBox
        {
            Content = StripDisplayMnemonic(UiText.Get("ArrangeWindows_ActiveWorkbookOnly")),
            Margin = new Thickness(0, 10, 0, 0),
        };
        AutomationProperties.SetAutomationId(activeWorkbookOnly, "ArrangeWindowsActiveWorkbookOnly");
        AvaloniaCompactDialogChrome.ApplyCheckBox(activeWorkbookOnly, style);

        var ok = new Button { Content = UiText.CreateAutomationName(UiText.Get("Common_Ok")), IsDefault = true };
        var cancel = new Button { Content = UiText.CreateAutomationName(UiText.Get("Common_Cancel")), IsCancel = true };
        AutomationProperties.SetAutomationId(ok, "ArrangeWindowsOkButton");
        AutomationProperties.SetAutomationId(cancel, "ArrangeWindowsCancelButton");
        AvaloniaCompactDialogChrome.ApplyButton(ok, style, 72, isDefault: true);
        AvaloniaCompactDialogChrome.ApplyButton(cancel, style, 72);
        var actionRow = AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0, 12, 0, 0));

        var dialog = new Window
        {
            Title = UiText.Get("ArrangeWindows_Title"),
            Width = 260 - WpfNoResizeFrameWidth,
            MinWidth = 260 - WpfNoResizeFrameWidth,
            MaxWidth = 260 - WpfNoResizeFrameWidth,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            CanResize = false,
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Children = { group, activeWorkbookOnly, actionRow },
            },
        };

        ok.Click += (_, _) =>
        {
            var selected = options.FirstOrDefault(option => option.IsChecked == true)?.Tag as WorkbookWindowArrangement?;
            dialog.Close(new ArrangeWindowsDialogChoice(
                selected ?? WorkbookWindowArrangement.Tiled,
                activeWorkbookOnly.IsChecked == true));
        };
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => (options.FirstOrDefault(option => option.IsChecked == true) ?? options[0]).Focus();
        return await dialog.ShowDialog<ArrangeWindowsDialogChoice?>(this);
    }
}
