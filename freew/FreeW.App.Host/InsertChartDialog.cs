using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Host;

/// <summary>
/// Modal "Insert Chart" dialog: a <see cref="ChartKind"/> picker plus an editable data grid
/// (categories as the first column, one row per series value). Returns a <see cref="Chart"/>
/// on OK, or null if the user cancels. A sensible column-chart default is pre-populated so
/// clicking OK with no edits inserts a working chart.
/// </summary>
internal sealed class InsertChartDialog : Free.Shared.Ribbon.Wpf.DialogWindow
{
    // ── Controls ────────────────────────────────────────────────────────────────────────────────
    private readonly ComboBox _kindBox;
    private readonly TextBox _titleBox;
    private readonly DataGrid _dataGrid;
    private readonly Chart? _seed;
    private Chart? _result;

    // ── Default seed data ────────────────────────────────────────────────────────────────────────
    // ── Constructor ──────────────────────────────────────────────────────────────────────────────
    private InsertChartDialog(Window? owner, Chart? seed)
    {
        var surface = InsertChartDialogPlanner.BuildSurface(UiText.Get);
        _seed = seed;
        Owner = owner;
        Title = surface.Title;
        Width = 500;
        MinHeight = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WpfDialogSurfaceSemantics.Apply(this, surface);

        var state = InsertChartDialogPlanner.BuildInitialState(seed, CultureInfo.CurrentCulture);

        var panel = new StackPanel { Margin = new Thickness(14) };

        // ── Chart type picker ────────────────────────────────────────────────────────────────────
        panel.Children.Add(new TextBlock { Text = surface.Field(InsertChartDialogField.ChartType).Label, Margin = new Thickness(0, 0, 0, 4) });
        _kindBox = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        // Kinds plus their stacked / 100% stacked variants, from the shared planner.
        foreach (var choice in InsertChartDialogPlanner.BuildChartTypeChoices(UiText.Get))
            _kindBox.Items.Add(choice.Label);
        _kindBox.SelectedIndex = InsertChartDialogPlanner.FindChartTypeChoiceIndex(state.Kind, state.Grouping);
        WpfDialogSurfaceSemantics.Apply(_kindBox, surface.Field(InsertChartDialogField.ChartType));
        panel.Children.Add(_kindBox);

        // ── Chart title ──────────────────────────────────────────────────────────────────────────
        panel.Children.Add(new TextBlock { Text = surface.Field(InsertChartDialogField.Title).Label, Margin = new Thickness(0, 0, 0, 4) });
        _titleBox = new TextBox
        {
            Text = state.Title,
            Margin = new Thickness(0, 0, 0, 10)
        };
        WpfDialogSurfaceSemantics.Apply(_titleBox, surface.Field(InsertChartDialogField.Title));
        panel.Children.Add(_titleBox);

        // ── Data grid ────────────────────────────────────────────────────────────────────────────
        panel.Children.Add(new TextBlock
        {
            Text = surface.Field(InsertChartDialogField.Data).Label,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        });

        _dataGrid = BuildDataGrid(state);
        UpdateBubbleColumns();
        _kindBox.SelectionChanged += (_, _) => UpdateBubbleColumns();
        WpfDialogSurfaceSemantics.Apply(_dataGrid, surface.Field(InsertChartDialogField.Data));
        panel.Children.Add(_dataGrid);
        var addRow = new Button
        {
            Content = InsertChartDialogPlanner.ResolveText(UiText.Get).AddRowLabel,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0)
        };
        addRow.Click += (_, _) =>
        {
            if (_dataGrid.ItemsSource is ObservableCollection<ChartRowViewModel> rows)
            {
                var count = (_dataGrid.Columns.Count - 1) / 2;
                var row = new ChartRowViewModel(string.Empty, new string[count], new string[count]);
                rows.Add(row);
                _dataGrid.SelectedItem = row;
                _dataGrid.ScrollIntoView(row);
            }
        };
        panel.Children.Add(addRow);

        // ── OK / Cancel ──────────────────────────────────────────────────────────────────────────
        var actionPlans = InsertChartDialogPlanner.BuildActionButtons(UiText.Get);
        var buttons = DialogButtonRowFactory.Create(
            Accept,
            buttonWidth: 72,
            rowMargin: new Thickness(0, 12, 0, 0),
            acceptContent: actionPlans[0].Label,
            cancelContent: actionPlans[1].Label);
        panel.Children.Add(buttons);

