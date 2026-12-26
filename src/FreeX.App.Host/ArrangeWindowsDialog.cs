using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Free.Shared.Shell.Wpf;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed record ArrangeWindowsDialogResult(WorkbookWindowArrangement Arrangement, bool ActiveWorkbookOnly);

/// <summary>
/// Excel's View ▸ Arrange All dialog: Tiled / Horizontal / Vertical / Cascade, plus "Windows of
/// active workbook" to leave other workbooks' windows where they are.
/// </summary>
public sealed class ArrangeWindowsDialog : DialogWindow
{
    private readonly RadioButton _tiled = CreateOption("ArrangeWindows_Tiled", "ArrangeWindowsTiled");
    private readonly RadioButton _horizontal = CreateOption("ArrangeWindows_Horizontal", "ArrangeWindowsHorizontal");
    private readonly RadioButton _vertical = CreateOption("ArrangeWindows_Vertical", "ArrangeWindowsVertical");
    private readonly RadioButton _cascade = CreateOption("ArrangeWindows_Cascade", "ArrangeWindowsCascade");
    private readonly CheckBox _activeWorkbookOnly = new() { Content = UiText.Get("ArrangeWindows_ActiveWorkbookOnly"), Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _okButton = new() { Content = UiText.Ok, Width = 72, IsDefault = true };
    private readonly Button _cancelButton = new() { Content = UiText.Cancel, Width = 72, IsCancel = true };

    public ArrangeWindowsDialogResult? Result { get; private set; }

    public ArrangeWindowsDialog(WorkbookWindowArrangement current, bool activeWorkbookOnly = false)
    {
        Title = UiText.Get("ArrangeWindows_Title");
        Width = 260;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;

        OptionFor(current).IsChecked = true;
        _activeWorkbookOnly.IsChecked = activeWorkbookOnly;
        AutomationProperties.SetAutomationId(_activeWorkbookOnly, "ArrangeWindowsActiveWorkbookOnly");
        AutomationProperties.SetAutomationId(_okButton, "ArrangeWindowsOkButton");
        AutomationProperties.SetAutomationId(_cancelButton, "ArrangeWindowsCancelButton");
        _okButton.Click += (_, _) => Accept();

        Content = CreateContent();
        Loaded += (_, _) => DialogFocus.Focus(OptionFor(SelectedArrangement));
    }

    public WorkbookWindowArrangement SelectedArrangement =>
        _horizontal.IsChecked == true ? WorkbookWindowArrangement.Horizontal
        : _vertical.IsChecked == true ? WorkbookWindowArrangement.Vertical
        : _cascade.IsChecked == true ? WorkbookWindowArrangement.Cascade
        : WorkbookWindowArrangement.Tiled;

    private static RadioButton CreateOption(string textKey, string automationId)
    {
        var option = new RadioButton
        {
            Content = UiText.Get(textKey),
            GroupName = "ArrangeWindows",
            Margin = new Thickness(0, 2, 0, 2),
        };
        AutomationProperties.SetAutomationId(option, automationId);
        return option;
    }

    private RadioButton OptionFor(WorkbookWindowArrangement arrangement) => arrangement switch
    {
        WorkbookWindowArrangement.Horizontal => _horizontal,
        WorkbookWindowArrangement.Vertical => _vertical,
        WorkbookWindowArrangement.Cascade => _cascade,
        _ => _tiled,
    };

    private UIElement CreateContent()
    {
        var options = new StackPanel { Margin = new Thickness(8, 4, 8, 6) };
        options.Children.Add(_tiled);
        options.Children.Add(_horizontal);
        options.Children.Add(_vertical);
        options.Children.Add(_cascade);
        var group = new GroupBox { Header = UiText.Get("ArrangeWindows_ArrangeGroup"), Content = options };

        var stack = new StackPanel { Margin = new Thickness(12) };
        stack.Children.Add(group);
        stack.Children.Add(_activeWorkbookOnly);
        var buttons = DialogButtonRowFactory.Create(_okButton, _cancelButton);
        if (buttons is FrameworkElement element)
            element.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(buttons);
        return stack;
    }

    private void Accept()
    {
        Result = new ArrangeWindowsDialogResult(SelectedArrangement, _activeWorkbookOnly.IsChecked == true);
        DialogResult = true;
    }
}
