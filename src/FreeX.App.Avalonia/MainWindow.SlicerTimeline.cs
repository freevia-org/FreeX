using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using System.Runtime.CompilerServices;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private sealed class SlicerWheelCanvas : Canvas, IWorksheetWheelScrollOwner
    {
        public bool OwnsWorksheetWheel { get; set; }
    }

    private sealed class SlicerViewState
    {
        public int FirstRow { get; set; }
        public bool MultiSelect { get; set; }
        public int FocusedItemIndex { get; set; } = -1;
    }

    private sealed record SlicerFocusTarget(SlicerModel Slicer, string Part, int ItemIndex = -1);
    private sealed record TimelineFocusTarget(TimelineModel Timeline, bool Clear);

    private readonly ConditionalWeakTable<SlicerModel, SlicerViewState> _slicerViewStates = new();

    private SlicerFocusTarget? CaptureSlicerFocus() =>
        (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control)?.Tag as SlicerFocusTarget;

    private void RestoreSlicerFocus(SlicerFocusTarget target)
    {
        var controls = _sheetGridHost.GetVisualDescendants().OfType<Control>()
            .Where(control => control.Tag is SlicerFocusTarget candidate && ReferenceEquals(candidate.Slicer, target.Slicer))
            .ToArray();
        var replacement = controls.FirstOrDefault(control =>
            control.Tag is SlicerFocusTarget candidate && candidate.Part == target.Part &&
            candidate.ItemIndex == target.ItemIndex && control.IsEffectivelyEnabled);
        // Clearing a filter disables its button. Return focus to the current tile in that case.
        replacement ??= controls.FirstOrDefault(control =>
            control.Tag is SlicerFocusTarget { Part: "tile" } && control.IsTabStop);
        replacement?.Focus();
    }

    private TimelineFocusTarget? CaptureTimelineFocus() =>
        (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control)?.Tag as TimelineFocusTarget;

    private void RestoreTimelineFocus(TimelineFocusTarget target)
    {
        var controls = _sheetGridHost.GetVisualDescendants().OfType<Control>()
            .Where(control => control.Tag is TimelineFocusTarget candidate && ReferenceEquals(candidate.Timeline, target.Timeline))
            .ToArray();
        var replacement = controls.FirstOrDefault(control =>
            control.Tag is TimelineFocusTarget candidate && candidate.Clear == target.Clear && control.IsEffectivelyEnabled);
        replacement ??= controls.FirstOrDefault(control => control.Tag is TimelineFocusTarget { Clear: false });
        replacement?.Focus();
    }

    private const double EmusPerPixel = 9525.0;

    private static readonly IBrush SlicerBodyBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5));
    private static readonly IBrush SlicerBorderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xBF, 0xBF, 0xBF));
    private static readonly IBrush SlicerHeaderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x44, 0x72, 0xC4));
    private static readonly IBrush SlicerTileBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly IBrush SlicerSelectedTileBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xD9, 0xE2, 0xF3));
    private static readonly IBrush SlicerMutedTextBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40));
    private static readonly IBrush SlicerTrackBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
    private static readonly IBrush SlicerSelectionBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x44, 0x72, 0xC4));

    /// <summary>
    /// Adds slicer and timeline overlay visuals for the active sheet's connected
    /// <see cref="SlicerModel"/>s / <see cref="TimelineModel"/>s. The on-sheet drawing anchor is
    /// resolved to a viewport pixel rectangle, the portable <see cref="SlicerLayoutBuilder"/> /
    /// <see cref="TimelineLayoutBuilder"/> produce the geometry, and the visuals are wired so tile
    /// clicks and track clicks commit the matching filter command through the session.
    /// </summary>
    private void AddSlicerTimelineOverlays(Canvas overlay, ViewportModel viewport)
    {
        var showHeadings = _session.IsShowingHeadings;
        var zoomFactor = GetActiveZoomFactor();
        var workbook = _session.Workbook;
        var nativeVisualFilters = SlicerTimelinePanePlanner.GetNativeVisualFilters(workbook, _session.ActiveSheet);
        var sourceSession = new SlicerTimelineSourceSession(workbook);

        foreach (var slicer in nativeVisualFilters.Slicers)
        {
            if (slicer.DrawingAnchor is not { } anchor)
                continue;

            var availableItems = sourceSession.ReadSlicerSourceItems(slicer);
            foreach (var (bounds, clip) in ResolveDrawingPaneBounds(_session.ActiveSheet, viewport, anchor,
                         showHeadings, zoomFactor, wholeCells: false, minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, showFormulas: _session.IsShowingFormulas))
            {
                var state = _slicerViewStates.GetValue(slicer, static _ => new SlicerViewState());
                var layout = SlicerLayoutBuilder.BuildFull(slicer, availableItems, ToModelBounds(bounds, zoomFactor),
                    state.MultiSelect, state.FirstRow, showScrollBar: true);
                state.FirstRow = layout.FirstVisibleRow;
                var visual = CreateSlicerVisual(slicer, layout, availableItems, bounds.Width, bounds.Height, zoomFactor);
                ClipDrawingToWorksheet(visual, viewport, showHeadings, zoomFactor, bounds);
                Canvas.SetLeft(visual, bounds.Left);
                Canvas.SetTop(visual, bounds.Top);
                GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor).Children.Add(visual);
            }
        }

        foreach (var timeline in nativeVisualFilters.Timelines)
        {
            if (timeline.DrawingAnchor is not { } anchor)
                continue;

            var granularity = sourceSession.ResolveTimelineGranularity(timeline);
            foreach (var (bounds, clip) in ResolveDrawingPaneBounds(_session.ActiveSheet, viewport, anchor,
                         showHeadings, zoomFactor, wholeCells: false, minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, showFormulas: _session.IsShowingFormulas))
            {
                var layout = TimelineLayoutBuilder.Build(timeline, ToModelBounds(bounds, zoomFactor), granularity, scrollable: true);
                var visual = CreateTimelineVisual(timeline, layout, bounds.Width, bounds.Height, zoomFactor);
                ClipDrawingToWorksheet(visual, viewport, showHeadings, zoomFactor, bounds);
                Canvas.SetLeft(visual, bounds.Left);
                Canvas.SetTop(visual, bounds.Top);
                GetDrawingPaneLayer(overlay, viewport, clip, showHeadings, zoomFactor).Children.Add(visual);
            }
        }
    }

    private Control CreateSlicerVisual(
        SlicerModel slicer,
        SlicerLayoutModel layout,
        IReadOnlyList<string> availableItems,
        double width,
        double height,
        double zoomFactor,
        bool interactive = true)
    {
        // Theme the slicer from its built-in style (SlicerStyleLight1..6) against the workbook theme.
        var style = SlicerStyleColors.Resolve(slicer.StyleName, _session.Workbook.Theme);
        var bodyBrush = ToBrush(style.Body);
        var borderBrush = ToBrush(style.Border);
        var headerBrush = ToBrush(style.Header);
        var headerTextBrush = ToBrush(style.HeaderText);
        var tileBrush = ToBrush(style.Tile);
        var selectedTileBrush = ToBrush(style.SelectedTile);
        var itemTextBrush = ToBrush(style.ItemText);

        var canvas = new SlicerWheelCanvas
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Background = bodyBrush,
            ClipToBounds = true,
        };

        var headerHeight = layout.HeaderRect.Height * zoomFactor;
        AddFramedBackground(canvas, width, height, headerHeight, borderBrush, headerBrush);
        // showCaption="0" => no caption band (HeaderRect collapses to zero height in BuildFull).
        if (slicer.ShowCaption)
            AddHeaderCaption(canvas, layout.Caption, width, headerHeight, headerTextBrush);

        var state = _slicerViewStates.GetValue(slicer, static _ => new SlicerViewState());
        var tileLayer = new Canvas { Width = width, Height = height, IsHitTestVisible = interactive };
        canvas.Children.Add(tileLayer);
        ScrollBar? scroll = null;

        void UpdateTileFocus()
        {
            var tabIndex = layout.Tiles.Any(item => item.ItemIndex == state.FocusedItemIndex)
                ? state.FocusedItemIndex : layout.Tiles.FirstOrDefault().ItemIndex;
            for (var index = 0; index < Math.Min(tileLayer.Children.Count, layout.Tiles.Count); index++)
            {
                if (tileLayer.Children[index] is not Border border)
                    continue;
                var tile = layout.Tiles[index];
                border.IsTabStop = interactive && tile.ItemIndex == tabIndex;
                border.BorderBrush = SlicerHeaderBrush;
                border.BorderThickness = new Thickness(border.IsFocused ? Math.Max(1, zoomFactor) : 0);
            }
        }

        void RenderTiles()
        {
            tileLayer.Children.Clear();
            foreach (var tile in layout.Tiles)
            {
                var border = CreateTileControl(tile, zoomFactor, tileBrush, selectedTileBrush, itemTextBrush);
                if (interactive)
                {
                    border.Focusable = true;
                    border.Tag = new SlicerFocusTarget(slicer, "tile", tile.ItemIndex);
                    AutomationProperties.SetName(border, tile.Caption);
                    border.GotFocus += (_, _) =>
                    {
                        state.FocusedItemIndex = tile.ItemIndex;
                        UpdateTileFocus();
                    };
                    border.LostFocus += (_, _) => UpdateTileFocus();
                }
                tileLayer.Children.Add(border);
            }
            UpdateTileFocus();
        }

        void FocusItem(int itemIndex)
        {
            if (itemIndex < 0 || itemIndex >= layout.TotalItemCount)
                return;
            state.FocusedItemIndex = itemIndex;
            var columns = Math.Max(1, slicer.ColumnCount);
            var row = itemIndex / columns;
            if (scroll is not null && (row < layout.FirstVisibleRow || row >= layout.FirstVisibleRow + layout.VisibleRowCount))
            {
                var first = row < layout.FirstVisibleRow ? row : row - layout.VisibleRowCount + 1;
                scroll.Value = Math.Clamp(first, 0, layout.MaximumFirstVisibleRow);
            }
            for (var index = 0; index < layout.Tiles.Count; index++)
            {
                if (layout.Tiles[index].ItemIndex == itemIndex && tileLayer.Children[index] is Border border)
                {
                    UpdateTileFocus();
                    border.Focus();
                    return;
                }
            }
        }

        RenderTiles();
        if (interactive && layout.MaximumFirstVisibleRow > 0 && layout.ScrollBarRect.Width > 0)
        {
            canvas.OwnsWorksheetWheel = true;
            var wheelAccumulator = new PointerWheelNotchAccumulator();
            var rect = layout.ScrollBarRect;
            scroll = new ScrollBar
            {
                Orientation = global::Avalonia.Layout.Orientation.Vertical,
                Width = rect.Width * zoomFactor,
                Height = rect.Height * zoomFactor,
                Minimum = 0,
                Maximum = layout.MaximumFirstVisibleRow,
                ViewportSize = layout.VisibleRowCount,
                SmallChange = 1,
                LargeChange = Math.Max(1, layout.VisibleRowCount),
                Value = layout.FirstVisibleRow,
                Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0)
            };
            AutomationProperties.SetName(scroll, $"{layout.Caption} items");
            scroll.ValueChanged += (_, args) =>
            {
                var row = Math.Clamp((int)Math.Round(args.NewValue), 0, layout.MaximumFirstVisibleRow);
                if (row == layout.FirstVisibleRow)
                    return;

                var hadTileFocus = tileLayer.Children.OfType<Border>().Any(border => border.IsFocused);
                state.FirstRow = row;
                layout = SlicerLayoutBuilder.BuildFull(slicer, availableItems,
                    new LayoutRect(0, 0, width / zoomFactor, height / zoomFactor),
                    state.MultiSelect, row, showScrollBar: true);
                RenderTiles();
                if (hadTileFocus && layout.Tiles.Count > 0)
                {
                    var focused = layout.Tiles.Any(tile => tile.ItemIndex == state.FocusedItemIndex)
                        ? state.FocusedItemIndex : layout.Tiles[0].ItemIndex;
                    FocusItem(focused);
                }
            };
            canvas.PointerWheelChanged += (_, args) =>
            {
                if (!double.IsFinite(args.Delta.Y) || args.Delta.Y == 0)
                    return;
                args.Handled = true;
                var notches = ResolveChildWheelNotches(args.Delta.Y, wheelAccumulator);
                scroll.Value = Math.Clamp(scroll.Value - (double)notches * 3,
                    scroll.Minimum, scroll.Maximum);
            };
            canvas.Children.Add(scroll);
        }

        // Header chrome: multi-select (☰) and clear-filter (×) icons in the top-right of the header.
        // Rects come from the shared layout builder so WPF and Avalonia use identical geometry.
        if (slicer.ShowCaption && layout.MultiSelectIconRect.Width > 0)
        {
            var rect = layout.MultiSelectIconRect;
            if (interactive)
            {
                var button = new ToggleButton
                {
                    Content = "☰",
                    FontSize = Math.Max(1, 8 * zoomFactor),
                    Foreground = state.MultiSelect ? itemTextBrush : headerTextBrush,
                    Background = state.MultiSelect ? selectedTileBrush : Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    MinWidth = 0,
                    MinHeight = 0,
                    Width = Math.Max(1, rect.Width * zoomFactor),
                    Height = Math.Max(1, rect.Height * zoomFactor),
                    Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
                    IsChecked = state.MultiSelect
                };
                button.Tag = new SlicerFocusTarget(slicer, "multi");
                AutomationProperties.SetName(button, UiText.Get("Slicer_MultiSelect"));
                ToolTip.SetTip(button, UiText.Get("Slicer_MultiSelect"));
                button.Click += (_, _) =>
                {
                    state.MultiSelect = button.IsChecked == true;
                    button.Background = state.MultiSelect ? selectedTileBrush : Brushes.Transparent;
                    button.Foreground = state.MultiSelect ? itemTextBrush : headerTextBrush;
                    layout = layout with { MultiSelectModeActive = state.MultiSelect };
                };
                canvas.Children.Add(button);
            }
            else
            {
                canvas.Children.Add(new TextBlock
                {
                    Text = "☰",
                    FontSize = Math.Max(1, 8 * zoomFactor),
                    Foreground = headerTextBrush,
                    Width = Math.Max(1, rect.Width * zoomFactor),
                    Height = Math.Max(1, rect.Height * zoomFactor),
                    Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
                    VerticalAlignment = AvaloniaVerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    IsHitTestVisible = false,
                });
            }
        }

        if (slicer.ShowCaption && layout.ClearFilterIconRect.Width > 0)
        {
            var rect = layout.ClearFilterIconRect;
            var clearBrush = layout.HasActiveFilter ? headerTextBrush : new SolidColorBrush(Color.FromArgb(128, 255, 255, 255));
            var glyph = new TextBlock
            {
                Text = "×",
                FontSize = Math.Max(1, 8 * zoomFactor),
                Foreground = clearBrush,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = AvaloniaVerticalAlignment.Center
            };
            if (interactive)
            {
                var clear = new Button
                {
                    Content = glyph, IsEnabled = layout.HasActiveFilter,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
                    Width = Math.Max(1, rect.Width * zoomFactor),
                    Height = Math.Max(1, rect.Height * zoomFactor),
                    Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0)
                };
                clear.Tag = new SlicerFocusTarget(slicer, "clear");
                AutomationProperties.SetName(clear, UiText.Get("MainWindow_AutomationName_ClearSlicerFilter"));
                ToolTip.SetTip(clear, UiText.Get("MainWindow_AutomationName_ClearSlicerFilter"));
                clear.Click += (_, _) => HandleSlicerPointer(slicer, availableItems, layout, rect.Center);
                canvas.Children.Add(clear);
            }
            else
            {
                glyph.Width = Math.Max(1, rect.Width * zoomFactor);
                glyph.Height = Math.Max(1, rect.Height * zoomFactor);
                glyph.Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0);
                glyph.IsHitTestVisible = false;
                canvas.Children.Add(glyph);
            }
        }

        AutomationProperties.SetAutomationId(canvas, $"Slicer{slicer.Name}");
        AutomationProperties.SetName(canvas, UiText.Format("Slicer_AutomationNameFormat", layout.Caption));

        if (interactive)
        {
            canvas.PointerPressed += (_, args) =>
            {
                var current = args.GetCurrentPoint(canvas);
                if (!current.Properties.IsLeftButtonPressed)
                    return;

                var point = current.Position;
                var layoutPoint = new LayoutPoint(point.X / zoomFactor, point.Y / zoomFactor);
                if (SlicerLayoutBuilder.HitTestMultiSelectIcon(layout, layoutPoint) ||
                    layout.ClearFilterIconRect.Width > 0 && layoutPoint.X >= layout.ClearFilterIconRect.Left &&
                    layoutPoint.X <= layout.ClearFilterIconRect.Right && layoutPoint.Y >= layout.ClearFilterIconRect.Top &&
                    layoutPoint.Y <= layout.ClearFilterIconRect.Bottom ||
                    layout.ScrollBarRect.Width > 0 && layoutPoint.X >= layout.ScrollBarRect.Left &&
                    layoutPoint.Y >= layout.ScrollBarRect.Top && layoutPoint.Y <= layout.ScrollBarRect.Bottom)
                    return;

                var hit = SlicerLayoutBuilder.HitTest(layout, layoutPoint);
                if (hit is { } tile)
                    FocusItem(tile.ItemIndex);

                var additive = state.MultiSelect || args.KeyModifiers.HasFlag(KeyModifiers.Control) ||
                    OperatingSystem.IsMacOS() && args.KeyModifiers.HasFlag(KeyModifiers.Meta);
                HandleSlicerPointer(slicer, availableItems, layout, layoutPoint, additive);
                args.Handled = true;
            };
            canvas.KeyDown += (_, args) =>
            {
                if (args.Source is not Border border || !tileLayer.Children.Contains(border))
                    return;

                var index = state.FocusedItemIndex;
                var columns = Math.Max(1, slicer.ColumnCount);
                var target = args.Key switch
                {
                    Key.Left => index - 1,
                    Key.Right => index + 1,
                    Key.Up => index - columns,
                    Key.Down => index + columns,
                    Key.Home => 0,
                    Key.End => layout.TotalItemCount - 1,
                    _ => -1
                };
                if (args.Key is Key.Space or Key.Enter)
                {
                    var tile = layout.Tiles.FirstOrDefault(item => item.ItemIndex == index);
                    if (tile.ItemIndex == index && index >= 0)
                        HandleSlicerPointer(slicer, availableItems, layout, tile.Rect.Center,
                            state.MultiSelect || args.KeyModifiers.HasFlag(KeyModifiers.Control) ||
                            OperatingSystem.IsMacOS() && args.KeyModifiers.HasFlag(KeyModifiers.Meta));
                }
                else if (target >= 0 || args.Key is Key.Left or Key.Up)
                {
                    FocusItem(Math.Clamp(target, 0, Math.Max(0, layout.TotalItemCount - 1)));
                }
                else
                    return;

                args.Handled = true;
            };
        }

        return canvas;
    }

    private Border CreateTileControl(
        SlicerTileLayout tile,
        double zoomFactor,
        IBrush tileBrush,
        IBrush selectedTileBrush,
        IBrush itemTextBrush)
    {
        return new Border
        {
            Width = Math.Max(1, tile.Rect.Width * zoomFactor),
            Height = Math.Max(1, tile.Rect.Height * zoomFactor),
            Background = tile.IsSelected ? selectedTileBrush : tileBrush,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(tile.Rect.Left * zoomFactor, tile.Rect.Top * zoomFactor, 0, 0),
            Child = new TextBlock
            {
                Text = tile.Caption,
                FontSize = Math.Max(1, 10 * zoomFactor),
                Foreground = itemTextBrush,
                Margin = new Thickness(4 * zoomFactor, 0, 4 * zoomFactor, 0),
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        };
    }

    private static IBrush ToBrush(CellColor color) =>
        new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));

    private Control CreateTimelineVisual(
        TimelineModel timeline,
        TimelineLayoutModel layout,
        double width,
        double height,
        double zoomFactor,
        bool interactive = true)
    {
        var canvas = new Canvas
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Background = SlicerBodyBrush,
            ClipToBounds = true,
        };

        AddFramedBackground(canvas, width, height, layout.HeaderRect.Height * zoomFactor, SlicerBorderBrush, SlicerHeaderBrush);
        AddHeaderCaption(canvas, layout.Caption, width, layout.HeaderRect.Height * zoomFactor, Brushes.White);

        canvas.Children.Add(new TextBlock
        {
            Text = layout.DateLabel,
            FontSize = Math.Max(1, 9 * zoomFactor),
            Foreground = SlicerMutedTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(layout.DateLabelRect.Left * zoomFactor, layout.DateLabelRect.Top * zoomFactor, 0, 0),
        });

        // Granularity dropdown label ("MONTHS ▾" etc.). A transparent, keyboard-accessible button
        // overlays it and opens the same four explicit choices as the WPF native timeline.
        if (layout.GranularityDropdownRect.Width > 0)
        {
            canvas.Children.Add(new TextBlock
            {
                Text = layout.GranularityLabel,
                FontSize = Math.Max(1, 7.5 * zoomFactor),
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Width = Math.Max(1, layout.GranularityDropdownRect.Width * zoomFactor),
                Height = Math.Max(1, layout.GranularityDropdownRect.Height * zoomFactor),
                Margin = new Thickness(layout.GranularityDropdownRect.Left * zoomFactor, layout.GranularityDropdownRect.Top * zoomFactor, 0, 0),
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
                TextAlignment = TextAlignment.Right,
                IsHitTestVisible = false,
            });

            if (interactive)
            {
                var button = new Button
                {
                    Width = Math.Max(1, layout.GranularityDropdownRect.Width * zoomFactor),
                    Height = Math.Max(1, layout.GranularityDropdownRect.Height * zoomFactor),
                    Padding = new Thickness(0),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Focusable = true,
                    HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Right,
                    VerticalContentAlignment = AvaloniaVerticalAlignment.Center,
                    Margin = new Thickness(layout.GranularityDropdownRect.Left * zoomFactor, layout.GranularityDropdownRect.Top * zoomFactor, 0, 0),
                    Flyout = BuildTimelineGranularityFlyout(timeline, layout.Granularity),
                };
                button.Tag = new TimelineFocusTarget(timeline, false);
                AutomationProperties.SetAutomationId(button, $"TimelineGranularityDropdown_{timeline.Name}");
                AutomationProperties.SetName(
                    button,
                    $"{layout.Caption} granularity: {TimelineGranularityOptions.MenuLabel(layout.Granularity)}");
                ToolTip.SetTip(button, "Choose timeline granularity");
                canvas.Children.Add(button);
            }
        }

        if (layout.HasActiveFilter && layout.ClearFilterIconRect.Width > 0)
        {
            var rect = layout.ClearFilterIconRect;
            var glyph = new TextBlock
            {
                Text = layout.ClearFilterGlyph,
                FontSize = Math.Max(1, 9 * zoomFactor),
                Foreground = Brushes.White,
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false,
            };
            if (interactive)
            {
                var clear = new Button
                {
                    Content = glyph, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
                    Width = Math.Max(1, rect.Width * zoomFactor),
                    Height = Math.Max(1, rect.Height * zoomFactor),
                    Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
                    Tag = new TimelineFocusTarget(timeline, true)
                };
                AutomationProperties.SetAutomationId(clear, $"TimelineClearFilter_{timeline.Name}");
                AutomationProperties.SetName(clear, UiText.Get("MainWindow_AutomationName_ClearTimelineFilter"));
                ToolTip.SetTip(clear, UiText.Get("MainWindow_AutomationName_ClearTimelineFilter"));
                clear.Click += (_, _) => HandleTimelinePointer(timeline, layout, rect.Center);
                canvas.Children.Add(clear);
            }
            else
            {
                glyph.Width = Math.Max(1, rect.Width * zoomFactor);
                glyph.Height = Math.Max(1, rect.Height * zoomFactor);
                glyph.Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0);
                canvas.Children.Add(glyph);
            }
        }

        if (layout.YearBannerRect.Height > 0)
        {
            foreach (var (year, startX, spanWidth) in TimelineLayoutBuilder.GetYearBannerSpans(layout))
            {
                if (spanWidth >= 4)
                    AddTimelineLabel(canvas, year.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        new LayoutRect(startX, layout.YearBannerRect.Top, spanWidth, layout.YearBannerRect.Height),
                        zoomFactor, 9, TextAlignment.Left, bold: true);
            }
        }

        if (layout.TickLabelRect.Height > 0)
        {
            // Avoid generating a label for every day in a range too dense to display.
            var start = layout.WindowStart ?? layout.RangeStart;
            var end = layout.WindowEnd ?? layout.RangeEnd;
            var days = start is { } first && end is { } last ? Math.Max(0, last.DayNumber - first.DayNumber) : 0;
            var estimatedTicks = layout.Granularity switch
            {
                TimelineGranularity.Year => days / 365d + 2,
                TimelineGranularity.Quarter => days / 90d + 2,
                TimelineGranularity.Day => days + 1d,
                _ => days / 30d + 2
            };
            if (layout.TrackRect.Width / estimatedTicks >= 5)
            {
                var ticks = TimelineLayoutBuilder.GetTickLabels(layout);
                var labelWidth = ticks.Count > 0 ? Math.Min(40, layout.TrackRect.Width / ticks.Count) : 0;
                if (labelWidth >= 6)
                {
                    foreach (var (label, centerX) in ticks)
                        AddTimelineLabel(canvas, label,
                            new LayoutRect(centerX - labelWidth / 2, layout.TickLabelRect.Top, labelWidth, layout.TickLabelRect.Height),
                            zoomFactor, 8, TextAlignment.Center);
                }
            }
        }

        canvas.Children.Add(CreateTrackRect(layout.TrackRect, SlicerTrackBrush, zoomFactor));
        var selection = CreateTrackRect(layout.SelectionRect, SlicerSelectionBrush, zoomFactor);
        var startHandle = CreateTimelineHandle(layout.StartHandle, zoomFactor);
        var endHandle = CreateTimelineHandle(layout.EndHandle, zoomFactor);
        selection.IsVisible = layout.IsSelectionVisible;
        startHandle.IsVisible = layout.IsStartHandleVisible;
        endHandle.IsVisible = layout.IsEndHandleVisible;
        canvas.Children.Add(selection);
        canvas.Children.Add(startHandle);
        canvas.Children.Add(endHandle);

        if (interactive && layout.ScrollbarRect.Height > 0 &&
            TimelineLayoutBuilder.GetScrollRange(layout) is { } range && range.Last > range.First)
        {
            var bar = layout.ScrollbarRect;
            var scroll = new ScrollBar
            {
                Orientation = global::Avalonia.Layout.Orientation.Horizontal,
                Focusable = true,
                IsTabStop = true,
                Minimum = 0,
                Maximum = range.Last.DayNumber - range.First.DayNumber,
                ViewportSize = Math.Max(1, (layout.WindowEnd ?? range.Last).DayNumber - (layout.WindowStart ?? range.First).DayNumber),
                Value = Math.Clamp((layout.WindowStart ?? range.First).DayNumber - range.First.DayNumber,
                    0, range.Last.DayNumber - range.First.DayNumber),
                SmallChange = layout.Granularity switch
                {
                    TimelineGranularity.Year => 365,
                    TimelineGranularity.Quarter => 90,
                    TimelineGranularity.Month => 30,
                    _ => 1
                },
                Width = bar.Width * zoomFactor,
                Height = bar.Height * zoomFactor,
                Margin = new Thickness(bar.Left * zoomFactor, bar.Top * zoomFactor, 0, 0)
            };
            scroll.LargeChange = scroll.ViewportSize;
            AutomationProperties.SetName(scroll, UiText.Format("Timeline_ScrollAutomationNameFormat", layout.Caption));
            void CommitScrollPosition()
            {
                var fraction = scroll.Value / scroll.Maximum;
                if (TimelineLayoutBuilder.GetScrollPosition(layout, fraction) is not { } position ||
                    position == (layout.WindowStart ?? range.First))
                    return;

                var command = new SetTimelineScrollPositionCommand(timeline.Name,
                    position.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                CommitFilterPlan(PivotApplication.PlanMutation(null, command, timeline.Name), $"Timeline: {layout.Caption}");
            }

            scroll.Scroll += (_, args) =>
            {
                if (args.ScrollEventType != ScrollEventType.ThumbTrack)
                    CommitScrollPosition();
            };
            scroll.KeyDown += (_, args) =>
            {
                var value = args.Key switch
                {
                    Key.Left or Key.Down => scroll.Value - scroll.SmallChange,
                    Key.Right or Key.Up => scroll.Value + scroll.SmallChange,
                    Key.PageDown => scroll.Value - scroll.LargeChange,
                    Key.PageUp => scroll.Value + scroll.LargeChange,
                    Key.Home => scroll.Minimum,
                    Key.End => scroll.Maximum,
                    _ => double.NaN
                };
                if (double.IsNaN(value))
                    return;

                scroll.Value = Math.Clamp(value, scroll.Minimum, scroll.Maximum);
                args.Handled = true;
                CommitScrollPosition();
            };
            canvas.Children.Add(scroll);
        }
        else if (layout.ScrollbarRect.Height > 0)
        {
            var bar = layout.ScrollbarRect;
            canvas.Children.Add(CreateTrackRect(bar, SlicerTrackBrush, zoomFactor));
            var arrowWidth = bar.Width > 32 ? 14d : 0d;
            var innerWidth = Math.Max(0, bar.Width - 2 * arrowWidth);
            if (arrowWidth > 0)
            {
                AddTimelineLabel(canvas, "‹", new LayoutRect(bar.Left, bar.Top, arrowWidth, bar.Height),
                    zoomFactor, 10, TextAlignment.Center);
                AddTimelineLabel(canvas, "›", new LayoutRect(bar.Right - arrowWidth, bar.Top, arrowWidth, bar.Height),
                    zoomFactor, 10, TextAlignment.Center);
            }
            if (innerWidth > 0 && layout.ScrollThumbWidthRatio > 0)
            {
                var thumb = new LayoutRect(bar.Left + arrowWidth + innerWidth * layout.ScrollThumbLeftRatio,
                    bar.Top + 2, innerWidth * layout.ScrollThumbWidthRatio, Math.Max(1, bar.Height - 4));
                canvas.Children.Add(CreateTrackRect(thumb, SlicerBorderBrush, zoomFactor));
            }
        }

        AutomationProperties.SetAutomationId(canvas, $"Timeline{timeline.Name}");
        AutomationProperties.SetName(canvas, UiText.Format("Timeline_AutomationNameFormat", layout.Caption));

        if (interactive)
        {
            IPointer? dragPointer = null;
            var dragKind = TimelineHitKind.None;
            var dragStartX = 0d;

            void SetPreview(LayoutRect band)
            {
                PositionTimelineRect(selection, band, zoomFactor);
                PositionTimelineRect(startHandle,
                    new LayoutRect(band.Left - layout.StartHandle.Rect.Width / 2, band.Top,
                        layout.StartHandle.Rect.Width, band.Height), zoomFactor);
                PositionTimelineRect(endHandle,
                    new LayoutRect(band.Right - layout.EndHandle.Rect.Width / 2, band.Top,
                        layout.EndHandle.Rect.Width, band.Height), zoomFactor);
            }

            void ResetPreview()
            {
                PositionTimelineRect(selection, layout.SelectionRect, zoomFactor);
                PositionTimelineRect(startHandle, layout.StartHandle.Rect, zoomFactor);
                PositionTimelineRect(endHandle, layout.EndHandle.Rect, zoomFactor);
            }

            (DateOnly? Start, DateOnly? End) RangeAt(double x) =>
                TimelineLayoutBuilder.DateAt(layout, x) is { } date
                    ? SlicerTimelineHitDateResolver.ResolveRange(layout, dragKind, date)
                    : (null, null);

            void Preview(double x)
            {
                var (start, end) = RangeAt(x);
                var windowStart = layout.WindowStart ?? layout.RangeStart;
                var windowEnd = layout.WindowEnd ?? layout.RangeEnd;
                if (start is not { } first || end is not { } last ||
                    windowStart is not { } from || windowEnd is not { } to || to <= from)
                    return;

                var days = to.DayNumber - from.DayNumber;
                var left = Math.Clamp((first.DayNumber - from.DayNumber) / (double)days, 0, 1);
                var right = Math.Clamp((last.DayNumber - from.DayNumber) / (double)days, left, 1);
                SetPreview(new LayoutRect(layout.TrackRect.Left + left * layout.TrackRect.Width,
                    layout.TrackRect.Top, Math.Max(layout.StartHandle.Rect.Width, (right - left) * layout.TrackRect.Width),
                    layout.TrackRect.Height));
            }

            canvas.PointerPressed += (_, args) =>
            {
                var current = args.GetCurrentPoint(canvas);
                if (!current.Properties.IsLeftButtonPressed)
                    return;
                var point = current.Position;
                var layoutPoint = new LayoutPoint(point.X / zoomFactor, point.Y / zoomFactor);
                if (SlicerTimelineInteractionPlanner.IsTimelineGranularityDropdownHit(layout, layoutPoint) ||
                    layout.ClearFilterIconRect.Width > 0 && layoutPoint.X >= layout.ClearFilterIconRect.Left &&
                    layoutPoint.X <= layout.ClearFilterIconRect.Right && layoutPoint.Y >= layout.ClearFilterIconRect.Top &&
                    layoutPoint.Y <= layout.ClearFilterIconRect.Bottom ||
                    layout.ScrollbarRect.Height > 0 && layoutPoint.X >= layout.ScrollbarRect.Left &&
                    layoutPoint.X <= layout.ScrollbarRect.Right && layoutPoint.Y >= layout.ScrollbarRect.Top &&
                    layoutPoint.Y <= layout.ScrollbarRect.Bottom)
                    return;

                var hit = TimelineLayoutBuilder.HitTest(layout, layoutPoint);
                if (hit.Kind is TimelineHitKind.StartHandle or TimelineHitKind.EndHandle && hit.Date is not null)
                {
                    dragPointer = args.Pointer;
                    dragKind = hit.Kind;
                    dragStartX = point.X;
                    args.Pointer.Capture(canvas);
                }
                else
                {
                    HandleTimelinePointer(timeline, layout, layoutPoint);
                }
                args.Handled = true;
            };
            canvas.PointerMoved += (_, args) =>
            {
                if (args.Pointer != dragPointer)
                    return;
                Preview(args.GetPosition(canvas).X / zoomFactor);
                args.Handled = true;
            };
            canvas.PointerReleased += (_, args) =>
            {
                if (args.Pointer != dragPointer)
                    return;
                var x = args.GetPosition(canvas).X;
                var range = RangeAt(x / zoomFactor);
                dragPointer = null;
                dragKind = TimelineHitKind.None;
                args.Pointer.Capture(null);
                ResetPreview();
                if (Math.Abs(x - dragStartX) >= 2 && range.Start is { } start && range.End is { } end)
                {
                    var plan = PivotApplication.PlanTimelineRange(timeline,
                        start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                        end.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                    CommitFilterPlan(plan, $"Timeline: {layout.Caption}");
                }
                args.Handled = true;
            };
            canvas.PointerCaptureLost += (_, _) =>
            {
                if (dragPointer is null)
                    return;
                dragPointer = null;
                dragKind = TimelineHitKind.None;
                ResetPreview();
            };
        }

        return canvas;
    }

    private static void AddTimelineLabel(Canvas canvas, string text, LayoutRect rect, double zoomFactor,
        double fontSize, TextAlignment alignment, bool bold = false)
    {
        canvas.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = Math.Max(1, fontSize * zoomFactor),
            FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            Foreground = SlicerMutedTextBrush,
            Width = Math.Max(1, rect.Width * zoomFactor),
            Height = Math.Max(1, rect.Height * zoomFactor),
            Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            TextAlignment = alignment,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false
        });
    }

    private static void PositionTimelineRect(Border border, LayoutRect rect, double zoomFactor)
    {
        border.Width = Math.Max(1, rect.Width * zoomFactor);
        border.Height = Math.Max(1, rect.Height * zoomFactor);
        border.Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0);
    }

    private static Border CreateTimelineHandle(TimelineHandleLayout handle, double zoomFactor)
    {
        var rect = handle.Rect;
        return new Border
        {
            Width = Math.Max(1, rect.Width * zoomFactor),
            Height = Math.Max(1, rect.Height * zoomFactor),
            Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
            Background = Brushes.White,
            BorderBrush = SlicerBorderBrush,
            BorderThickness = new Thickness(Math.Max(1, zoomFactor)),
            CornerRadius = new CornerRadius(Math.Max(1, zoomFactor)),
            IsHitTestVisible = false
        };
    }

    private static Border CreateTrackRect(LayoutRect rect, IBrush fill, double zoomFactor) =>
        new()
        {
            Width = Math.Max(1, rect.Width * zoomFactor),
            Height = Math.Max(1, rect.Height * zoomFactor),
            Background = fill,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(rect.Left * zoomFactor, rect.Top * zoomFactor, 0, 0),
            IsHitTestVisible = false,
        };

    private static void AddFramedBackground(Canvas canvas, double width, double height, double headerHeight, IBrush borderBrush, IBrush headerBrush)
    {
        canvas.Children.Add(new Border
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        });
        if (headerHeight <= 0)
            return;

        canvas.Children.Add(new Border
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, headerHeight),
            Background = headerBrush,
            IsHitTestVisible = false,
        });
    }

    private static void AddHeaderCaption(Canvas canvas, string caption, double width, double headerHeight, IBrush textBrush)
    {
        canvas.Children.Add(new TextBlock
        {
            Text = caption,
            FontSize = 11,
            Foreground = textBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            Width = Math.Max(1, width - 10),
            Height = Math.Max(1, headerHeight),
            Margin = new Thickness(5, 0, 0, 0),
        });
    }

    private void HandleSlicerPointer(
        SlicerModel slicer,
        IReadOnlyList<string> availableItems,
        SlicerLayoutModel layout,
        LayoutPoint point,
        bool additive = false)
    {
        var plan = PivotApplication.PlanSlicerPointer(slicer, availableItems, layout, point, additive);
        if (plan is null)
            return;

        CommitFilterPlan(plan, $"Slicer: {layout.Caption}");
    }

    private void HandleTimelinePointer(TimelineModel timeline, TimelineLayoutModel layout, LayoutPoint point)
    {
        var plan = PivotApplication.PlanTimelinePointer(timeline, layout, point);
        if (plan is null)
            return;

        CommitFilterPlan(plan, $"Timeline: {layout.Caption}");
    }

    internal MenuFlyout BuildTimelineGranularityFlyout(
        TimelineModel timeline,
        TimelineGranularity currentGranularity)
    {
        var flyout = new MenuFlyout();
        foreach (var granularity in TimelineGranularityOptions.All)
        {
            var label = TimelineGranularityOptions.MenuLabel(granularity);
            var item = new MenuItem
            {
                Header = label,
                IsChecked = granularity == currentGranularity,
                ToggleType = MenuItemToggleType.Radio,
                GroupName = $"TimelineGranularity_{timeline.Name}",
            };
            AutomationProperties.SetAutomationId(item, $"TimelineGranularity_{label}");
            AutomationProperties.SetName(item, label);
            item.Click += (_, _) =>
            {
                var plan = PivotApplication.PlanTimelineGranularity(timeline.Name, granularity);
                if (plan is not null)
                    CommitFilterPlan(plan, $"Timeline: {timeline.Name}");
            };
            flyout.Items.Add(item);
        }

        return flyout;
    }

    private void CommitFilterPlan(PivotApplicationPlan plan, string status)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        ApplyPivotApplicationPlan(plan, status);
    }

    /// <summary>
    /// Resolves a drawing anchor through the sheet and viewport, including anchors that have
    /// scrolled outside the visible cells.
    /// </summary>
    private bool TryResolveAnchorBounds(
        ViewportModel viewport,
        DrawingAnchorRange anchor,
        bool showHeadings,
        double zoomFactor,
        out (double Left, double Top, double Width, double Height) bounds)
        => TryResolveDrawingAnchorBounds(_session.ActiveSheet, viewport, anchor, showHeadings, zoomFactor,
            wholeCells: false, minimumWidth: 80 * zoomFactor, minimumHeight: 44 * zoomFactor, out bounds);

    private static LayoutRect ToModelBounds((double Left, double Top, double Width, double Height) bounds, double zoomFactor) =>
        new(0, 0, bounds.Width / zoomFactor, bounds.Height / zoomFactor);

    private static double EmusToPixels(long emus) => emus / EmusPerPixel;

}
