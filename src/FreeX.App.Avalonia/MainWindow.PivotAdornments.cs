using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaGrid = Avalonia.Controls.Grid;
using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using AvaloniaPath = Avalonia.Controls.Shapes.Path;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // Pivot header dropdown visuals — match WPF GridView.Rendering.AutoFilter.cs constants.
    // Background and border mirror WPF's PivotHeaderDropdownButtonBrush (228,233,240) / BorderPen (132,141,154).
    private static readonly IBrush PivotDropdownButtonBg = new ImmutableSolidColorBrush(Color.FromRgb(228, 233, 240));
    private static readonly IBrush PivotDropdownButtonBorder = new ImmutableSolidColorBrush(Color.FromRgb(132, 141, 154));
    private static readonly IBrush PivotDropdownGlyphBrush = new ImmutableSolidColorBrush(Color.FromRgb(45, 55, 65));
    private static readonly IBrush PivotActiveDropdownGlyphBrush = new ImmutableSolidColorBrush(Color.FromRgb(15, 109, 140));

    // Padding reserved in the cell text for expand/collapse buttons (matches WPF PivotExpandCollapseButtonReserve).
    internal const double PivotExpandCollapseButtonSize = 8;
    internal const double PivotExpandCollapseButtonReserve = PivotExpandCollapseButtonSize + 6;

    /// <summary>Raised when the user activates a visible pivot row +/- glyph.</summary>
    internal event EventHandler<PivotRowLabelExpansionRequestedEventArgs>? PivotRowLabelExpansionRequested;

    /// <summary>
    /// Rebuilds <see cref="_pivotHeaderDropdownTargets"/> and <see cref="_pivotRowLabelAdornments"/>
    /// for the current sheet. Called once at the start of <see cref="BuildSheetGrid"/> so every cell
    /// decorated in the same pass uses a consistent snapshot.
    /// </summary>
    private void BuildPivotAdornmentLookups(Workbook workbook, Sheet sheet)
    {
        var headerTargets = PivotGridAdornmentPlanner.BuildHeaderTargets(workbook, sheet);
        _pivotHeaderDropdownTargets = new Dictionary<(uint, uint), PivotHeaderDropdownTargetModel>(headerTargets.Count);
        foreach (var target in headerTargets)
            _pivotHeaderDropdownTargets[(target.HeaderCell.Row, target.HeaderCell.Col)] = target.MenuTarget;

        _pivotRowLabelAdornments = PivotGridAdornmentPlanner.BuildRowLabelAdornments(workbook, sheet);
        _pivotColumnLabelAdornments = PivotGridAdornmentPlanner.BuildColumnLabelAdornments(workbook, sheet);
    }

    /// <summary>
    /// Wraps a pivot header cell's content with a dropdown button when the cell is identified as a
    /// pivot header dropdown target. Mirrors <see cref="DecorateAutoFilterHeaderCell"/> but for pivot
    /// field-header cells (Row Labels, Column Labels, Page field dropdowns).
    /// </summary>
    private Border DecoratePivotHeaderCell(Border cellBorder, CellAddress address, double zoomFactor)
    {
        if (!_pivotHeaderDropdownTargets.TryGetValue((address.Row, address.Col), out var menuTarget))
            return cellBorder;

        var isActive = menuTarget.IsActive;

        var content = cellBorder.Child;
        cellBorder.Child = null;

        // Downward-triangle glyph — same geometry as the AutoFilter chevron. WPF draws this whole
        // button (box + glyph) inside a single logical coordinate space that is then scaled as a
        // unit by the SheetGrid's zoom RenderTransform; Avalonia has no such global transform, so
        // every coordinate here must be multiplied by zoomFactor explicitly to stay proportional
        // to the (already zoom-scaled) header cell it sits in -- mirrors DecorateAutoFilterHeaderCell.
        // Active: funnel icon (blue); inactive: simple filled triangle (dark grey).
        var chevronPath = isActive
            ? new AvaloniaPath
            {
                Data = Geometry.Parse(FormattableString.Invariant(
                    $"M{3 * zoomFactor},{2 * zoomFactor} L{12 * zoomFactor},{2 * zoomFactor} L{8.5 * zoomFactor},{6 * zoomFactor} L{8.5 * zoomFactor},{12 * zoomFactor} L{6.5 * zoomFactor},{12 * zoomFactor} L{6.5 * zoomFactor},{6 * zoomFactor} Z")),
                Fill = PivotActiveDropdownGlyphBrush,
                Stretch = Stretch.None,
            }
            : new AvaloniaPath
            {
                Data = Geometry.Parse(FormattableString.Invariant(
                    $"M{4.5 * zoomFactor},{6.5 * zoomFactor} L{10.5 * zoomFactor},{6.5 * zoomFactor} L{7.5 * zoomFactor},{10.5 * zoomFactor} Z")),
                Fill = PivotDropdownGlyphBrush,
                Stretch = Stretch.None,
            };

        // WPF uses a solid light-blue-grey background (PivotHeaderDropdownButtonBrush = RGB 228,233,240).
        // Use a styled Border+PointerPressed rather than Button so the chevron renders in headless
        // captures (Avalonia Button needs its ContentPresenter template to display its Content in
        // headless-platform mode; the autofilter Button works because the live-app theme is loaded,
        // but in --parity-grid headless captures only the intrinsic layout/render pipeline runs).
        var buttonBorder = new WorksheetPivotDropdown
        {
            Width = 15 * zoomFactor,
            MinWidth = 15 * zoomFactor,
            Background = PivotDropdownButtonBg,
            BorderBrush = PivotDropdownButtonBorder,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2 * zoomFactor, 0),
            Child = chevronPath,
            Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
        };
        AutomationProperties.SetAutomationId(buttonBorder, $"PivotDropdown_{address.Row}_{address.Col}");
        AutomationProperties.SetName(buttonBorder, UiText.Get("PivotLoc_FieldDropdownAutomationName"));

        // Capture menuTarget for the click lambda (avoids repeated dictionary lookup).
        var capturedTarget = menuTarget;
        buttonBorder.OpenDropdownAction = () => OpenPivotHeaderDropdownMenuFromCell(buttonBorder, capturedTarget);
        buttonBorder.PointerPressed += (_, args) =>
        {
            var point = args.GetCurrentPoint(buttonBorder);
            if (point.Properties.IsLeftButtonPressed)
            {
                OpenPivotHeaderDropdownMenuFromCell(buttonBorder, capturedTarget);
                args.Handled = true;
            }
        };
        buttonBorder.Focusable = true;
        AttachPivotChartHeaderContextMenu(buttonBorder, capturedTarget);

        var grid = new AvaloniaGrid { ClipToBounds = true };
        if (content is Control existing)
            grid.Children.Add(existing);
        grid.Children.Add(buttonBorder);
        cellBorder.Child = grid;
        return cellBorder;
    }

    /// <summary>
    /// Returns the extra leading text padding (in logical pixels) that should be reserved for a
    /// pivot row-label cell with an expand/collapse adornment. Returns 0 for non-adornment cells.
    /// </summary>
    private double GetPivotRowLabelTextPadding(uint row, uint col)
    {
        foreach (var adornment in _pivotRowLabelAdornments)
        {
            if (adornment.Cell.Row == row && adornment.Cell.Col == col && adornment.ReserveTextPadding)
                return PivotExpandCollapseButtonReserve;
        }
        if (_pivotColumnLabelAdornments.Any(adornment => adornment.Cell.Row == row && adornment.Cell.Col == col))
            return PivotExpandCollapseButtonReserve;
        return 0;
    }

    /// <summary>
    /// Adds the interactive +/- hit target for a row-label adornment. The request is routed out as
    /// a typed event so the workbook command layer remains the sole owner of persisted state.
    /// </summary>
    private Border DecoratePivotRowLabelCell(Border cellBorder, CellAddress address, double zoomFactor)
    {
        var rowAdornment = _pivotRowLabelAdornments.FirstOrDefault(candidate =>
            candidate.Cell.Row == address.Row && candidate.Cell.Col == address.Col);
        var columnAdornment = _pivotColumnLabelAdornments.FirstOrDefault(candidate =>
            candidate.Cell.Row == address.Row && candidate.Cell.Col == address.Col);
        var hasRowAdornment = rowAdornment.ShowExpandCollapseButton;
        var hasColumnAdornment = columnAdornment.ShowExpandCollapseButton;
        if (!hasRowAdornment && !hasColumnAdornment)
            return cellBorder;
        var isExpanded = hasRowAdornment ? rowAdornment.IsExpanded : columnAdornment.IsExpanded;
        var axis = hasRowAdornment ? PivotFieldAxis.Row : PivotFieldAxis.Column;

        var pointSize = PivotExpandCollapseButtonSize * zoomFactor;
        var glyphBrush = PivotDropdownGlyphBrush;
        var horizontal = new AvaloniaPath
        {
            Data = Geometry.Parse(FormattableString.Invariant(
                $"M{2 * zoomFactor},{4 * zoomFactor} L{6 * zoomFactor},{4 * zoomFactor}")),
            Stroke = glyphBrush,
            StrokeThickness = Math.Max(0.75, zoomFactor),
            Stretch = Stretch.None,
        };
        var glyphGrid = new AvaloniaGrid();
        glyphGrid.Children.Add(horizontal);
        if (isExpanded)
        {
            glyphGrid.Children.Add(new AvaloniaPath
            {
                Data = Geometry.Parse(FormattableString.Invariant(
                    $"M{4 * zoomFactor},{2 * zoomFactor} L{4 * zoomFactor},{6 * zoomFactor}")),
                Stroke = glyphBrush,
                StrokeThickness = Math.Max(0.75, zoomFactor),
                Stretch = Stretch.None,
            });
        }

        var glyphBox = new Border
        {
            Width = pointSize,
            Height = pointSize,
            BorderBrush = PivotDropdownButtonBorder,
            BorderThickness = new Thickness(Math.Max(0.75, zoomFactor)),
            Background = Brushes.White,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Center,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            Child = glyphGrid,
        };
        var hitTarget = new Border
        {
            Width = PivotExpandCollapseButtonReserve * zoomFactor,
            MinWidth = PivotExpandCollapseButtonReserve * zoomFactor,
            Background = Brushes.Transparent,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            VerticalAlignment = AvaloniaVerticalAlignment.Stretch,
            Child = glyphBox,
            Cursor = new global::Avalonia.Input.Cursor(global::Avalonia.Input.StandardCursorType.Hand),
            Focusable = true,
        };

        AutomationProperties.SetAutomationId(hitTarget, $"PivotExpandCollapse_{address.Row}_{address.Col}");
        AutomationProperties.SetName(
            hitTarget,
            isExpanded ? "Collapse pivot item" : "Expand pivot item");
        hitTarget.PointerPressed += (_, args) =>
        {
            if (!args.GetCurrentPoint(hitTarget).Properties.IsLeftButtonPressed)
                return;

            PivotRowLabelExpansionRequested?.Invoke(
                this,
                new PivotRowLabelExpansionRequestedEventArgs(address, expanded: !isExpanded, axis));
            args.Handled = true;
        };

        var content = cellBorder.Child;
        cellBorder.Child = null;
        var grid = new AvaloniaGrid { ClipToBounds = true };
        if (content is Control existing)
            grid.Children.Add(existing);
        grid.Children.Add(hitTarget);
        cellBorder.Child = grid;
        return cellBorder;
    }

    /// <summary>
    /// Opens the pivot field header dropdown menu when the inline dropdown button is clicked.
    /// Reuses <see cref="ShowPivotHeaderDropdownFromTarget"/> which renders the same context menu
    /// as the pivot pane's header area dropdowns.
    /// </summary>
    private void OpenPivotHeaderDropdownMenuFromCell(Control anchor, PivotHeaderDropdownTargetModel target)
    {
        // Resolve the pivot table by name so the menu builder can inspect its current state.
        var sheet = _session.ActiveSheet;
        PivotTableModel? pivot = null;
        foreach (var pt in sheet.PivotTables)
        {
            if (string.Equals(pt.Name, target.PivotTableName, StringComparison.OrdinalIgnoreCase))
            {
                pivot = pt;
                break;
            }
        }
        if (pivot is null)
            return;

        ShowPivotHeaderDropdownFromTarget(pivot, target, anchor);
    }
}

internal sealed class PivotRowLabelExpansionRequestedEventArgs(CellAddress cell, bool expanded, PivotFieldAxis axis) : EventArgs
{
    public CellAddress Cell { get; } = cell;
    public bool Expanded { get; } = expanded;
    public PivotFieldAxis Axis { get; } = axis;
}
