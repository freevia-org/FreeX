using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Real handlers for the Chart Design and Chart Format contextual ribbon tabs (activation key
/// <c>chart.selected</c>). These resolve the currently selected <see cref="ChartModel"/> from the
/// drawing-object selection state (<see cref="MainWindow._selectedDrawingObjectKind"/> /
/// <see cref="MainWindow._selectedDrawingObjectId"/>) on the active sheet, then drive existing Core
/// commands through <see cref="WorkbookSession.ExecuteReviewCommand"/>:
/// <list type="bullet">
///   <item><see cref="ChangeChartTypeCommand"/> — Change Chart Type (combo-box picker dialog).</item>
///   <item><see cref="ChangeChartSourceCommand"/> — Select Data Source (range + categories dialog).</item>
///   <item><see cref="SetChartLayoutCommand"/> with <see cref="ChartLayoutOptions"/> — the chart-area /
///   plot-area / title / legend / data-label / axis-gridline / series formatting toggles. Core fully
///   supports these via <c>ApplyOptions</c>.</item>
/// </list>
/// Shared chart cycling, support gates, validation, and command-planning policy live in
/// <see cref="FreeX.App.Presentation.Charts.Editing"/>. This renderer resolves selection, gathers native
/// input, and applies the resulting Core commands, including Move Chart and the type-specific
/// Bar/Pie/Bubble/Stock formatting workflows.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Resolves the chart the contextual tabs target: the selected drawing object on the active sheet,
    /// when it is eligible for shared chart workflows. Reports an honest status and returns null otherwise.
    /// </summary>
    private bool TryGetSelectedChart(ChartWorkflowCommandDescriptor command, out ChartModel chart) =>
        TryGetSelectedChart(ChartWorkflowCaption(command), out chart);

    private bool TryGetSelectedChart(string commandLabel, out ChartModel chart)
    {
        chart = null!;
        if (_selectedDrawingObjectKind != SelectionPaneObjectKind.Chart)
        {
            RefreshShell(UiText.Format(ChartWorkflowCommandCatalog.SelectChartBeforeUsingStatusResourceKey, commandLabel));
            return false;
        }

        if (ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId) is { } selectedChart)
        {
            chart = selectedChart;
            return true;
        }

        RefreshShell(UiText.Format(ChartWorkflowCommandCatalog.SelectChartBeforeUsingStatusResourceKey, commandLabel));
        return false;
    }

    // A modal editor must never apply its result to a newly selected chart.
    private bool IsCurrentChartTarget(ChartModel chart)
    {
        if (_isOpening || _isSaving)
            return false;
        if (_selectedDrawingObjectKind == SelectionPaneObjectKind.Chart &&
            ReferenceEquals(ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId), chart))
            return true;
        RefreshShell(UiText.Get("ChartLoc_SelectionChanged"));
        return false;
    }

    /// <summary>
    /// Applies a <see cref="ChartLayoutOptions"/> delta to the selected chart through the shared
    /// <see cref="SetChartLayoutCommand"/>, surfacing the Core guard message on failure and refreshing
    /// the shell (which repaints the chart overlay) on success.
    /// </summary>
    private void ApplyChartLayout(ChartWorkflowCommandDescriptor command, ChartModel chart, ChartLayoutOptions options) =>
        ApplyChartLayout(ChartWorkflowCaption(command), chart, options);

    private void ApplyChartLayout(string commandLabel, ChartModel chart, ChartLayoutOptions options)
    {
        var result = _session.ExecuteReviewCommand(
            ChartCommandWorkflowPlanner.BuildLayoutCommand(_session.ActiveSheet.Id, chart, options));
        RefreshShell(ChartWorkflowCommandCatalog
            .DescribeCommandResult(result.Success, commandLabel, result.ErrorMessage)
            .Resolve(UiText.Get, UiText.Format));
    }

    private static string ChartWorkflowCaption(ChartWorkflowCommandDescriptor command) =>
        command.TitleResourceKey is { } resourceKey ? UiText.Get(resourceKey) : command.Label;

    private static string ChartWorkflowCaption(ChartAxisWorkflowCommandDescriptor command) =>
        UiText.Get(command.TitleResourceKey);

    private static string ChartWorkflowUnsupportedStatus(ChartWorkflowCommandDescriptor command) =>
        command.UnsupportedStatusResourceKey is { } resourceKey
            ? UiText.Get(resourceKey)
            : UiText.Format(ChartWorkflowCommandCatalog.CommandNotYetAvailableStatusResourceKey, ChartWorkflowCaption(command));

    private void RefreshUnsupportedChartWorkflow(ChartWorkflowCommandDescriptor command) =>
        RefreshShell(ChartWorkflowUnsupportedStatus(command));

    // ---- Chart Design: Change Chart Type (real, ChangeChartTypeCommand) -------------------------------

    private async Task ShowChangeChartTypeDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.ChangeChartType;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        var chosen = await ShowChartTypePickerAsync(chart);
        if (chosen is null || !IsCurrentChartTarget(chart))
            return;

        // Validate the requested change through the shared planner: it filters out no-ops (same
        // subtype, line grouping and markers included) and deferred-authoring families, surfacing an
        // honest message instead of a pointless command.
        var plan = ChartTypeChangePlanner.Plan(chart, chosen.Type, chosen.LineGrouping, chosen.LineMarkers, chosen.StockSubtype);
        if (!plan.HasChange)
        {
            RefreshShell(plan.Message ?? UiText.Get("ChartLoc_ChangeChartTypeFailed"));
            return;
        }

        var result = _session.ExecuteReviewCommand(
            ChartCommandWorkflowPlanner.BuildChangeTypeCommand(
                _session.ActiveSheet.Id,
                chart,
                plan.AppliedType!.Value,
                plan.AppliedLineGrouping,
                plan.AppliedLineMarkers,
                chosen.StockSubtype));
        RefreshShell(result.Success
            ? UiText.Format("ChartLoc_ChangedChartTypeTo", ChartTypeChangePlanner.DisplayName(plan.AppliedType!.Value, chosen.LineGrouping, chosen.LineMarkers))
            : result.ErrorMessage ?? UiText.Get("ChartLoc_ChangeChartTypeFailed"));
    }

    /// <summary>
    /// "Change Chart Type" picker matching the WPF <c>ChangeChartTypeDialog</c> ("All Charts" panel):
    /// a left category list (Column, Line, Pie, Bar, Area, X Y (Scatter), …) and a right area whose top
    /// shows a subtype gallery for the selected category and whose side carries a preview panel. Both the
    /// category grouping and the authorable subtype set come from the shared
    /// <see cref="ChartTypeChangePlanner"/> so the surface stays in lock-step with the renderer's
    /// authorable families. Returns the chosen subtype (a <see cref="ChartType"/> plus, for Line, its
    /// grouping and markers) or null on cancel.
    /// </summary>
    private const double ChartPickerRowHeight = 20;

    private async Task<ChartTypePickerOptionPlan?> ShowChartTypePickerAsync(ChartModel currentChart)
    {
        // The category list, subtype gallery and preview are the shared All Charts body, which the
        // Insert Chart dialog hosts on its second tab.
        var (bodyGrid, categoryList, subtypeGallery) = BuildAllChartsPickerBody(currentChart.Type, "ChangeChartType", currentChart);
        // WPF docks the heading and the picker at the top and the button row at the bottom of the
        // 640x390 dialog. Let the picker fill what is left between them (never more than the WPF
        // panel height) and its lists fill the picker's star row, so nothing is pushed past the
        // bottom edge when the help line wraps.
        bodyGrid.Height = ChartTypeChangePlanner.PickerPanelHeight;
        bodyGrid.MaxHeight = ChartTypeChangePlanner.PickerPanelHeight;
        bodyGrid.VerticalAlignment = AvaloniaVerticalAlignment.Top;
        // WPF's lists have no fixed height: they fill the picker's star row (290 panel minus the
        // one-line heading/help row and the 24px gap, ~226px = eleven full 20px rows + borders). The
        // shared 230px PickerListHeight made the Avalonia lists ~4px taller and clipped a partial 12th
        // row, so here the lists stretch into the star row instead.
        categoryList.Height = double.NaN;
        categoryList.VerticalAlignment = AvaloniaVerticalAlignment.Stretch;
        subtypeGallery.Height = double.NaN;
        subtypeGallery.VerticalAlignment = AvaloniaVerticalAlignment.Stretch;

        var dialog = NewChartDialog(UiText.Get("ChangeChartType_Title"), "ChangeChartTypeDialog");
        // WPF ChangeChartTypeDialog is a 640x390 outer NoResize window; Avalonia sizes the client
        // area, so the measured Windows frame comes off both. The picker body flexes to the height.
        dialog.Width = ChartTypeChangePlanner.DialogWidth - WpfNoResizeFrameWidth;
        // The WPF capture shows the category list with ten full 20px rows (about 204px tall), which needs
        // a client area of the planner's full 390 height rather than the frame-reduced one.
        dialog.Height = ChartTypeChangePlanner.DialogHeight;
        dialog.MinWidth = ChartTypeChangePlanner.DialogWidth - WpfNoResizeFrameWidth;
        dialog.MinHeight = ChartTypeChangePlanner.DialogHeight;
        dialog.SizeToContent = SizeToContent.Manual;

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons(
            "ChangeChartType",
            ChartTypeChangePlanner.PickerButtonWidth);
        okButton.Click += (_, _) => dialog.Close(subtypeGallery.SelectedItem as ChartTypePickerOptionPlan);
        cancelButton.Click += (_, _) => dialog.Close((ChartTypePickerOptionPlan?)null);
        // WPF ChangeChartTypeDialog accepts the dialog on a double-click in the subtype gallery.
        subtypeGallery.DoubleTapped += (_, args) =>
        {
            args.Handled = true;
            dialog.Close(subtypeGallery.SelectedItem as ChartTypePickerOptionPlan);
        };
        buttonRow.Margin = new Thickness(0, 8, 0, 0);

        // WPF "Choose a chart type" heading.
        var chooseHeading = new TextBlock
        {
            Text = UiText.Get(ChartTypePickerPlanner.ChooseChartTypeHeadingKey),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(chooseHeading, Dock.Top);
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        root.Children.Add(chooseHeading);
        root.Children.Add(buttonRow);
        root.Children.Add(bodyGrid);
        dialog.Content = root;
        AvaloniaCompactDialogChrome.ApplyWindow(dialog, ChartDialogChromeStyle);
        ConfigureChartDialogKeyboardLifecycle(dialog, subtypeGallery);

        return await dialog.ShowDialog<ChartTypePickerOptionPlan?>(this);
    }

    /// <summary>The All Charts picker body with the two lists the hosting dialog reads and focuses.</summary>
    private readonly record struct ChartTypePickerBody(Grid Body, ListBox CategoryList, ListBox SubtypeGallery);

    /// <summary>
    /// Builds the All Charts panel shared by the Change Chart Type dialog and the Insert Chart dialog's
    /// second tab (WPF <c>InsertChartDialog.CreateAllChartsPanel</c>): heading and help above a category
    /// list, the subtype gallery for the selected category, and the preview panel. The lists are seeded
    /// from <paramref name="currentType"/> when one is given, otherwise from the first category.
    /// </summary>
    private ChartTypePickerBody BuildAllChartsPickerBody(
        ChartType? currentType,
        string automationIdPrefix,
        ChartModel? currentChart = null,
        bool includeLineSubtypes = true)
    {
        var categories = ChartTypePickerPlanner.GetCategories(includeLineSubtypes, includeStockSubtypes: includeLineSubtypes);
        var panel = ChartTypePickerPlanner.GetAllChartsPanel();

        // ---- Category list (left) ------------------------------------------------------------------
        var categoryList = new ListBox
        {
            Width = ChartTypeChangePlanner.PickerCategoryWidth,
            Height = ChartTypeChangePlanner.PickerListHeight,
            SelectionMode = SelectionMode.Single,
            ItemsSource = categories,
            DisplayMemberBinding = new global::Avalonia.Data.Binding(string.Empty)
            {
                Converter = new FuncValueConverter<ChartTypePickerCategoryPlan, string>(c => c is null ? string.Empty : UiText.Get(c.NameKey)),
            },
        };
        // WPF list rows are 20px tall.
        var pickerRowStyle = new global::Avalonia.Styling.Style(x => global::Avalonia.Styling.Selectors.OfType<ListBoxItem>(x));
        pickerRowStyle.Setters.Add(new global::Avalonia.Styling.Setter(global::Avalonia.Layout.Layoutable.MinHeightProperty, ChartPickerRowHeight));
        categoryList.Styles.Add(pickerRowStyle);
        // The row style alone left the rows at the compact 18px pitch; the container itself carries the
        // WPF 20px row so the lists keep the WPF pitch and visible-row count.
        categoryList.ContainerPrepared += (_, e) => e.Container.MinHeight = ChartPickerRowHeight;
        var pickerGalleryRowStyle = new global::Avalonia.Styling.Style(x => global::Avalonia.Styling.Selectors.OfType<ListBoxItem>(x));
        pickerGalleryRowStyle.Setters.Add(new global::Avalonia.Styling.Setter(global::Avalonia.Layout.Layoutable.MinHeightProperty, ChartPickerRowHeight));
        AutomationProperties.SetName(categoryList, UiText.Get(panel.CategoryListAutomationNameResourceKey!));
        AutomationProperties.SetAutomationId(categoryList, $"{automationIdPrefix}CategoryList");

        // ---- Subtype gallery (right top) -----------------------------------------------------------
        var subtypeGallery = new ListBox
        {
            Width = ChartTypeChangePlanner.PickerSubtypeWidth,
            Height = ChartTypeChangePlanner.PickerListHeight,
            SelectionMode = SelectionMode.Single,
            DisplayMemberBinding = new global::Avalonia.Data.Binding(string.Empty)
            {
                Converter = new FuncValueConverter<ChartTypePickerOptionPlan, string>(o => o is null ? string.Empty : UiText.Get(o.DisplayNameKey)),
            },
        };
        subtypeGallery.Styles.Add(pickerGalleryRowStyle);
        subtypeGallery.ContainerPrepared += (_, e) => e.Container.MinHeight = ChartPickerRowHeight;
        AutomationProperties.SetName(subtypeGallery, UiText.Get(panel.SubtypeGalleryAutomationNameResourceKey));
        AutomationProperties.SetAutomationId(subtypeGallery, $"{automationIdPrefix}SubtypeGallery");

        categoryList.SelectionChanged += (_, _) =>
        {
            if (categoryList.SelectedItem is not ChartTypePickerCategoryPlan category)
                return;
            subtypeGallery.ItemsSource = category.Options;
            subtypeGallery.SelectedIndex = category.Options.Count > 0 ? 0 : -1;
        };

        // Select the category/subtype that owns the chart's current type (fall back to the first).
        var initialCategory =
            categories.FirstOrDefault(c => c.Options.Any(o => o.Type == currentType))
            ?? (categories.Count > 0 ? categories[0] : null);
        categoryList.SelectedItem = initialCategory;
        if (initialCategory is not null)
        {
            subtypeGallery.ItemsSource = initialCategory.Options;
            // A chart's own line subtype (Stacked Line, Line with Markers, ...) wins over the first
            // entry of its type.
            subtypeGallery.SelectedItem =
                (currentChart is null
                    ? null
                    : initialCategory.Options.FirstOrDefault(o =>
                        ChartTypeChangePlanner.MatchesSubtype(currentChart, o.Type, o.LineGrouping, o.LineMarkers, o.StockSubtype)))
                ?? initialCategory.Options.FirstOrDefault(o => o.Type == currentType)
                ?? (initialCategory.Options.Count > 0 ? initialCategory.Options[0] : null);
        }

        // ---- Preview panel (right side) ------------------------------------------------------------
        var preview = BuildChartTypePreviewPanel(panel.Preview);

        // WPF keeps the All Charts heading/help in the picker grid's first row. The lists begin in
        // the second row, while the preview spans both rows; preserve that vertical relationship.
        var bodyGrid = new Grid
        {
            Height = ChartTypeChangePlanner.PickerPanelHeight,
            Margin = new Thickness(ChartTypeChangePlanner.PickerColumnGap),
        };
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ChartTypeChangePlanner.PickerCategoryColumnWidth) });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ChartTypeChangePlanner.PickerSubtypeColumnWidth) });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ChartTypeChangePlanner.PickerPreviewWidth) });
        bodyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bodyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var pickerHeading = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = UiText.Get(panel.HeadingResourceKey),
                    FontSize = 12,
                    FontFamily = FormulaBarFontFamily,
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 0, 0, 2),
                },
                // WPF CreateInlineHelp: dialog-size grey text with 6px below.
                new TextBlock
                {
                    Text = UiText.Get(panel.HelpResourceKey),
                    FontSize = 12,
                    FontFamily = FormulaBarFontFamily,
                    // WPF lays this help line out on one line across all three columns.
                    TextWrapping = TextWrapping.NoWrap,
                    Foreground = ChartDialogHelpBrush,
                    Margin = new Thickness(0, 0, 0, 6),
                },
            },
        };
        // WPF spans the heading over all three columns so the help line stays on one line and runs
        // in front of the preview's top edge; it is added after the preview below for that z-order.
        Grid.SetColumnSpan(pickerHeading, 3);
        pickerHeading.IsHitTestVisible = false;

        categoryList.Margin = new Thickness(0, ChartTypeChangePlanner.PickerColumnGap * 2, ChartTypeChangePlanner.PickerColumnGap, 0);
        Grid.SetColumn(categoryList, 0);
        Grid.SetRow(categoryList, 1);
        bodyGrid.Children.Add(categoryList);

        subtypeGallery.Margin = new Thickness(0, ChartTypeChangePlanner.PickerColumnGap * 2, ChartTypeChangePlanner.PickerColumnGap, 0);
        Grid.SetColumn(subtypeGallery, 1);
        Grid.SetRow(subtypeGallery, 1);
        bodyGrid.Children.Add(subtypeGallery);

        preview.Margin = new Thickness(0, ChartTypeChangePlanner.PickerColumnGap * 2, 0, 0);
        Grid.SetColumn(preview, 2);
        Grid.SetRowSpan(preview, 2);
        bodyGrid.Children.Add(preview);
        bodyGrid.Children.Add(pickerHeading);

        return new ChartTypePickerBody(bodyGrid, categoryList, subtypeGallery);
    }

    /// <summary>
    /// The "Preview" side panel for the Change Chart Type dialog: a bordered box with the preview
    /// title/body text and a small bar-chart sample, mirroring WPF's <c>CreatePreviewPanel</c>.
    /// </summary>
    private Border BuildChartTypePreviewPanel(ChartTypePickerPreviewDescriptor preview)
    {
        var sampleBars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Center,
            VerticalAlignment = AvaloniaVerticalAlignment.Bottom,
            Spacing = 8,
        };
        foreach (var height in new double[] { 26, 54, 38, 72 })
        {
            sampleBars.Children.Add(new Border
            {
                Width = 22,
                Height = height,
                Background = Brush(0, 120, 215),
            });
        }

        var sampleArea = new Grid { Height = 92 };
        sampleArea.Children.Add(new Border
        {
            BorderBrush = Brush(150, 150, 150),
            BorderThickness = new Thickness(0, 0, 0, 1),
            VerticalAlignment = AvaloniaVerticalAlignment.Bottom,
        });
        sampleArea.Children.Add(sampleBars);

        return new Border
        {
            BorderBrush = Brush(150, 150, 150),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14),
            // WPF leaves the preview border stretched down both picker rows.
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = UiText.Get(preview.TitleResourceKey),
                        FontSize = 12,
                        FontFamily = FormulaBarFontFamily,
                        FontWeight = FontWeight.SemiBold,
                        Margin = new Thickness(0, 0, 0, 12),
                    },
                    new TextBlock
                    {
                        Text = UiText.Get(preview.BodyResourceKey),
                        FontSize = 12,
                        FontFamily = FormulaBarFontFamily,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 14),
                    },
                    new TextBlock
                    {
                        Text = UiText.Get(preview.SampleLabelResourceKey),
                        FontSize = 12,
                        FontFamily = FormulaBarFontFamily,
                        FontWeight = FontWeight.SemiBold,
                        Margin = new Thickness(0, 0, 0, 8),
                    },
                    sampleArea,
                },
            },
        };
    }

    // ---- Chart Design: Select Data Source (real, ChangeChartSourceCommand) ----------------------------

    private static AvaloniaCompactDialogChromeStyle SelectDataSourceDialogChromeStyle =>
        ChartDialogChromeStyle with
        {
            ControlHeight = 22,
            TextBoxHeight = 22,
            ButtonHeight = 22,
            ButtonPadding = new Thickness(8, 1),
            ListBoxItemMinHeight = 20,
            KeepListRowMinHeight = true,
        };

    private const double SelectDataSourceWpfListHeight = 72;

    private bool TryParseChartDataSourceRange(string text, out GridRange range) =>
        ChartInputParser.TryParseDataRange(text, _session.ActiveSheet.Id,
            name => _session.Workbook.GetSheet(name)?.Id, out range) ||
        TryParseDefinedNameRange(text, out range);

    private async Task ShowSelectChartDataDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.SelectDataSource;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        var initialRange = FormatRangeReference(chart.DataRange);
        if (chart.DataRange.Start == chart.DataRange.End)
            initialRange += ":" + initialRange;
        if (chart.DataRange.Start.Sheet != _session.ActiveSheet.Id &&
            _session.Workbook.GetSheet(chart.DataRange.Start.Sheet) is { } sourceSheet)
            initialRange = $"'{sourceSheet.Name.Replace("'", "''")}'!{initialRange}";
        var result = await ShowSelectDataSourceDialogAsync(
            initialRange,
            chart.FirstColIsCategories,
            chart.BlankDisplayMode,
            chart.ShowDataInHiddenRowsAndColumns,
            chart.SeriesInRows,
            chart.FirstRowIsHeader,
            chart);
        if (result is not { } choice)
            return;

        var unchangedRange = choice.SourceRangeText.Trim() == initialRange;
        var dataRange = chart.DataRange;
        if (!unchangedRange && !TryParseDefinedNameRange(choice.SourceRangeText, out dataRange))
        {
            RefreshShell(UiText.Get("ChartLoc_EnterValidChartDataRange"));
            return;
        }

        // Reject the result if the original chart is no longer selected.
        if (!IsCurrentChartTarget(chart))
            return;

        if (dataRange != chart.DataRange || choice.FirstColumnIsCategories != chart.FirstColIsCategories ||
            choice.SwitchRowColumn != chart.SeriesInRows)
        {
            var commandResult = _session.ExecuteCommandPreservingSelection(
                ChartCommandWorkflowPlanner.BuildChangeSourceCommand(
                    _session.ActiveSheet.Id, chart, dataRange, choice.FirstColumnIsCategories, choice.SwitchRowColumn));
            if (!commandResult.Success)
            {
                RefreshShell(commandResult.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                return;
            }
        }

        if (choice.PendingStockReferences is { Count: > 0 } stockReferences)
        {
            var update = _session.ExecuteCommandPreservingSelection(new SetChartStockDataReferencesCommand(
                _session.ActiveSheet.Id, chart.Id, stockReferences));
            if (!update.Success)
            {
                RefreshShell(update.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                return;
            }
        }

        if (choice.PendingXySeriesReferences is { Count: > 0 } xyReferences)
        {
            foreach (var (index, reference) in xyReferences)
            {
                var update = _session.ExecuteCommandPreservingSelection(new SetChartXySeriesReferencesCommand(
                    _session.ActiveSheet.Id, chart.Id, index, reference.Name, reference.X, reference.Y, reference.Size));
                if (!update.Success)
                {
                    RefreshShell(update.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        if (choice.PendingSeriesValueReferences is { Count: > 0 } valueReferences)
        {
            foreach (var (seriesIndex, formula) in valueReferences)
            {
                var update = _session.ExecuteCommandPreservingSelection(new SetChartSeriesValuesCommand(
                    _session.ActiveSheet.Id, chart.Id, seriesIndex, formula));
                if (!update.Success)
                {
                    RefreshShell(update.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        if (choice.PendingSeriesNameReferences is { Count: > 0 } nameReferences)
        {
            foreach (var (seriesIndex, formula) in nameReferences)
            {
                var rename = _session.ExecuteCommandPreservingSelection(new SetChartSeriesNameReferenceCommand(
                    _session.ActiveSheet.Id, chart.Id, seriesIndex, formula));
                if (!rename.Success)
                {
                    RefreshShell(rename.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        // WPF replays each Remove Series click in click order as its own undoable command; a single
        // rejected removal does not block the rest.
        if (choice.PendingSeriesRemovals is { Count: > 0 } pendingRemovals)
        {
            foreach (var seriesIndex in pendingRemovals)
            {
                var removal = _session.ExecuteCommandPreservingSelection(
                    ChartCommandWorkflowPlanner.BuildRemoveSeriesCommand(_session.ActiveSheet.Id, chart, seriesIndex));
                if (!removal.Success)
                {
                    RefreshShell(removal.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        if (choice.PendingSeriesAdditions is { Count: > 0 } additions)
        {
            foreach (var addition in additions)
            {
                var added = _session.ExecuteCommandPreservingSelection(new AddChartSeriesReferenceCommand(
                    _session.ActiveSheet.Id, chart.Id, addition.Name, addition.Values));
                if (!added.Success)
                {
                    RefreshShell(added.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        if (choice.PendingXySeriesAdditions is { Count: > 0 } xyAdditions)
        {
            foreach (var addition in xyAdditions)
            {
                var added = _session.ExecuteCommandPreservingSelection(new AddChartXySeriesReferencesCommand(
                    _session.ActiveSheet.Id, chart.Id, addition.Name, addition.X, addition.Y, addition.Size));
                if (!added.Success)
                {
                    RefreshShell(added.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                    return;
                }
            }
        }

        if (choice.PendingCategoryReference is { Length: > 0 } categories)
        {
            var update = _session.ExecuteCommandPreservingSelection(new SetChartCategoryReferenceCommand(_session.ActiveSheet.Id, chart.Id, categories));
            if (!update.Success)
            {
                RefreshShell(update.ErrorMessage ?? UiText.Get("ChartLoc_SelectDataFailed"));
                return;
            }
        }

        // Only issue a hidden/empty-cell undo step when the sub-dialog actually changed something.
        if (choice.BlankDisplayMode != chart.BlankDisplayMode ||
            choice.ShowDataInHiddenRowsAndColumns != chart.ShowDataInHiddenRowsAndColumns)
        {
            _session.ExecuteCommandPreservingSelection(
                ChartCommandWorkflowPlanner.BuildHiddenEmptyCellsCommand(
                    _session.ActiveSheet.Id,
                    chart,
                    choice.BlankDisplayMode,
                    choice.ShowDataInHiddenRowsAndColumns));
        }

        RefreshShell(UiText.Format("ChartLoc_ChartDataSourceSetTo", FormatRangeReference(dataRange)));
    }

    /// <summary>
    /// Full "Select Data Source" dialog with Legend Entries (Series) list, Horizontal (Category)
    /// Axis Labels list, Add/Edit/Remove series buttons, Switch Row/Column checkbox, and a range
    /// text-box.  Matches the WPF <c>SelectDataSourceDialog</c> layout and feature set.
    /// </summary>
    private async Task<SelectDataSourceResult?> ShowSelectDataSourceDialogAsync(
        string initialRange,
        bool firstColumnIsCategories,
        ChartBlankDisplayMode blankDisplayMode = ChartBlankDisplayMode.Gap,
        bool showDataInHiddenRowsAndColumns = false,
        bool switchRowColumn = false,
        bool firstRowIsHeader = true,
        ChartModel? sourceChart = null)
    {
        var rangeField = SelectDataSourcePlanner.GetChartDataRangeField();
        var switchField = SelectDataSourcePlanner.GetSwitchRowColumnField();
        var seriesPanel = SelectDataSourcePlanner.GetSeriesPanel();
        var axisLabelsPanel = SelectDataSourcePlanner.GetAxisLabelsPanel();
        var firstColumnField = SelectDataSourcePlanner.GetFirstColumnCategoriesField();
        var hiddenEmptyAction = SelectDataSourcePlanner.GetHiddenEmptyCellsAction();

        // ---- Range text box -------------------------------------------------------------------
        var rangeBox = CreateChartTextBox(initialRange, 540, UiText.Get("ChartLoc_RangePlaceholder"));
        AutomationProperties.SetName(rangeBox, UiText.Get(rangeField.AutomationNameResourceKey!));
        AutomationProperties.SetAutomationId(rangeBox, rangeField.AutomationId);

        // Reference-picker ("...") button to the left of the range box, matching the WPF
        // DialogReferencePicker editor.
        var rangePickButton = CreateChartButton("...", 28);
        AutomationProperties.SetName(rangePickButton, UiText.Get(SelectDataSourcePlanner.SelectRangeAutomationNameResourceKey));
        AutomationProperties.SetAutomationId(rangePickButton, "SelectChartDataRangePickButton");

        // WPF DialogReferencePicker.CreateEditor docks the 28px picker left with a 6px gap and lets the
        // reference box fill the rest of the row.
        rangePickButton.Margin = new Thickness(0, 0, 6, 0);
        // The WPF capture draws the range box 20px tall (border to border).
        rangeBox.Height = 20;
        rangeBox.MinHeight = 20;
        rangeBox.MaxHeight = 20;
        rangeBox.Width = double.NaN;
        rangeBox.HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch;
        Grid.SetColumn(rangeBox, 1);
        var rangeRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Children = { rangePickButton, rangeBox },
        };

        // ---- Switch Row/Column checkbox -------------------------------------------------------
        var switchRowColumnCheck = CreateChartCheckBox(StripDisplayMnemonic(UiText.Get(switchField.LabelResourceKey)), switchRowColumn);
        // WPF: a 0,10,0,8 margin round the native check box. The Avalonia check row is 20px, so the
        // margins are trimmed to land the glyph and the following title on the measured WPF rows.
        switchRowColumnCheck.MinHeight = 20;
        switchRowColumnCheck.MaxHeight = 20;
        switchRowColumnCheck.Margin = new Thickness(0, 7, 0, 6);
        AutomationProperties.SetAutomationId(switchRowColumnCheck, switchField.AutomationId);

        // ---- Series ListBox + buttons ---------------------------------------------------------
        var seriesList = new ListBox
        {
            Height = 72,
            SelectionMode = SelectionMode.Single,
        };
        // The WPF capture draws these lists 77px tall (outer border to border).
        seriesList.Height = SelectDataSourceWpfListHeight;
        AutomationProperties.SetName(seriesList, UiText.Get(seriesPanel.ListField.AutomationNameResourceKey!));
        AutomationProperties.SetAutomationId(seriesList, seriesPanel.ListField.AutomationId);
        AutomationProperties.SetHelpText(seriesList, UiText.Get(seriesPanel.ListField.HelpResourceKey!));

        var addSeriesAction = seriesPanel.Actions.Single(action => action.Id == SelectDataSourceDialogActionId.AddSeries);
        var addSeriesButton = CreateChartButton(UiText.Get(addSeriesAction.LabelResourceKey), 92);
        AutomationProperties.SetAutomationId(addSeriesButton, addSeriesAction.AutomationId);

        var editSeriesAction = seriesPanel.Actions.Single(action => action.Id == SelectDataSourceDialogActionId.EditSeries);
        var editSeriesButton = CreateChartButton(UiText.Get(editSeriesAction.LabelResourceKey), 92);
        editSeriesButton.IsEnabled = false;
        AutomationProperties.SetAutomationId(editSeriesButton, editSeriesAction.AutomationId);

        var removeSeriesAction = seriesPanel.Actions.Single(action => action.Id == SelectDataSourceDialogActionId.RemoveSeries);
        var removeSeriesButton = CreateChartButton(UiText.Get(removeSeriesAction.LabelResourceKey), 92);
        removeSeriesButton.IsEnabled = false;
        AutomationProperties.SetAutomationId(removeSeriesButton, removeSeriesAction.AutomationId);

        // ---- Axis Labels ListBox + button -----------------------------------------------------
        var axisLabelsList = new ListBox
        {
            Height = 72,
            SelectionMode = SelectionMode.Single,
        };
        axisLabelsList.Height = SelectDataSourceWpfListHeight;
        AutomationProperties.SetName(axisLabelsList, UiText.Get(axisLabelsPanel.ListField.AutomationNameResourceKey!));
        AutomationProperties.SetAutomationId(axisLabelsList, axisLabelsPanel.ListField.AutomationId);
        AutomationProperties.SetHelpText(axisLabelsList, UiText.Get(axisLabelsPanel.ListField.HelpResourceKey!));

        var editAxisLabelsAction = axisLabelsPanel.Actions.Single(action => action.Id == SelectDataSourceDialogActionId.EditAxisLabels);
        var editAxisLabelsButton = CreateChartButton(UiText.Get(editAxisLabelsAction.LabelResourceKey), 92);
        editAxisLabelsButton.IsEnabled = false;
        AutomationProperties.SetAutomationId(editAxisLabelsButton, editAxisLabelsAction.AutomationId);

        // ---- First column contains category labels checkbox -----------------------------------
        var categoriesCheck = CreateChartCheckBox(StripDisplayMnemonic(UiText.Get(firstColumnField.LabelResourceKey)), firstColumnIsCategories);
        categoriesCheck.MinHeight = 20;
        categoriesCheck.MaxHeight = 20;
        categoriesCheck.Margin = new Thickness(0, 7, 0, 6);
        AutomationProperties.SetAutomationId(categoriesCheck, firstColumnField.AutomationId);

        // ---- State management helpers --------------------------------------------------------
        // The series ListBox items: stored as a mutable list so Add/Remove work independently of
        // the planner inference.  Refreshed from the planner when the range text or categories
        // checkbox changes; after user-driven Add/Remove the list is in "manual" mode until the
        // range box is edited again.
        var seriesItems = new List<string>();
        var inManualSeriesMode = false;
        // WPF queues each Remove Series click on a chart-backed row (in click order) and replays it
        // after OK; rows appended by Add Series sit after the real ones and are list-only.
        var pendingSeriesRemovals = new List<int>();
        var realSeriesCount = 0;
        var previewValues = new List<string>();
        var seriesXmlIndexes = new List<int>();
        var pendingNames = new Dictionary<int, string>();
        var pendingValues = new Dictionary<int, string>();
        var pendingAdditions = new List<(string Name, string Values)>();
        string? pendingCategory = null;
        var pendingXy = new Dictionary<int, (string Name, string X, string Y, string? Size)>();
        var pendingXyAdditions = new List<(string Name, string X, string Y, string? Size)>();
        var isXy = sourceChart?.Type is ChartType.Scatter or ChartType.Bubble;
        var isStock = sourceChart?.Type == ChartType.Stock;
        var pendingStock = isStock && sourceChart is not null
            ? ChartStockReferencePlanner.GetReferences(_session.Workbook, sourceChart).ToList() : [];
        var stockChanged = false;
        var isSnapshot = sourceChart is { EmbeddedSeriesData.Count: > 0, SeriesColumnMappings.Count: 0 } snapshot &&
            snapshot.DataRange.RowCount <= (snapshot.FirstRowIsHeader ? 1u : 0u);
        var canEditNames = false;

        void RefreshButtonState()
        {
            addSeriesButton.IsEnabled = canEditNames && !isStock;
            editSeriesButton.IsEnabled = canEditNames && seriesList.SelectedIndex >= 0 && seriesList.SelectedIndex < seriesItems.Count;
            var selectedIndex = seriesList.SelectedIndex;
            var supportedRemoval = canEditNames || (!isSnapshot && switchRowColumnCheck.IsChecked != true &&
                sourceChart?.Type is not (ChartType.Stock or ChartType.Bubble or ChartType.Scatter));
            removeSeriesButton.IsEnabled = !isStock && selectedIndex >= 0 &&
                (selectedIndex >= realSeriesCount || (supportedRemoval && realSeriesCount > 1));
            editAxisLabelsButton.IsEnabled = canEditNames && !isXy;
        }

        void RefreshLists()
        {
            if (inManualSeriesMode)
                return;

            var rangeText = rangeBox.Text ?? string.Empty;
            string SeriesName(int index) => UiText.Format("SelectDataSource_SeriesNameFormat", index);
            string CategoryName(int index) => UiText.Format("SelectDataSource_CategoryNameFormat", index);
            SelectDataSourcePreview preview;
            if (TryParseChartDataSourceRange(rangeText, out var previewRange) &&
                _session.Workbook.GetSheet(previewRange.Start.Sheet) is { } previewSheet)
            {
                var previewChart = new ChartModel { DataRange = previewRange };
                var readCell = FreeX.Core.Calc.ViewportService.CreateChartDataCellReader(
                    _session.Workbook, previewChart, includeHiddenCells: true);
                IReadOnlyList<uint>? seriesColumns = null;
                if (sourceChart is { SeriesInRows: false } chart && switchRowColumnCheck.IsChecked != true &&
                    previewRange == chart.DataRange && categoriesCheck.IsChecked == chart.FirstColIsCategories)
                {
                    var firstDataCol = previewRange.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
                    if (firstDataCol <= previewRange.End.Col &&
                        ChartSeriesColumnPolicy.HasAuthoritativeMappings(chart, firstDataCol, previewRange.End.Col))
                        seriesColumns = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, firstDataCol, previewRange.End.Col)
                            .Select(item => item.Column).ToArray();
                }
                preview = SelectDataSourcePlanner.BuildCellPreview(
                    previewRange, firstRowIsHeader, categoriesCheck.IsChecked == true,
                    switchRowColumnCheck.IsChecked == true, previewSheet.Name,
                    (row, col) => readCell(row, col).DisplayText, SeriesName, CategoryName, seriesColumns);
            }
            else
            {
                preview = new SelectDataSourcePreview([], [], string.Empty);
            }

            seriesItems.Clear();
            seriesXmlIndexes.Clear();
            previewValues.Clear();
            pendingNames.Clear();
            pendingValues.Clear();
            pendingAdditions.Clear();
            pendingCategory = null;
            pendingXy.Clear();
            pendingXyAdditions.Clear();
            stockChanged = false;
            if (isStock && sourceChart is not null)
                pendingStock = ChartStockReferencePlanner.GetReferences(_session.Workbook, sourceChart).ToList();
            canEditNames = sourceChart is { IsPivotChart: false } original &&
                (!isStock || pendingStock.Count > 0) &&
                (switchRowColumnCheck.IsChecked == true) == original.SeriesInRows &&
                TryParseChartDataSourceRange(rangeText, out var currentRange) &&
                currentRange == original.DataRange && categoriesCheck.IsChecked == original.FirstColIsCategories;
            if (canEditNames && sourceChart is { } editable)
            {
                var firstColumn = editable.DataRange.Start.Col + (editable.FirstColIsCategories ? 1u : 0u);
                if (isStock)
                    seriesXmlIndexes.AddRange(Enumerable.Range(0, pendingStock.Count));
                else if (isXy)
                    seriesXmlIndexes.AddRange(isSnapshot
                        ? editable.EmbeddedSeriesData!.Select(item => item.SeriesIndex)
                        : Enumerable.Range(0, ChartTypeSupport.GetDataSeriesCount(editable)));
                else if (isSnapshot)
                    seriesXmlIndexes.AddRange(editable.EmbeddedSeriesData!.Select(item => item.SeriesIndex));
                else if (editable.SeriesInRows)
                    seriesXmlIndexes.AddRange(Enumerable.Range(0, checked((int)editable.DataRange.RowCount) -
                        (editable.FirstColIsCategories ? 1 : 0)));
                else
                    seriesXmlIndexes.AddRange(ChartSeriesColumnPolicy.GetCurrentSeriesColumns(
                        editable, firstColumn, editable.DataRange.End.Col).Select(column => column.SeriesIndex));
            }
            var resolveNames = canEditNames && sourceChart is not null
                ? ChartSeriesNameResolver.Create(_session.Workbook, sourceChart) : null;
            if (canEditNames && isStock)
            {
                foreach (var reference in pendingStock)
                {
                    previewValues.Add(reference.ValuesFormula);
                    seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(reference.Dimension.ToString(), reference.ValuesFormula));
                }
            }
            else if (canEditNames && isXy && sourceChart is not null)
            {
                foreach (var index in seriesXmlIndexes)
                {
                    var reference = GetXyReferences(sourceChart, index);
                    previewValues.Add(reference.Y);
                    seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(
                        resolveNames?.Invoke(index) ?? sourceChart.EmbeddedSeriesData?.FirstOrDefault(item => item.SeriesIndex == index)?.SeriesName
                        ?? SeriesName(index + 1), reference.Y));
                }
            }
            else if (canEditNames && isSnapshot && sourceChart?.EmbeddedSeriesData is { } cached)
            {
                foreach (var item in cached)
                {
                    var valueFormula = sourceChart.VerbatimSeriesFormulas?.LastOrDefault(entry => entry.SeriesIndex == item.SeriesIndex)?.ValFormula ?? string.Empty;
                    previewValues.Add(valueFormula);
                    seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(
                        resolveNames?.Invoke(item.SeriesIndex) ?? item.SeriesName ?? SeriesName(item.SeriesIndex + 1), valueFormula));
                }
            }
            else foreach (var s in preview.Series)
            {
                previewValues.Add(s.ValuesRangeText);
                var position = seriesItems.Count;
                var name = position < seriesXmlIndexes.Count ? resolveNames?.Invoke(seriesXmlIndexes[position]) : null;
                var values = position < seriesXmlIndexes.Count
                    ? sourceChart?.VerbatimSeriesFormulas?.LastOrDefault(entry => entry.SeriesIndex == seriesXmlIndexes[position])?.ValFormula
                    : null;
                seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(name ?? s.Name, values ?? s.ValuesRangeText));
            }
            // A fresh preview re-derives the list, so queued removals no longer refer to a row.
            pendingSeriesRemovals.Clear();
            realSeriesCount = seriesItems.Count;

            seriesList.ItemsSource = null;
            seriesList.ItemsSource = seriesItems;
            seriesList.SelectedIndex = seriesItems.Count > 0 ? 0 : -1;

            var resolvedCategories = canEditNames && sourceChart is not null
                ? ChartSeriesValueResolver.Create(_session.Workbook, sourceChart)?.Values
                    .Select(value => value.Categories).FirstOrDefault(labels => labels is { Count: > 0 })
                : null;
            var axisItems = resolvedCategories?.ToList() ?? preview.Categories.Select(c => c.Label).ToList();
            axisLabelsList.ItemsSource = null;
            axisLabelsList.ItemsSource = axisItems;
            axisLabelsList.SelectedIndex = axisItems.Count > 0 ? 0 : -1;

            RefreshButtonState();
        }

        // ---- Event handlers ------------------------------------------------------------------
        rangeBox.TextChanged += (_, _) =>
        {
            inManualSeriesMode = false;
            RefreshLists();
        };
        categoriesCheck.IsCheckedChanged += (_, _) =>
        {
            inManualSeriesMode = false;
            RefreshLists();
        };
        switchRowColumnCheck.IsCheckedChanged += (_, _) =>
        {
            inManualSeriesMode = false;
            RefreshLists();
        };
        seriesList.SelectionChanged += (_, _) => RefreshButtonState();
        axisLabelsList.SelectionChanged += (_, _) => RefreshButtonState();

        async Task AddSeriesAsync()
        {
            if (!canEditNames)
                return;
            if (isXy)
            {
                var xy = await ShowChartXyReferencesDialogAsync(("", "", "", null), ResolveSeriesRange,
                    (Window)TopLevel.GetTopLevel(seriesList)!, sourceChart?.Type == ChartType.Bubble, requireName: true);
                if (xy is not { } xyAdded) return;
                inManualSeriesMode = true;
                pendingXyAdditions.Add(xyAdded);
                seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(xyAdded.Name, xyAdded.Y));
                seriesList.ItemsSource = null;
                seriesList.ItemsSource = seriesItems;
                seriesList.SelectedIndex = seriesItems.Count - 1;
                RefreshButtonState();
                return;
            }
            var reference = await ShowChartSeriesReferencesDialogAsync(string.Empty, string.Empty, ResolveSeriesRange,
                (Window)TopLevel.GetTopLevel(seriesList)!, requireName: true);
            if (reference is not { } added)
                return;
            inManualSeriesMode = true;
            pendingAdditions.Add(added);
            seriesItems.Add(SelectDataSourcePlanner.FormatSeriesListItem(added.Name, added.Values));
            seriesList.ItemsSource = null;
            seriesList.ItemsSource = seriesItems;
            seriesList.SelectedIndex = seriesItems.Count - 1;
            RefreshButtonState();
        }

        addSeriesButton.Click += (_, _) => RunGuarded(AddSeriesAsync);

        async Task EditSelectedSeriesAsync()
        {
            var position = seriesList.SelectedIndex;
            if (!canEditNames || sourceChart is null || position < 0)
                return;
            if (position >= realSeriesCount)
            {
                var additionIndex = position - realSeriesCount;
                if (isXy)
                {
                    if (additionIndex >= pendingXyAdditions.Count) return;
                    var xy = await ShowChartXyReferencesDialogAsync(pendingXyAdditions[additionIndex], ResolveSeriesRange,
                        (Window)TopLevel.GetTopLevel(seriesList)!, sourceChart.Type == ChartType.Bubble, requireName: true);
                    if (xy is not { } xyUpdated) return;
                    pendingXyAdditions[additionIndex] = xyUpdated;
                    seriesItems[position] = SelectDataSourcePlanner.FormatSeriesListItem(xyUpdated.Name, xyUpdated.Y);
                    seriesList.ItemsSource = null;
                    seriesList.ItemsSource = seriesItems;
                    seriesList.SelectedIndex = position;
                    return;
                }
                if (additionIndex >= pendingAdditions.Count)
                    return;
                var previous = pendingAdditions[additionIndex];
                var changed = await ShowChartSeriesReferencesDialogAsync(previous.Name, previous.Values, ResolveSeriesRange,
                    (Window)TopLevel.GetTopLevel(seriesList)!, requireName: true);
                if (changed is { } updated)
                {
                    pendingAdditions[additionIndex] = updated;
                    seriesItems[position] = SelectDataSourcePlanner.FormatSeriesListItem(updated.Name, updated.Values);
                    seriesList.ItemsSource = null;
                    seriesList.ItemsSource = seriesItems;
                    seriesList.SelectedIndex = position;
                }
                return;
            }
            if (position >= seriesXmlIndexes.Count)
                return;
            var index = seriesXmlIndexes[position];
            if (isStock)
            {
                var current = pendingStock[index];
                var stockEdit = await ShowChartSeriesReferencesDialogAsync(current.NameFormula ?? "", current.ValuesFormula,
                    ResolveSeriesRange, (Window)TopLevel.GetTopLevel(seriesList)!);
                if (stockEdit is not { } updatedStock) return;
                pendingStock[index] = current with
                {
                    NameFormula = string.IsNullOrEmpty(updatedStock.Name) ? null : updatedStock.Name,
                    ValuesFormula = updatedStock.Values
                };
                stockChanged = true;
                inManualSeriesMode = true;
                previewValues[position] = updatedStock.Values;
                seriesItems[position] = SelectDataSourcePlanner.FormatSeriesListItem(current.Dimension.ToString(), updatedStock.Values);
                seriesList.ItemsSource = null;
                seriesList.ItemsSource = seriesItems;
                seriesList.SelectedIndex = position;
                return;
            }
            if (isXy)
            {
                var previous = pendingXy.GetValueOrDefault(index, GetXyReferences(sourceChart, index));
                var xyEdit = await ShowChartXyReferencesDialogAsync(previous, ResolveSeriesRange,
                    (Window)TopLevel.GetTopLevel(seriesList)!, sourceChart.Type == ChartType.Bubble);
                if (xyEdit is not { } updated)
                    return;
                pendingXy[index] = updated;
                inManualSeriesMode = true;
                previewValues[position] = updated.Y;
                seriesItems[position] = SelectDataSourcePlanner.FormatSeriesListItem(
                    string.IsNullOrEmpty(updated.Name) ? UiText.Format("SelectDataSource_SeriesNameFormat", index + 1) : updated.Name, updated.Y);
                seriesList.ItemsSource = null;
                seriesList.ItemsSource = seriesItems;
                seriesList.SelectedIndex = position;
                return;
            }
            var formula = pendingNames.GetValueOrDefault(index)
                ?? sourceChart.SeriesNameOverrides.LastOrDefault(name => name.SeriesIndex == index)?.Formula;
            var firstColumn = sourceChart.DataRange.Start.Col + (sourceChart.FirstColIsCategories ? 1u : 0u);
            var column = isSnapshot ? 0u : sourceChart.SeriesInRows ? sourceChart.DataRange.Start.Col :
                ChartSeriesColumnPolicy.GetCurrentSeriesColumns(sourceChart, firstColumn,
                    sourceChart.DataRange.End.Col).First(item => item.SeriesIndex == index).Column;
            var row = sourceChart.DataRange.Start.Row + (sourceChart.FirstColIsCategories ? 1u : 0u) + (uint)index;
            var sheetName = _session.Workbook.GetSheet(sourceChart.DataRange.Start.Sheet)?.Name;
            var prefix = sheetName is null ? string.Empty : $"'{sheetName.Replace("'", "''")}'!";
            if (formula is null && sourceChart.FirstRowIsHeader && !isSnapshot)
                formula = prefix + SelectDataSourcePlanner.FormatCellRef(column,
                    sourceChart.SeriesInRows ? row : sourceChart.DataRange.Start.Row);
            var valuesFormula = pendingValues.GetValueOrDefault(index)
                ?? sourceChart.VerbatimSeriesFormulas?.LastOrDefault(entry => entry.SeriesIndex == index)?.ValFormula;
            if (valuesFormula is null)
            {
                if (sourceChart.SeriesInRows)
                {
                    var firstValueColumn = sourceChart.DataRange.Start.Col + (sourceChart.FirstRowIsHeader ? 1u : 0u);
                    valuesFormula = prefix + SelectDataSourcePlanner.FormatCellRef(firstValueColumn, row) + ":" +
                        SelectDataSourcePlanner.FormatCellRef(sourceChart.DataRange.End.Col, row);
                }
                else
                {
                    var firstRow = sourceChart.DataRange.Start.Row + (sourceChart.FirstRowIsHeader ? 1u : 0u);
                    valuesFormula = prefix + SelectDataSourcePlanner.FormatCellRef(column, firstRow) + ":" +
                        SelectDataSourcePlanner.FormatCellRef(column, sourceChart.DataRange.End.Row);
                }
            }
            var reference = await ShowChartSeriesReferencesDialogAsync(formula ?? string.Empty, valuesFormula,
                ResolveSeriesRange, (Window)TopLevel.GetTopLevel(seriesList)!);
            if (reference is not { } edited)
                return;
            inManualSeriesMode = true;
            if (!string.IsNullOrEmpty(edited.Name) && edited.Name != formula)
                pendingNames[index] = edited.Name;
            if (ResolveSeriesRange(edited.Values) != ResolveSeriesRange(valuesFormula))
                pendingValues[index] = edited.Values;
            var nameRange = string.IsNullOrEmpty(edited.Name) ? null : ResolveSeriesRange(edited.Name);
            var display = string.Empty;
            if (nameRange is { } resolvedName)
            {
                var reader = FreeX.Core.Calc.ViewportService.CreateChartDataCellReader(_session.Workbook,
                    new ChartModel { DataRange = resolvedName }, includeHiddenCells: true);
                (_, display) = reader(resolvedName.Start.Row, resolvedName.Start.Col);
            }
            previewValues[position] = edited.Values;
            seriesItems[position] = SelectDataSourcePlanner.FormatSeriesListItem(
                string.IsNullOrEmpty(display) ? edited.Name : display, edited.Values);
            seriesList.ItemsSource = null;
            seriesList.ItemsSource = seriesItems;
            seriesList.SelectedIndex = position;
            RefreshButtonState();
        }

        GridRange? ResolveSeriesRange(string text)
        {
            if (text.Contains(','))
                return null;
            return WorkbookReferenceNavigator.TryParseReferenceRange(text.Trim().TrimStart('='), _session.ActiveSheet.Id,
                name => _session.Workbook.GetSheet(name)?.Id, _session.Workbook.NamedRanges,
                (name, sheet) => _session.Workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                out var range) && (range.Start.Row == range.End.Row || range.Start.Col == range.End.Col) ? range : null;
        }

        async Task EditAxisLabelsAsync()
        {
            if (!canEditNames || sourceChart is null)
                return;
            if (isStock)
            {
                var initial = pendingStock.Select(item => item.CategoryFormula).FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? "";
                var stockCategory = await ShowChartCategoryReferenceDialogAsync(initial, ResolveSeriesRange,
                    (Window)TopLevel.GetTopLevel(axisLabelsList)!);
                if (stockCategory is null) return;
                pendingStock = pendingStock.Select(item => item with { CategoryFormula = stockCategory }).ToList();
                stockChanged = true;
                inManualSeriesMode = true;
                var selectedRange = ResolveSeriesRange(stockCategory)!.Value;
                var read = FreeX.Core.Calc.ViewportService.CreateChartDataCellReader(_session.Workbook,
                    new ChartModel { DataRange = selectedRange }, includeHiddenCells: true);
                var vertical = selectedRange.Start.Col == selectedRange.End.Col;
                var stockLabelCount = checked((int)(vertical ? selectedRange.RowCount : selectedRange.ColCount));
                var stockLabels = Enumerable.Range(0, stockLabelCount).Select(i => read(
                    selectedRange.Start.Row + (vertical ? (uint)i : 0),
                    selectedRange.Start.Col + (vertical ? 0 : (uint)i)).DisplayText).ToList();
                axisLabelsList.ItemsSource = stockLabels;
                axisLabelsList.SelectedIndex = stockLabels.Count > 0 ? 0 : -1;
                return;
            }
            var formula = pendingCategory ?? sourceChart.VerbatimSeriesFormulas?
                .Select(entry => entry.CatFormula).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            if (formula is null && sourceChart.FirstColIsCategories && !isSnapshot)
            {
                var range = sourceChart.DataRange;
                var sheet = _session.Workbook.GetSheet(range.Start.Sheet);
                if (sheet is not null)
                {
                    var prefix = $"'{sheet.Name.Replace("'", "''")}'!";
                    if (sourceChart.SeriesInRows)
                    {
                        var firstColumn = range.Start.Col + (sourceChart.FirstRowIsHeader ? 1u : 0u);
                        formula = prefix + SelectDataSourcePlanner.FormatCellRef(firstColumn, range.Start.Row) + ":" +
                            SelectDataSourcePlanner.FormatCellRef(range.End.Col, range.Start.Row);
                    }
                    else
                    {
                        var firstRow = range.Start.Row + (sourceChart.FirstRowIsHeader ? 1u : 0u);
                        formula = prefix + SelectDataSourcePlanner.FormatCellRef(range.Start.Col, firstRow) + ":" +
                            SelectDataSourcePlanner.FormatCellRef(range.Start.Col, range.End.Row);
                    }
                }
            }
            var reference = await ShowChartCategoryReferenceDialogAsync(formula ?? string.Empty, ResolveSeriesRange,
                (Window)TopLevel.GetTopLevel(axisLabelsList)!);
            if (reference is null || ResolveSeriesRange(reference) == ResolveSeriesRange(formula ?? string.Empty))
                return;
            pendingCategory = reference;
            inManualSeriesMode = true;
            var selected = ResolveSeriesRange(reference)!.Value;
            var reader = FreeX.Core.Calc.ViewportService.CreateChartDataCellReader(_session.Workbook,
                new ChartModel { DataRange = selected }, includeHiddenCells: true);
            var column = selected.Start.Col == selected.End.Col;
            var count = checked((int)(column ? selected.RowCount : selected.ColCount));
            var labels = new List<string>(count);
            for (var i = 0; i < count; i++)
                labels.Add(reader(selected.Start.Row + (column ? (uint)i : 0),
                    selected.Start.Col + (column ? 0 : (uint)i)).DisplayText);
            axisLabelsList.ItemsSource = labels;
            axisLabelsList.SelectedIndex = labels.Count > 0 ? 0 : -1;
        }

        editSeriesButton.Click += (_, _) => RunGuarded(EditSelectedSeriesAsync);
        seriesList.DoubleTapped += (_, _) => RunGuarded(EditSelectedSeriesAsync);
        axisLabelsList.DoubleTapped += (_, _) => RunGuarded(EditAxisLabelsAsync);

        removeSeriesButton.Click += (_, _) =>
        {
            var idx = seriesList.SelectedIndex;
            if (idx < 0)
                return;
            inManualSeriesMode = true;
            if (idx < realSeriesCount)
            {
                pendingSeriesRemovals.Add(idx);
                if (idx < seriesXmlIndexes.Count)
                {
                    pendingNames.Remove(seriesXmlIndexes[idx]);
                    pendingValues.Remove(seriesXmlIndexes[idx]);
                    pendingXy.Remove(seriesXmlIndexes[idx]);
                    seriesXmlIndexes.RemoveAt(idx);
                }
                if (idx < previewValues.Count)
                    previewValues.RemoveAt(idx);
                realSeriesCount--;
            }
            else if (isXy && idx - realSeriesCount < pendingXyAdditions.Count)
                pendingXyAdditions.RemoveAt(idx - realSeriesCount);
            else if (idx - realSeriesCount < pendingAdditions.Count)
                pendingAdditions.RemoveAt(idx - realSeriesCount);

            seriesItems.RemoveAt(idx);
            seriesList.ItemsSource = null;
            seriesList.ItemsSource = seriesItems;
            seriesList.SelectedIndex = seriesItems.Count == 0 ? -1 : Math.Min(idx, seriesItems.Count - 1);
            RefreshButtonState();
        };

        editAxisLabelsButton.Click += (_, _) => RunGuarded(EditAxisLabelsAsync);

        // ---- Initial population of the preview lists -----------------------------------------
        RefreshLists();

        // ---- Dialog layout -------------------------------------------------------------------
        var dialog = NewChartDialog(
            UiText.Get(SelectDataSourcePlanner.DialogTitleResourceKey),
            SelectDataSourcePlanner.DialogAutomationId);
        AvaloniaCompactDialogChrome.ApplyWindow(dialog, SelectDataSourceDialogChromeStyle);
        // WPF SelectDataSourceDialog is a 620x500 outer window; Avalonia sizes are client sizes.
        dialog.SizeToContent = SizeToContent.Manual;
        dialog.Width = 620 - WpfNoResizeFrameWidth;
        dialog.Height = 500 - WpfNoResizeClientFrameHeight;
        dialog.MinWidth = 620 - WpfNoResizeFrameWidth;
        dialog.MinHeight = 500 - WpfNoResizeClientFrameHeight;

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("SelectChartData");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            var rangeText = rangeBox.Text ?? string.Empty;
            // WPF validates in the dialog: an unusable range warns, keeps the dialog open and puts the
            // caret back in the range editor with its text selected.
            if (!TryParseChartDataSourceRange(rangeText, out _))
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(
                    dialog,
                    UiText.Get(SelectDataSourcePlanner.InvalidRangeMessageResourceKey),
                    UiText.Get(SelectDataSourcePlanner.DialogTitleResourceKey));
                rangeBox.Focus();
                rangeBox.SelectAll();
                return;
            }

            // The planner result carries the range and the two check boxes; the queued series
            // removals and the hidden/empty-cell choice ride along on the same result.
            SelectDataSourceResult? WithPendingEdits(SelectDataSourceResult accepted) =>
                accepted with
                {
                    PendingSeriesRemovals = pendingSeriesRemovals.ToList(),
                    PendingSeriesNameReferences = new Dictionary<int, string>(pendingNames),
                    PendingSeriesValueReferences = new Dictionary<int, string>(pendingValues),
                    PendingSeriesAdditions = pendingAdditions.ToList(),
                    PendingCategoryReference = pendingCategory,
                    PendingXySeriesReferences = new Dictionary<int, (string Name, string X, string Y, string? Size)>(pendingXy),
                    PendingXySeriesAdditions = pendingXyAdditions.ToList(),
                    PendingStockReferences = stockChanged ? pendingStock.ToList() : null,
                    BlankDisplayMode = blankDisplayMode,
                    ShowDataInHiddenRowsAndColumns = showDataInHiddenRowsAndColumns,
                };

            var accepted = WithPendingEdits(SelectDataSourcePlanner.CreateResult(
                rangeText,
                categoriesCheck.IsChecked == true,
                switchRowColumnCheck.IsChecked == true));
            dialog.Close(accepted);
        });
        cancelButton.Click += (_, _) => dialog.Close((SelectDataSourceResult?)null);

        // Helper to build a panel with a list on the left and buttons stacked on the right.
        Grid MakeListPanel(SelectDataSourceListPanelDescriptor panel, ListBox list, IEnumerable<Button> buttons, double helpBottomMargin)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // WPF: a plain title 2px above grey inline help, which carries 6px below.
            var header = new StackPanel();
            header.Children.Add(new TextBlock { Text = StripDisplayMnemonic(UiText.Get(panel.TitleResourceKey)), FontSize = 12, FontFamily = FormulaBarFontFamily, Margin = new Thickness(0, 0, 0, 2) });
            var panelHelp = CreateChartDialogInlineHelp(StripDisplayMnemonic(UiText.Get(panel.ListField.HelpResourceKey!)));
            panelHelp.Margin = new Thickness(0, 0, 0, helpBottomMargin);
            header.Children.Add(panelHelp);
            grid.Children.Add(header);

            Grid.SetRow(list, 1);
            grid.Children.Add(list);

            var buttonStack = new StackPanel { Margin = new Thickness(8, 20, 0, 0), Spacing = 4 };
            foreach (var b in buttons)
                buttonStack.Children.Add(b);
            Grid.SetColumn(buttonStack, 1);
            Grid.SetRowSpan(buttonStack, 2);
            grid.Children.Add(buttonStack);

            return grid;
        }

        // ---- Hidden and Empty Cells info button -----------------------------------------------
        // WPF: 150 wide, left aligned, 16px above the OK/Cancel row. The compact Avalonia button has
        // wider padding than the WPF one, so 150 is the minimum and a longer caption can still grow it.
        var hiddenEmptyButton = CreateChartButton(UiText.Get(hiddenEmptyAction.LabelResourceKey), 150);
        hiddenEmptyButton.Width = double.NaN;
        hiddenEmptyButton.HorizontalAlignment = AvaloniaHorizontalAlignment.Left;
        hiddenEmptyButton.Margin = new Thickness(0, 0, 0, 16);
        AutomationProperties.SetAutomationId(hiddenEmptyButton, hiddenEmptyAction.AutomationId);
        hiddenEmptyButton.Click += (_, _) => RunGuarded(async () =>
        {
            var settings = await ShowHiddenEmptyCellSettingsDialogAsync(
                dialog,
                blankDisplayMode,
                showDataInHiddenRowsAndColumns);
            if (settings is not { } chosen)
                return;

            blankDisplayMode = chosen.BlankDisplayMode;
            showDataInHiddenRowsAndColumns = chosen.ShowDataInHiddenRowsAndColumns;
        });

        // WPF stacks the rows with their own margins (no uniform spacing): label 4px above the range
        // editor, check boxes 10px below / 8px above their neighbours, list panels 8px apart.
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 0,
            MinWidth = 588,
            Children =
            {
                // Range label + picker button + text box
                new TextBlock { Text = StripDisplayMnemonic(UiText.Get(rangeField.LabelResourceKey)), FontSize = 12, FontFamily = FormulaBarFontFamily, Margin = new Thickness(0, 0, 0, 4) },
                rangeRow,
                switchRowColumnCheck,
                // Legend Entries (Series) panel
                MakeListPanel(
                    seriesPanel,
                    seriesList,
                    new[] { addSeriesButton, editSeriesButton, removeSeriesButton },
                    helpBottomMargin: 6),
                // Horizontal (Category) Axis Labels panel
                MakeListPanel(
                    axisLabelsPanel,
                    axisLabelsList,
                    new[] { editAxisLabelsButton },
                    helpBottomMargin: 6),
                // First column is categories checkbox
                categoriesCheck,
                hiddenEmptyButton,
                // OK / Cancel
                buttonRow,
            },
        };
        AttachDialogRangePicker(dialog, rangePickButton, rangeBox, "range.chart-data-source.range");
        // WPF opens with the range text selected, which also leaves OK defaulted.
        dialog.Opened += (_, _) => AvaloniaCompactDialogChrome.FocusAndSelect(rangeBox);

        return await dialog.ShowDialog<SelectDataSourceResult?>(this);
    }

    /// <summary>The blank-cell display mode and hidden-data visibility chosen in the sub-dialog.</summary>
    private readonly record struct HiddenEmptyCellSettingsChoice(
        ChartBlankDisplayMode BlankDisplayMode,
        bool ShowDataInHiddenRowsAndColumns);

    /// <summary>
    /// The Select Data Source sub-dialog matching WPF <c>HiddenEmptyCellSettingsDialog</c>: three radio
    /// buttons for how blank cells plot and a check box for hidden rows and columns. Returns null when
    /// cancelled; the caller applies the choice through
    /// <see cref="ChartCommandWorkflowPlanner.BuildHiddenEmptyCellsCommand"/> after the parent dialog is
    /// accepted.
    /// </summary>
    private static async Task<HiddenEmptyCellSettingsChoice?> ShowHiddenEmptyCellSettingsDialogAsync(
        Window owner,
        ChartBlankDisplayMode blankDisplayMode,
        bool showDataInHiddenRowsAndColumns)
    {
        const string BlankDisplayGroup = "SelectDataSourceHiddenEmptyBlankDisplay";
        var gapsButton = CreateChartRadioButton(
            UiText.Get("SelectDataSource_HiddenEmptyCells_GapsOption"),
            BlankDisplayGroup,
            blankDisplayMode is not (ChartBlankDisplayMode.Zero or ChartBlankDisplayMode.Span));
        var zeroButton = CreateChartRadioButton(
            UiText.Get("SelectDataSource_HiddenEmptyCells_ZeroOption"),
            BlankDisplayGroup,
            blankDisplayMode == ChartBlankDisplayMode.Zero);
        var connectButton = CreateChartRadioButton(
            UiText.Get("SelectDataSource_HiddenEmptyCells_ConnectOption"),
            BlankDisplayGroup,
            blankDisplayMode == ChartBlankDisplayMode.Span);
        var showHiddenDataBox = CreateChartCheckBox(
            UiText.Get("SelectDataSource_HiddenEmptyCells_ShowHiddenDataOption"),
            showDataInHiddenRowsAndColumns);
        AutomationProperties.SetAutomationId(gapsButton, "HiddenEmptyCellsGapsOption");
        AutomationProperties.SetAutomationId(zeroButton, "HiddenEmptyCellsZeroOption");
        AutomationProperties.SetAutomationId(connectButton, "HiddenEmptyCellsConnectOption");
        AutomationProperties.SetAutomationId(showHiddenDataBox, "HiddenEmptyCellsShowHiddenDataCheck");

        // WPF: radios 4px apart (16px glyph rows), the check box 16px below them. The Avalonia rows are
        // 20px, so 2px comes off each gap to keep the pitch.
        gapsButton.Margin = new Thickness(0, 0, 0, 0);
        zeroButton.Margin = new Thickness(0, 0, 0, 0);
        connectButton.Margin = new Thickness(0);
        showHiddenDataBox.MinHeight = 20;
        showHiddenDataBox.MaxHeight = 20;
        showHiddenDataBox.Margin = new Thickness(0, 14, 0, 0);

        var checkedButton = zeroButton.IsChecked == true ? zeroButton
            : connectButton.IsChecked == true ? connectButton
            : gapsButton;
        var settingsDialog = NewChartDialog(
            UiText.Get(SelectDataSourcePlanner.HiddenEmptyCellsTitleResourceKey),
            "SelectChartDataHiddenEmptyDialog",
            checkedButton);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("HiddenEmptyCells");
        buttonRow.Margin = new Thickness(0, 20, 0, 0);
        okButton.Click += (_, _) =>
        {
            var mode = zeroButton.IsChecked == true
                ? ChartBlankDisplayMode.Zero
                : connectButton.IsChecked == true
                    ? ChartBlankDisplayMode.Span
                    : ChartBlankDisplayMode.Gap;
            settingsDialog.Close((HiddenEmptyCellSettingsChoice?)new HiddenEmptyCellSettingsChoice(
                mode,
                showHiddenDataBox.IsChecked == true));
        };
        cancelButton.Click += (_, _) => settingsDialog.Close((HiddenEmptyCellSettingsChoice?)null);

        // WPF HiddenEmptyCellSettingsDialog is a 360x280 window with a 16px margin.
        HostChartDialogContent(
            settingsDialog,
            360,
            new StackPanel
            {
                Spacing = 0,
                Children =
                {
                    new TextBlock
                    {
                        Text = UiText.Get("SelectDataSource_HiddenEmptyCells_ShowEmptyCellsAsLabel"),
                        FontSize = 12,
                        FontFamily = FormulaBarFontFamily,
                        Margin = new Thickness(0, 0, 0, 8),
                    },
                    gapsButton,
                    zeroButton,
                    connectButton,
                    showHiddenDataBox,
                },
            },
            buttonRow,
            fixedWpfHeight: 280);

        return await settingsDialog.ShowDialog<HiddenEmptyCellSettingsChoice?>(owner);
    }

    // ---- Chart Design: layout toggles (real, SetChartLayoutCommand) -----------------------------------

    private async Task ShowChartTitlesDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.ChartTitles;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        var displayChart = LiveChartTitleResolver.Apply(_session.Workbook, chart, _session.ActiveSheet.Id);
        if (displayChart.AutoTitleKept && !displayChart.AutoTitleDeleted && displayChart.Title is null)
        {
            var request = ChartLayoutRequestBuilder.TryBuild(displayChart, new PlotRect(0, 0, 300, 200),
                BuildChartSourceAccessor(chart), ChartTextMeasurer,
                _session.Workbook.GetSheet(chart.DataRange.Start.Sheet),
                FreeX.App.Services.ChartSeriesNameResolver.Create(_session.Workbook, chart),
                FreeX.App.Services.ChartSeriesValueResolver.Create(_session.Workbook, chart));
            if (request is not null)
                displayChart = LiveChartTitleResolver.ApplyAutomatic(request).Chart;
        }
        var current = ChartTitlesPlanner.Read(displayChart);
        var result = await ShowChartTitlesDialogAsync(current.ChartTitle, current.XAxisTitle, current.YAxisTitle, chart.TitleOverlay);
        if (result is not { } titles)
            return;

        if (!IsCurrentChartTarget(chart))
            return;

        // The shared planner trims/collapses each title and drops axis titles for axis-less chart types
        // (pie/doughnut), matching Core's EnforceAxisTitleSupport.
        var planned = ChartTitlesPlanner.Plan(
            chart.Type,
            new ChartTitlesInput(titles.ChartTitle, titles.XAxisTitle, titles.YAxisTitle));
        var normalizedCurrent = ChartTitlesPlanner.Normalize(current);
        var changeTitle = planned.Title != normalizedCurrent.ChartTitle;
        var changeX = planned.XAxisTitle != normalizedCurrent.XAxisTitle;
        var changeY = planned.YAxisTitle != normalizedCurrent.YAxisTitle;
        var options = planned with
        {
            Title = changeTitle ? planned.Title : null,
            XAxisTitle = changeX ? planned.XAxisTitle : null,
            YAxisTitle = changeY ? planned.YAxisTitle : null,
            ReplaceLinkedTitle = changeTitle,
            ReplaceLinkedXAxisTitle = changeX,
            ReplaceLinkedYAxisTitle = changeY,
            TitleOverlay = titles.Overlay
        };
        ApplyChartLayout(command, chart, options);
    }

    private (string Name, string X, string Y, string? Size) GetXyReferences(ChartModel chart, int index)
    {
        var entry = chart.VerbatimSeriesFormulas?.LastOrDefault(item => item.SeriesIndex == index);
        var name = chart.SeriesNameOverrides.LastOrDefault(item => item.SeriesIndex == index)?.Formula ?? entry?.TxFormula ?? "";
        var range = chart.DataRange;
        var sheet = _session.Workbook.GetSheet(range.Start.Sheet);
        var prefix = sheet is null ? "" : $"'{sheet.Name.Replace("'", "''")}'!";
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } &&
            range.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u);
        var rows = chart.SeriesInRows;
        var startStrip = rows ? range.Start.Row : range.Start.Col;
        var firstPoint = (rows ? range.Start.Col : range.Start.Row) + (chart.FirstRowIsHeader ? 1u : 0u);
        var lastPoint = rows ? range.End.Col : range.End.Row;
        string Cell(uint col, uint row) => SelectDataSourcePlanner.FormatCellRef(col, row);
        string Strip(uint strip) => rows
            ? prefix + Cell(firstPoint, strip) + ":" + Cell(lastPoint, strip)
            : prefix + Cell(strip, firstPoint) + ":" + Cell(strip, lastPoint);
        var stride = chart.Type == ChartType.Bubble ? 2u : 1u;
        var yStrip = startStrip + 1 + (uint)index * stride;
        if (string.IsNullOrEmpty(name) && chart.FirstRowIsHeader && !snapshot)
            name = prefix + (rows ? Cell(range.Start.Col, yStrip) : Cell(yStrip, range.Start.Row));
        return (name, entry?.CatFormula ?? (snapshot ? "" : Strip(startStrip)),
            entry?.ValFormula ?? (snapshot ? "" : Strip(yStrip)),
            chart.Type == ChartType.Bubble ? entry?.BubbleSizeFormula ?? (snapshot ? "" : Strip(yStrip + 1)) : null);
    }

    private async Task<(string Name, string X, string Y, string? Size)?> ShowChartXyReferencesDialogAsync(
        (string Name, string X, string Y, string? Size) initial, Func<string, GridRange?> resolve, Window owner, bool bubble, bool requireName = false)
    {
        var name = CreateChartTextBox(initial.Name, 320);
        var x = CreateChartTextBox(initial.X, 320);
        var y = CreateChartTextBox(initial.Y, 320);
        var size = CreateChartTextBox(initial.Size ?? "", 320);
        AutomationProperties.SetAutomationId(name, "ChartXyNameReferenceBox");
        AutomationProperties.SetAutomationId(x, "ChartXyXReferenceBox");
        AutomationProperties.SetAutomationId(y, "ChartXyYReferenceBox");
        AutomationProperties.SetAutomationId(size, "ChartXySizeReferenceBox");
        var dialog = NewChartDialog(UiText.Get("SelectDataSource_EditSeriesButton"), "ChartXyReferencesDialog", name);
        var (ok, cancel, buttons) = CreateChartDialogButtons("ChartXyReferences");
        var fields = new StackPanel();
        void AddField(string label, TextBox box)
        {
            fields.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            box.Width = double.NaN;
            box.Margin = new Thickness(0, 0, 0, 8);
            fields.Children.Add(box);
        }
        AddField(UiText.Get("ChartDataLabels_SeriesName"), name);
        AddField("Series X values", x);
        AddField("Series Y values", y);
        if (bubble) AddField("Bubble size", size);
        ok.Click += (_, _) => RunGuarded(async () =>
        {
            var n = (name.Text ?? "").Trim().TrimStart('=');
            var xv = (x.Text ?? "").Trim().TrimStart('=');
            var yv = (y.Text ?? "").Trim().TrimStart('=');
            var sv = (size.Text ?? "").Trim().TrimStart('=');
            if ((requireName && string.IsNullOrEmpty(n)) ||
                (!string.IsNullOrEmpty(n) && (resolve(n) is not { } nr || nr.Start != nr.End)) ||
                resolve(xv) is null || resolve(yv) is null || (bubble && resolve(sv) is null))
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog,
                    UiText.Get("ChartLoc_EnterValidChartDataRange"), UiText.Get("SelectDataSource_EditSeriesButton"));
                return;
            }
            dialog.Close(((string Name, string X, string Y, string? Size)?)(n, xv, yv, bubble ? sv : null));
        });
        cancel.Click += (_, _) => dialog.Close(((string Name, string X, string Y, string? Size)?)null);
        HostChartDialogContent(dialog, 380, fields, buttons);
        return await dialog.ShowDialog<(string Name, string X, string Y, string? Size)?>(owner);
    }

    private async Task<string?> ShowChartCategoryReferenceDialogAsync(
        string initial, Func<string, GridRange?> resolve, Window owner)
    {
        var box = CreateChartTextBox(initial, 320);
        AutomationProperties.SetAutomationId(box, "ChartCategoryReferenceBox");
        var dialog = NewChartDialog(UiText.Get("SelectDataSource_EditAxisLabelsButton"), "ChartCategoryReferenceDialog", box);
        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartCategoryReference");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            if (resolve((box.Text ?? string.Empty).Trim()) is not { } range ||
                _session.Workbook.GetSheet(range.Start.Sheet) is not { } sheet)
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog,
                    UiText.Get("ChartLoc_EnterValidChartDataRange"), UiText.Get("SelectDataSource_EditAxisLabelsButton"));
                return;
            }
            var prefix = $"'{sheet.Name.Replace("'", "''")}'!";
            var first = SelectDataSourcePlanner.FormatCellRef(range.Start.Col, range.Start.Row);
            var last = SelectDataSourcePlanner.FormatCellRef(range.End.Col, range.End.Row);
            dialog.Close(prefix + first + (range.Start == range.End ? string.Empty : ":" + last));
        });
        cancelButton.Click += (_, _) => dialog.Close((string?)null);
        var fields = new StackPanel();
        fields.Children.Add(new TextBlock { Text = UiText.Get("SelectDataSource_EditAxisLabelsButton"), Margin = new Thickness(0, 0, 0, 4) });
        box.Width = double.NaN;
        fields.Children.Add(box);
        HostChartDialogContent(dialog, 380, fields, buttonRow);
        return await dialog.ShowDialog<string?>(owner);
    }

    private async Task<(string Name, string Values)?> ShowChartSeriesReferencesDialogAsync(
        string initialName, string initialValues, Func<string, GridRange?> resolve, Window owner, bool requireName = false)
    {
        var nameBox = CreateChartTextBox(initialName, 320);
        var valuesBox = CreateChartTextBox(initialValues, 320);
        AutomationProperties.SetAutomationId(nameBox, "ChartSeriesNameReferenceBox");
        AutomationProperties.SetAutomationId(valuesBox, "ChartSeriesValuesReferenceBox");
        var dialog = NewChartDialog(UiText.Get("SelectDataSource_EditSeriesButton"), "ChartSeriesNameDialog", nameBox);
        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartSeriesName");
        string? FormatReference(GridRange range)
        {
            if (_session.Workbook.GetSheet(range.Start.Sheet) is not { } sheet)
                return null;
            var prefix = $"'{sheet.Name.Replace("'", "''")}'!";
            var first = SelectDataSourcePlanner.FormatCellRef(range.Start.Col, range.Start.Row);
            var last = SelectDataSourcePlanner.FormatCellRef(range.End.Col, range.End.Row);
            return prefix + first + (range.Start == range.End ? string.Empty : ":" + last);
        }
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            var name = (nameBox.Text ?? string.Empty).Trim().TrimStart('=');
            var values = (valuesBox.Text ?? string.Empty).Trim().TrimStart('=');
            var nameRange = string.IsNullOrEmpty(name) ? (GridRange?)null : resolve(name);
            var valueRange = resolve(values);
            if ((requireName && string.IsNullOrEmpty(name)) ||
                (!string.IsNullOrEmpty(name) && (nameRange is null || nameRange.Value.Start != nameRange.Value.End)) ||
                valueRange is null || FormatReference(valueRange.Value) is null)
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog,
                    UiText.Get("ChartLoc_EnterValidChartDataRange"), UiText.Get("SelectDataSource_EditSeriesButton"));
                return;
            }
            dialog.Close(((string Name, string Values)?)(nameRange is { } nr ? FormatReference(nr)! : string.Empty,
                FormatReference(valueRange.Value)!));
        });
        cancelButton.Click += (_, _) => dialog.Close(((string Name, string Values)?)null);
        var fields = new StackPanel();
        void AddField(string label, TextBox box)
        {
            fields.Children.Add(new TextBlock { Text = UiText.Get(label), Margin = new Thickness(0, 0, 0, 4) });
            box.Width = double.NaN;
            box.Margin = new Thickness(0, 0, 0, 8);
            fields.Children.Add(box);
        }
        AddField("ChartDataLabels_SeriesName", nameBox);
        AddField("ChartLoc_ChartDataRangeLabel", valuesBox);
        HostChartDialogContent(dialog, 380, fields, buttonRow);
        return await dialog.ShowDialog<(string Name, string Values)?>(owner);
    }

    private async Task<(string ChartTitle, string XAxisTitle, string YAxisTitle, bool Overlay)?> ShowChartTitlesDialogAsync(
        string chartTitle,
        string xAxisTitle,
        string yAxisTitle,
        bool overlay)
    {
        var chartTitleBox = CreateChartTextBox(chartTitle, 260);
        AutomationProperties.SetAutomationId(chartTitleBox, "ChartTitleBox");
        var xAxisBox = CreateChartTextBox(xAxisTitle, 260);
        AutomationProperties.SetAutomationId(xAxisBox, "ChartXAxisTitleBox");
        var yAxisBox = CreateChartTextBox(yAxisTitle, 260);
        AutomationProperties.SetAutomationId(yAxisBox, "ChartYAxisTitleBox");

        var overlayCheck = new CheckBox { Content = UiText.Get("ChartTitles_OverlayTitle"), IsChecked = overlay };
        AutomationProperties.SetAutomationId(overlayCheck, "ChartTitleOverlayCheck");

        var dialog = NewChartDialog(UiText.Get("ChartTitles_Title"), "ChartTitlesDialog", chartTitleBox);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartTitles");
        okButton.Click += (_, _) => dialog.Close(((string, string, string, bool)?)(
            chartTitleBox.Text ?? string.Empty,
            xAxisBox.Text ?? string.Empty,
            yAxisBox.Text ?? string.Empty,
            overlayCheck.IsChecked == true));
        cancelButton.Click += (_, _) => dialog.Close(((string, string, string, bool)?)null);

        // WPF ChartTitlesDialog (380x240): each label sits 4px above a full-width box that leaves 8px
        // below, and the button row follows the last box directly.
        var titleFields = new StackPanel();
        void AddTitleInput(string labelResourceKey, TextBox box)
        {
            titleFields.Children.Add(new TextBlock
            {
                Text = StripDisplayMnemonic(UiText.Get(labelResourceKey)),
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
                Margin = new Thickness(0, 0, 0, 4),
            });
            box.Width = double.NaN;
            box.HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch;
            box.Margin = new Thickness(0, 0, 0, 8);
            titleFields.Children.Add(box);
        }

        AddTitleInput("ChartTitles_ChartTitleLabel", chartTitleBox);
        AddTitleInput("ChartTitles_XAxisTitleLabel", xAxisBox);
        AddTitleInput("ChartTitles_YAxisTitleLabel", yAxisBox);
        titleFields.Children.Add(overlayCheck);
        HostChartDialogContent(dialog, 380, titleFields, buttonRow);

        return await dialog.ShowDialog<(string, string, string, bool)?>(this);
    }

    // ---- Chart Design: Legend options (real, SetChartLayoutCommand via ChartLegendPlanner) ------------

    /// <summary>
    /// Opens the Legend options dialog (show/hide + top/bottom/left/right placement) for the selected
    /// chart, then applies the shared <see cref="ChartLegendPlanner"/> result through
    /// <see cref="SetChartLayoutCommand"/>. The planner keeps the chosen placement even when the legend is
    /// hidden so re-showing restores it.
    /// </summary>
    private async Task ShowChartLegendDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var commandLabel = UiText.Get("ChartLoc_LegendTitle");
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        var current = ChartLegendPlanner.Read(chart);
        var result = await ShowChartLegendDialogAsync(current.ShowLegend, current.Position);
        if (result is not { } edited)
            return;

        if (!IsCurrentChartTarget(chart))
            return;

        ApplyChartLayout(commandLabel, chart, ChartLegendPlanner.Plan(edited));
    }

    private async Task<ChartLegendInput?> ShowChartLegendDialogAsync(bool showLegend, ChartLegendPosition position)
    {
        var showCheck = CreateChartCheckBox(UiText.Get("ChartLoc_ShowLegend"), showLegend);
        AutomationProperties.SetAutomationId(showCheck, "ChartLegendShowCheck");

        var positionChoices = ChartLegendPlanner.GetPositionChoices();
        var positionCombo = CreateChartComboBox(260, positionChoices);
        positionCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartLegendPositionChoice.DisplayName));
        AutomationProperties.SetName(
            positionCombo,
            UiText.CreateAutomationName(UiText.Get("ChartLoc_LegendPositionLabel")));
        AutomationProperties.SetAutomationId(positionCombo, "ChartLegendPositionCombo");
        positionCombo.SelectedItem =
            positionChoices.FirstOrDefault(c => c.Position == position)
            ?? (positionChoices.Count > 0 ? positionChoices[0] : null);

        var dialog = NewChartDialog(UiText.Get("ChartLoc_LegendTitle"), "ChartLegendDialog");

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartLegend");
        okButton.Click += (_, _) =>
        {
            var chosenPosition = positionCombo.SelectedItem is ChartLegendPositionChoice picked
                ? picked.Position
                : ChartLegendPosition.Right;
            dialog.Close((ChartLegendInput?)new ChartLegendInput(showCheck.IsChecked == true, chosenPosition));
        };
        cancelButton.Click += (_, _) => dialog.Close((ChartLegendInput?)null);
        buttonRow.Margin = new Thickness(0, 8, 0, 0);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            MinWidth = 292,
            Children =
            {
                showCheck,
                new TextBlock { Text = UiText.Get("ChartLoc_LegendPositionLabel"), FontSize = 12 },
                positionCombo,
                buttonRow,
            },
        };

        return await dialog.ShowDialog<ChartLegendInput?>(this);
    }

    private void CycleChartStyle()
    {
        RunGuarded(ShowChartStyleDialogAsync);
    }

    private void CycleChartSecondaryAxis()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.SecondaryAxis;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, command))
        {
            RefreshUnsupportedChartWorkflow(command);
            return;
        }

        ApplyChartLayout(command, chart, ChartAxisPlanner.PlanSecondaryAxisToggle(chart));
    }

    // ---- Chart Format: shape fill / outline + formatting toggles (real, SetChartLayoutCommand) --------

    private async Task ShowChartShapeFillDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var commandLabel = UiText.Get("ChartLoc_ChartAreaFill");
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        var color = await ShowMoreColorsDialogAsync(
            UiText.Get("ChartLoc_ChartAreaFill"),
            chart.ChartAreaFillColor ?? ChartQuickFormatCycler.DefaultSeriesColor);
        if (color is { } chosen && IsCurrentChartTarget(chart))
            ApplyChartLayout(commandLabel, chart, new ChartLayoutOptions(ChartAreaFillColor: chosen));
    }

    private async Task ShowChartShapeOutlineDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var commandLabel = UiText.Get("ChartLoc_PlotAreaBorder");
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        var color = await ShowMoreColorsDialogAsync(
            UiText.Get("ChartLoc_PlotAreaBorder"),
            chart.PlotAreaBorderColor ?? ChartQuickFormatCycler.DefaultSeriesColor);
        if (color is { } chosen && IsCurrentChartTarget(chart))
        {
            ApplyChartLayout(commandLabel, chart, new ChartLayoutOptions(
                PlotAreaBorderColor: chosen,
                PlotAreaBorderThickness: ChartQuickFormatCycler.NextPlotAreaBorderThickness(chart.PlotAreaBorderThickness)));
        }
    }

    private async Task ShowChartPlotAreaFillDialog()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var commandLabel = UiText.Get("ChartLoc_PlotAreaFill");
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        var color = await ShowMoreColorsDialogAsync(
            UiText.Get("ChartLoc_PlotAreaFill"),
            chart.PlotAreaFillColor ?? ChartQuickFormatCycler.DefaultSeriesColor);
        if (color is { } chosen && IsCurrentChartTarget(chart))
            ApplyChartLayout(commandLabel, chart, new ChartLayoutOptions(PlotAreaFillColor: chosen));
    }

    private void CycleChartXAxisGridlines()
    {
        ExecuteChartAxisQuickCommand(ChartAxisWorkflowCommandCatalog.Gridlines(useXAxis: true), "ChartLoc_NoAxesForGridlines");
    }

    private void CycleChartYAxisGridlines()
    {
        ExecuteChartAxisQuickCommand(ChartAxisWorkflowCommandCatalog.Gridlines(useXAxis: false), "ChartLoc_NoAxesForGridlines");
    }

    private void ToggleChartXAxisLabels()
    {
        ExecuteChartAxisQuickCommand(ChartAxisWorkflowCommandCatalog.Labels(useXAxis: true), "ChartLoc_NoAxes");
    }

    private void ToggleChartYAxisLabels()
    {
        ExecuteChartAxisQuickCommand(ChartAxisWorkflowCommandCatalog.Labels(useXAxis: false), "ChartLoc_NoAxes");
    }

    private void ExecuteChartAxisQuickCommand(ChartAxisWorkflowCommandDescriptor command, string unsupportedStatusResourceKey)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        if (command.QuickCommand is not { } quickCommand)
            return;

        ExecuteRepeatableChartLayout(ChartWorkflowCaption(command), chart =>
            ChartAxisPlanner.SupportsAxes(chart.Type)
                ? ChartAxisPlanner.PlanQuickCommand(chart, command.UseXAxis, quickCommand)
                : null, UiText.Get(unsupportedStatusResourceKey));
    }

    private void ExecuteChartAxisPlannedCommand(
        ChartAxisWorkflowCommandDescriptor command,
        Func<Sheet, ChartModel, bool, ChartAxisCommandPlan> planner)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        ExecuteRepeatableChartLayout(ChartWorkflowCaption(command), chart =>
        {
            var plan = planner(_session.ActiveSheet, chart, command.UseXAxis);
            if (plan.Options is null)
                throw new ChartAxisPlanningException(ChartValidationPresentationPlanner
                    .DescribeAxisCommandIssue(plan.Issue, command.UseXAxis).Resolve(UiText.Get, UiText.Format));
            return plan.Options;
        }, UiText.Get("ChartLoc_NoAxes"));
    }

    private sealed class ChartAxisPlanningException(string message) : Exception(message);

    private void ExecuteRepeatableChartLayout(
        string caption, Func<ChartModel, ChartLayoutOptions?> plan, string unsupportedMessage)
    {
        IWorkbookCommand CreateCommand()
        {
            var selectedId = _selectedDrawingObjectKind == SelectionPaneObjectKind.Chart ? _selectedDrawingObjectId : null;
            var chart = ChartWorkflowTargetPlanner.FindSelectedOrFirstChart(_session.ActiveSheet, selectedId);
            if (chart is null)
                return new FailedWorkbookCommand(UiText.Format(ChartWorkflowCommandCatalog.SelectChartBeforeUsingStatusResourceKey, caption));
            try
            {
                return plan(chart) is { } options
                    ? ChartCommandWorkflowPlanner.BuildLayoutCommand(_session.ActiveSheet.Id, chart, options)
                    : new FailedWorkbookCommand(unsupportedMessage);
            }
            catch (ChartAxisPlanningException ex)
            {
                return new FailedWorkbookCommand(ex.Message);
            }
        }

        var result = _session.ExecuteRepeatableCommandPreservingSelection(CreateCommand);
        RefreshShell(ChartWorkflowCommandCatalog.DescribeCommandResult(result.Success, caption, result.ErrorMessage)
            .Resolve(UiText.Get, UiText.Format));
    }

}
