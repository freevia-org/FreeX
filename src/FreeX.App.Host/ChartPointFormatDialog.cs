using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Host;

/// <summary>Edits only the selected point. Changes are applied together after validation.</summary>
public sealed class ChartPointFormatDialog : Window
{
    private sealed record Choice(string Id, string Label);
    private readonly ChartPointFormatInput _original;
    private readonly List<(ChartFormatPaneRow Row, Func<string> Read)> _fields = [];

    public ChartPointFormatInput? Result { get; private set; }

    public ChartPointFormatDialog(ChartModel chart, int series, int point, WorkbookTheme theme)
    {
        _original = ChartPointFormatPlanner.Read(chart, series, point, theme);
        Title = UiText.Get("ChartPointFormat_Title");
        Width = 380;
        Height = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = ChartDialogHelpers.DialogStack();
        var fields = new StackPanel();
        foreach (var row in ChartPointFormatPanePlanner.Build(chart, series, point, theme))
        {
            var label = UiText.Get(row.LabelKey);
            if (row.Kind == ChartFormatRowKind.Choice)
            {
                var choices = (row.Choices ?? []).Select(choice => new Choice(choice.Id, UiText.Get(choice.LabelKey))).ToArray();
                var box = new ComboBox { DisplayMemberPath = nameof(Choice.Label) };
                ChartDialogHelpers.AddCombo(fields, label, box, choices);
                box.SelectedItem = choices.FirstOrDefault(choice => choice.Id == row.Value);
                AutomationProperties.SetName(box, label);
                _fields.Add((row, () => (box.SelectedItem as Choice)?.Id ?? ""));
            }
            else if (row.Kind == ChartFormatRowKind.Toggle)
            {
                var box = new CheckBox { Content = label, IsChecked = row.Value == "true" };
                ChartDialogHelpers.AddCheck(fields, box);
                AutomationProperties.SetName(box, label);
                _fields.Add((row, () => box.IsChecked == true ? "true" : "false"));
            }
            else
            {
                var box = new TextBox { Text = row.Value };
                if (row.Id is ChartPointFormatPanePlanner.Fill or ChartPointFormatPanePlanner.Border or ChartPointFormatPanePlanner.MarkerFill or ChartPointFormatPanePlanner.MarkerBorder)
                    ChartDialogHelpers.AddColorText(fields, label, box);
                else
                    ChartDialogHelpers.AddText(fields, label, box);
                AutomationProperties.SetName(box, label);
                _fields.Add((row, () => box.Text));
            }
        }
        root.Children.Add(new ScrollViewer { Content = fields, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Children.Add(InsertChartDialog.CreateButtonRow(Accept));
        Content = root;
    }

    private void Accept()
    {
        var input = _original;
        foreach (var (row, read) in _fields)
        {
            var value = read();
            if (value == row.Value)
                continue;
            if (!ChartPointFormatPanePlanner.TryEdit(input, row.Id, value, out var edited))
            {
                MessageBox.Show(this, UiText.Get("ChartDialog_InvalidOptionalColorMessage"), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            input = edited;
        }
        Result = input;
        DialogResult = true;
    }
}
