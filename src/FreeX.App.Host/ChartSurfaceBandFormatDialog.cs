using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

/// <summary>Stages formatting for the selected surface value band until OK.</summary>
public sealed class ChartSurfaceBandFormatDialog : Window
{
    private readonly ChartModel _chart;
    private readonly ChartElementRef _element;
    private readonly List<(ChartFormatPaneRow Row, Func<string> Read)> _fields = [];

    public ChartLayoutOptions? Result { get; private set; }

    public ChartSurfaceBandFormatDialog(ChartModel chart, ChartElementRef element)
    {
        _chart = chart;
        _element = element;
        var model = ChartFormatPanePlanner.Build(chart, element);
        Title = UiText.Format(ChartFormatPanePlanner.TitleResourceKey,
            model.ElementName.Resolve(UiText.Get, UiText.Format));
        Width = 380;
        Height = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var root = ChartDialogHelpers.DialogStack();
        var fields = new StackPanel();
        foreach (var row in model.Rows)
        {
            var label = UiText.Get(row.LabelKey);
            if (row.Kind == ChartFormatRowKind.Toggle)
            {
                var box = new CheckBox { Content = label, IsChecked = row.Value == "true" };
                ChartDialogHelpers.AddCheck(fields, box);
                AutomationProperties.SetName(box, label);
                _fields.Add((row, () => box.IsChecked == true ? "true" : "false"));
            }
            else
            {
                var box = new TextBox { Text = row.Value };
                if (row.Id is ChartFormatPanePlanner.RowSurfaceBandFillColor or ChartFormatPanePlanner.RowSurfaceBandBorderColor)
                    ChartDialogHelpers.AddColorText(fields, label, box);
                else
                    ChartDialogHelpers.AddText(fields, label, box);
                AutomationProperties.SetName(box, label);
                _fields.Add((row, () => box.Text));
            }
        }
        root.Children.Add(fields);
        root.Children.Add(InsertChartDialog.CreateButtonRow(Accept));
        Content = root;
    }

    private void Accept()
    {
        // Unchanged fields must not turn theme references into explicit RGB overrides.
        var edits = new List<(string RowId, string Value)>();
        foreach (var (row, read) in _fields)
        {
            var value = read();
            if (value != row.Value)
                edits.Add((row.Id, value));
        }
        if (!ChartFormatPanePlanner.TryPlanSurfaceBandEdits(_chart, _element, edits, out var options))
        {
            DialogMessageHelper.ShowWarning(this, UiText.Get("ChartDialog_InvalidOptionalColorMessage"), Title);
            return;
        }
        Result = options;
        DialogResult = true;
    }
}