        Content = panel;
        DialogFocus.FocusAndSelect(_titleBox);
    }

    // ── Data grid construction ────────────────────────────────────────────────────────────────────
    private DataGrid BuildDataGrid(InsertChartDialogInitialState state)
    {
        var rows = state.Rows
            .Select(row => new ChartRowViewModel(row.Category, row.SeriesValues.ToArray(),
                row.BubbleSizes?.ToArray() ?? new string[state.SeriesNames.Count], row.OriginalCategoryIndex))
            .ToList();
        var editableRows = new ObservableCollection<ChartRowViewModel>(rows);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 140,
            MaxHeight = 260,
            Margin = new Thickness(0, 0, 0, 0),
            ItemsSource = editableRows
        };

        // Category column
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = InsertChartDialogPlanner.ResolveText(UiText.Get).CategoryColumnHeader,
            Binding = new System.Windows.Data.Binding("Category") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
            Width = 100
        });

        // Series columns — derive from seed or provide one default
        var seriesCount = state.SeriesNames.Count;
        for (var s = 0; s < seriesCount; s++)
        {
            var header = state.SeriesNames[s];
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = new System.Windows.Data.Binding($"[{s}]") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        }

        for (var s = 0; s < seriesCount; s++)
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = InsertChartDialogPlanner.BubbleSizeHeader(state.SeriesNames[s], UiText.Get),
                Binding = new System.Windows.Data.Binding($"BubbleSizes[{s}]")
                {
                    UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
                },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });

        return grid;
    }

    private void UpdateBubbleColumns()
    {
        var bubble = InsertChartDialogPlanner.ChartTypeChoiceAt(_kindBox.SelectedIndex).Kind == ChartKind.Bubble;
        var seriesCount = (_dataGrid.Columns.Count - 1) / 2;
        for (var i = 1 + seriesCount; i < _dataGrid.Columns.Count; i++)
            _dataGrid.Columns[i].Visibility = bubble ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── Accept logic ─────────────────────────────────────────────────────────────────────────────
    private void Accept()
    {
        _dataGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);

        var chartType = InsertChartDialogPlanner.ChartTypeChoiceAt(_kindBox.SelectedIndex, UiText.Get);
        var rows = (_dataGrid.ItemsSource as IEnumerable<ChartRowViewModel>)?.ToList() ?? [];
        var seriesNames = _dataGrid.Columns.Skip(1).Take((_dataGrid.Columns.Count - 1) / 2)
            .Select(c => c.Header?.ToString() ?? string.Empty).ToArray();
        if (!InsertChartDialogPlanner.TryBuildResult(
                chartType.Kind,
                chartType.Grouping,
                _titleBox.Text,
                seriesNames,
                rows.Select(row => new InsertChartDialogRow(row.Category, row.SeriesValues)
                {
                    BubbleSizes = row.BubbleSizes,
                    OriginalCategoryIndex = row.OriginalCategoryIndex
                }),
                CultureInfo.CurrentCulture,
                UiText.Get,
                _seed,
                out var chart,
                out var errorMessage))
        {
            DialogMessageHelper.ShowWarning(
                this,
                errorMessage ?? InsertChartDialogPlanner.ResolveText(UiText.Get).EmptyRowsValidationMessage);
            return;
        }

        _result = chart;
        Close();
    }

    // ── Public API ───────────────────────────────────────────────────────────────────────────────
    /// <summary>
    /// Show the Insert Chart dialog seeded with an optional existing chart (for "Edit Data" reuse).
    /// Returns the configured chart, or null if the user cancelled.
    /// </summary>
    public static Chart? Prompt(Window? owner, Chart? seed = null)
    {
        var dialog = new InsertChartDialog(owner, seed);
        dialog.ShowDialog();
        return dialog._result;
    }
}

/// <summary>Row view model for the chart data grid.</summary>
internal sealed class ChartRowViewModel
{
    public string Category { get; set; }
    public string[] SeriesValues { get; }
    public string[] BubbleSizes { get; }
    public int? OriginalCategoryIndex { get; }

    public string this[int index]
    {
        get => index < SeriesValues.Length ? SeriesValues[index] : string.Empty;
        set { if (index < SeriesValues.Length) SeriesValues[index] = value; }
    }

    public ChartRowViewModel(string category, string[] values, string[] bubbleSizes, int? originalCategoryIndex = null)
    {
        Category = category;
        SeriesValues = values;
        BubbleSizes = bubbleSizes;
        OriginalCategoryIndex = originalCategoryIndex;
    }
}
