using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.Charts.Editing;

namespace FreeX.App.Host;

public sealed class ChartComboDialog : Window
{
    private readonly List<(int Index, CheckBox Line, CheckBox Secondary)> _rows = [];

    public ChartComboInput Result { get; private set; }

    public ChartComboDialog(ChartComboInput initial, Func<int, string?>? resolveName = null)
    {
        Result = initial;
        Title = UiText.Get("ChartCombo_Title");
        Width = 480;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        var instruction = new TextBlock
        {
            Text = UiText.Get("ChartCombo_Instruction"),
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(instruction, Dock.Top);
        root.Children.Add(instruction);

        var buttons = InsertChartDialog.CreateButtonRow(Accept);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var grid = new Grid { Margin = new Thickness(0, 0, 8, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var series in initial.Series ?? [])
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = resolveName?.Invoke(series.SeriesIndex);
            if (string.IsNullOrWhiteSpace(name))
                name = string.Format(CultureInfo.CurrentCulture, UiText.Get("ChartCombo_SeriesRow"), series.SeriesIndex + 1);
            var label = new TextBlock
            {
                Text = name,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 8, 4),
                ToolTip = name
            };
            var line = CreateCheck("ChartCombo_AsLine", $"ChartComboLineCheck{series.SeriesIndex}");
            var secondary = CreateCheck("ChartCombo_SecondaryAxis", $"ChartComboSecondaryCheck{series.SeriesIndex}");
            line.IsChecked = series.AsLine;
            secondary.IsChecked = series.OnSecondaryAxis;
            AddCell(grid, label, row, 0);
            AddCell(grid, line, row, 1);
            AddCell(grid, secondary, row, 2);
            _rows.Add((series.SeriesIndex, line, secondary));
        }

        var scroll = new ScrollViewer
        {
            Content = grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        AutomationProperties.SetAutomationId(scroll, "ChartComboSeriesList");
        root.Children.Add(scroll);
        Content = root;
        Loaded += (_, _) =>
        {
            if (_rows.Count == 0) return;
            _rows[0].Line.Focus();
            Keyboard.Focus(_rows[0].Line);
        };
    }

    public ChartComboInput ReadInput() => new(_rows.Select(row => new ChartComboSeriesInput(
        row.Index, row.Line.IsChecked == true, row.Secondary.IsChecked == true)).ToArray());

    private void Accept()
    {
        Result = ReadInput();
        DialogResult = true;
    }

    private static CheckBox CreateCheck(string labelKey, string id)
    {
        var check = new CheckBox { Content = UiText.Get(labelKey), Margin = new Thickness(4) };
        AutomationProperties.SetAutomationId(check, id);
        return check;
    }

    private static void AddCell(Grid grid, UIElement child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }
}
