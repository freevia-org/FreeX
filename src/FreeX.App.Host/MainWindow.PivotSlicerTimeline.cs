using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void RefreshSlicerTimelinePane()
    {
        if (SlicerTimelinePane is null)
            return;

        var sourceSession = new SlicerTimelineSourceSession(_workbook);
        var slicers = _workbook.Slicers
            .Where(slicer => !string.IsNullOrWhiteSpace(slicer.Name))
            .Select(sourceSession.BuildSlicerPaneItem)
            .ToList();
        var timelines = _workbook.Timelines
            .Where(timeline => !string.IsNullOrWhiteSpace(timeline.Name))
            .Select(sourceSession.BuildTimelinePaneItem)
            .ToList();

        SlicerItemsControl.ItemsSource = slicers;
        TimelineItemsControl.ItemsSource = timelines;
        if (slicers.Count == 0 && timelines.Count == 0)
        {
            SlicerTimelinePane.Visibility = Visibility.Collapsed;
            _slicerTimelinePaneDismissed = false;
        }
        else if (!_slicerTimelinePaneDismissed)
            SlicerTimelinePane.Visibility = Visibility.Visible;
    }

    private void SlicerTimelinePaneCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _slicerTimelinePaneDismissed = true;
        SlicerTimelinePane.Visibility = Visibility.Collapsed;
    }

    private void SlicerTileButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SlicerTileItem tile })
            return;

        SlicerModel? slicer = null;
        foreach (var item in _workbook.Slicers)
        {
            if (!string.Equals(item.Name, tile.SlicerName, StringComparison.OrdinalIgnoreCase))
                continue;

            slicer = item;
            break;
        }

        if (slicer is null)
            return;

        var gesture = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
            ? SlicerSelectionGesture.Extend
            : (Keyboard.Modifiers & ModifierKeys.Control) != 0
                ? SlicerSelectionGesture.Toggle
                : SlicerSelectionGesture.Replace;
        ApplySlicerTimelinePlan(
            PivotApplication.PlanSlicerSelection(slicer, tile.Caption, gesture),
            "Slicer");
    }

    private void SlicerClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string slicerName })
            return;

        ApplySlicerTimelinePlan(PivotApplication.PlanClearSlicer(slicerName), "Slicer");
    }

    private void TimelineApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TimelinePaneItem item })
            return;

        ApplySlicerTimelinePlan(
            PivotApplication.PlanTimelineRange(item.Name, item.SelectedStartDate, item.SelectedEndDate),
            "Timeline");
    }

    private void TimelineClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TimelinePaneItem item })
            return;

        ApplySlicerTimelinePlan(PivotApplication.PlanClearTimeline(item.Name), "Timeline");
    }

    // ── Native slicer / timeline click handlers (from GridView.TryHandleNativeSlicerTimelineClick) ──

    private void OnNativeSlicerClearFilterRequested(string slicerName)
    {
        ApplySlicerTimelinePlan(PivotApplication.PlanClearSlicer(slicerName), "Slicer");
    }

    internal void OnNativeSlicerTileToggleRequested(string slicerName, string caption)
    {
        ApplySlicerTimelinePlan(
            PivotApplication.PlanSlicerSelection(
                slicerName,
                caption,
                SlicerSelectionGesture.Replace),
            "Slicer");
    }

    private void OnNativeTimelineClearFilterRequested(string timelineName)
    {
        ApplySlicerTimelinePlan(PivotApplication.PlanClearTimeline(timelineName), "Timeline");
    }

    private void OnNativeTimelineGranularityMenuRequested(string timelineName, Point gridPoint)
    {
        var timeline = _workbook.Timelines.FirstOrDefault(item =>
            string.Equals(item.Name, timelineName, StringComparison.OrdinalIgnoreCase));
        if (timeline is null)
            return;

        var currentGranularity = TimelineGranularityOptions.FromLevel(
            timeline.Level,
            SlicerTimelineGranularity.Resolve(timeline));
        var menu = BuildTimelineGranularityMenu(timeline, currentGranularity);
        menu.PlacementTarget = SheetGrid;
        menu.Placement = PlacementMode.RelativePoint;
        menu.HorizontalOffset = gridPoint.X;
        menu.VerticalOffset = gridPoint.Y;
        menu.IsOpen = true;
    }

    internal ContextMenu BuildTimelineGranularityMenu(
        TimelineModel timeline,
        TimelineGranularity currentGranularity)
    {
        var menu = new ContextMenu();
        foreach (var granularity in TimelineGranularityOptions.All)
        {
            var label = TimelineGranularityOptions.MenuLabel(granularity);
            var item = new MenuItem
            {
                Header = label,
                IsCheckable = true,
                IsChecked = granularity == currentGranularity,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(
                item,
                $"TimelineGranularity_{label}");
            System.Windows.Automation.AutomationProperties.SetName(item, label);
            menu.Items.Add(item);
            item.Click += (_, _) =>
            {
                // MenuItem check marks are independent in WPF. Make the choices behave as a
                // single-selection list, and keep the selected option checked when re-clicked.
                foreach (var other in menu.Items.OfType<MenuItem>())
                    other.IsChecked = ReferenceEquals(other, item);

                ApplySlicerTimelinePlan(
                    PivotApplication.PlanTimelineGranularity(timeline.Name, granularity),
                    "Timeline");
            };
        }

        return menu;
    }

    private void OnNativeTimelineRangeRequested(string timelineName, string? startDate, string? endDate)
    {
        ApplySlicerTimelinePlan(
            PivotApplication.PlanTimelineRange(timelineName, startDate, endDate),
            "Timeline");
    }

    private bool ApplySlicerTimelinePlan(PivotApplicationPlan? plan, string title) =>
        plan is not null && ApplyPivotApplicationPlan(plan, title);
}
