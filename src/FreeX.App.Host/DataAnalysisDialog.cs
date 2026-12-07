using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Host;

/// <summary>Excel's Data Analysis picker: the list of Analysis ToolPak tools with OK/Cancel on the right.</summary>
public sealed class DataAnalysisDialog : Window
{
    private readonly ListBox _tools = new() { Height = 170, MinWidth = 250 };

    public AnalysisToolKind? SelectedTool { get; private set; }

    public DataAnalysisDialog(AnalysisToolKind? initialTool = null)
    {
        Title = UiText.Get(DataAnalysisDialogSchema.PickerTitleKey);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetAutomationId(this, "DataAnalysisDialog");

        foreach (var tool in DataAnalysisToolCatalog.Tools)
            _tools.Items.Add(new ListBoxItem { Content = UiText.Get(tool.ResourceKey), Tag = tool.Kind });
        _tools.SelectedIndex = initialTool is { } kind
            ? DataAnalysisToolCatalog.Tools.ToList().FindIndex(tool => tool.Kind == kind)
            : 0;
        _tools.MouseDoubleClick += (_, _) => Accept();
        AutomationProperties.SetName(_tools, UiText.Get("DataAnalysis_PickerAutomationName"));
        AutomationProperties.SetAutomationId(_tools, "DataAnalysisToolList");

        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(new Label { Content = UiText.Get(DataAnalysisDialogSchema.PickerListLabelKey), Target = _tools, Padding = new Thickness(0, 0, 0, 4) });
        left.Children.Add(_tools);

        var buttons = DialogButtonRowFactory.Create(Accept, buttonWidth: 76);
        buttons.Orientation = Orientation.Vertical;
        buttons.VerticalAlignment = VerticalAlignment.Top;
        foreach (var child in buttons.Children.OfType<Button>())
            child.Margin = new Thickness(0, 0, 0, 8);
        buttons.Margin = new Thickness(0, 20, 0, 0);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Right);
        root.Children.Add(buttons);
        root.Children.Add(left);
        Content = root;
        Loaded += (_, _) =>
        {
            if (_tools.SelectedItem is ListBoxItem item)
                item.Focus();
        };
    }

    private void Accept()
    {
        if (_tools.SelectedItem is not ListBoxItem { Tag: AnalysisToolKind kind })
        {
            DialogMessageHelper.ShowWarning(this, UiText.Get("DataAnalysis_SelectToolMessage"), Title);
            return;
        }

        SelectedTool = kind;
        DialogResult = true;
    }
}
