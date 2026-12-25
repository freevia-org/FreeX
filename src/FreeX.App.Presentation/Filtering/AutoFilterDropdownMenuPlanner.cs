using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FreeX.Core.Calc;
using FreeX.App.Presentation.ConditionalFormatting;

namespace FreeX.App.Presentation.Filtering;

public static class AutoFilterDropdownMenuPlanner
{
    public static bool TryGetAutoFilterRange(Sheet sheet, out GridRange range) =>
        AutoFilterRangeResolver.TryGetEffectiveAutoFilterRange(sheet, out range);

    public static bool TryPlan(GridRange currentRegion, CellAddress activeCell, out AutoFilterDropdownPlan plan)
    {
        plan = default!;
        if (activeCell.Sheet != currentRegion.Start.Sheet ||
            activeCell.Row != currentRegion.Start.Row ||
            activeCell.Col < currentRegion.Start.Col ||
            activeCell.Col > currentRegion.End.Col)
        {
            return false;
        }

        plan = new AutoFilterDropdownPlan(currentRegion, activeCell.Col - currentRegion.Start.Col);
        return true;
    }

    public static IReadOnlyList<AutoFilterChecklistItem> CreateChecklistItems(
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        string blankDisplayText) =>
        AutoFilterChecklistPlanner.CreateItems(null, sheet, plan, blankDisplayText);

    public static IReadOnlyList<AutoFilterChecklistItem> CreateChecklistItems(
        Workbook? workbook,
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        string blankDisplayText) =>
        AutoFilterChecklistPlanner.CreateItems(workbook, sheet, plan, blankDisplayText);

    public static AutoFilterMenuPlan CreateMenuPlan(
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        IAutoFilterMenuTextProvider textProvider,
        string blankDisplayText) =>
        CreateMenuPlan(null, sheet, plan, textProvider, blankDisplayText);

    public static AutoFilterMenuPlan CreateMenuPlan(
        Workbook? workbook,
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        IAutoFilterMenuTextProvider textProvider,
        string blankDisplayText)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(textProvider);
        ArgumentNullException.ThrowIfNull(blankDisplayText);

        var headerText = SpreadsheetDisplayFormatter.FormatCellValue(
            sheet.GetValue(plan.Range.Start.Row, plan.Range.Start.Col + plan.FilterColumnOffset));
        if (string.IsNullOrWhiteSpace(headerText))
            headerText = textProvider.Format("AutoFilter_ColumnHeader", CellAddress.NumberToColumnName(plan.Range.Start.Col + plan.FilterColumnOffset));

        var filterKind = DetectFilterKind(workbook, sheet, plan);
        var sortLabels = GetSortLabels(filterKind, textProvider);
        var filterEntry = AutoFilterMenuCatalog.CreateFilterFamilyEntry(filterKind, textProvider);
        var colorOptions = CollectColorOptions(workbook, sheet, plan, textProvider);
        var iconOptions = CollectIconOptions(workbook, sheet, plan, textProvider);

        // R87-commands-autofilter-sort-5-2: "Clear Filter From <Column>" must reflect whether THIS
        // column carries an active filter criterion, not whether ANY column in the AutoFilter range
        // does -- HasActiveFilter(sheet, range) answers the latter (used by the toolbar's "Clear"
        // button, which clears every column at once) and would keep the per-column entry enabled even
        // for an unfiltered column just because a sibling column has a filter.
        var filterCol = plan.Range.Start.Col + plan.FilterColumnOffset;
        var hasActiveFilter = HasActiveFilterOnColumn(sheet, filterCol);
        var entries = new List<AutoFilterMenuEntry>
        {
            new(sortLabels.Ascending, AutoFilterMenuEntryKind.SortAscending),
            new(sortLabels.Descending, AutoFilterMenuEntryKind.SortDescending),
        };
        // R76-render-autofilter-dropdown-4-2: Excel offers "Sort by Color" right alongside the
        // A-Z/Z-A sort entries whenever the column has fill/font colors to sort by -- it sits next
        // to the sort entries, not down in the filter section where "Filter by Color" lives.
        if (colorOptions.Count > 0)
            entries.Add(new AutoFilterMenuEntry(textProvider.Get("AutoFilter_SortByColor"), AutoFilterMenuEntryKind.SortByColor));
        entries.Add(CreateSeparator());
        entries.Add(new(textProvider.Format("AutoFilter_ClearFilterFrom", headerText), AutoFilterMenuEntryKind.ClearFilter, isEnabled: hasActiveFilter));
        if (colorOptions.Count > 0)
            entries.Add(new AutoFilterMenuEntry(textProvider.Get("AutoFilter_FilterByColor"), AutoFilterMenuEntryKind.FilterByColor));
        if (iconOptions.Count > 0)
            entries.Add(new AutoFilterMenuEntry(textProvider.Get("AutoFilter_FilterByIcon"), AutoFilterMenuEntryKind.FilterByIcon));
        entries.Add(filterEntry);
        entries.Add(CreateSeparator());
        entries.Add(new AutoFilterMenuEntry(textProvider.Get("AutoFilter_Search"), AutoFilterMenuEntryKind.Search));
        var checklistEntries = CreateChecklistEntries(workbook, sheet, plan, blankDisplayText);
        entries.Add(new AutoFilterMenuEntry(
            textProvider.Get("AutoFilter_SelectAll"),
            AutoFilterMenuEntryKind.SelectAll,
            isChecked: ComputeSelectAllState(checklistEntries)));
        entries.Add(CreateSeparator());

        entries.AddRange(checklistEntries);

        return new AutoFilterMenuPlan(
            headerText,
            filterKind,
            entries,
            colorOptions,
            AutoFilterMenuCatalog.CreateSections(entries, textProvider),
            iconOptions);
    }

    private static AutoFilterMenuEntry CreateSeparator() =>
        new(string.Empty, AutoFilterMenuEntryKind.Separator, isEnabled: false);

    public static (string Ascending, string Descending) GetSortLabels(
        AutoFilterMenuFilterKind filterKind,
        IAutoFilterMenuTextProvider textProvider) =>
        filterKind switch
        {
            AutoFilterMenuFilterKind.Number => (
                textProvider.Get("AutoFilter_SortSmallestToLargest"),
                textProvider.Get("AutoFilter_SortLargestToSmallest")),
            AutoFilterMenuFilterKind.Date => (
                textProvider.Get("AutoFilter_SortOldestToNewest"),
                textProvider.Get("AutoFilter_SortNewestToOldest")),
            _ => (
                textProvider.Get("AutoFilter_SortAToZ"),
                textProvider.Get("AutoFilter_SortZToA"))
        };

    private static IReadOnlyList<AutoFilterMenuEntry> CreateChecklistEntries(
        Workbook? workbook,
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        string blankDisplayText)
    {
        var items = CreateChecklistItems(workbook, sheet, plan, blankDisplayText);
        if (items.Count == 0)
            return items.Select(item => new AutoFilterMenuEntry(item)).ToList();

        var filterColumn = plan.Range.Start.Col + plan.FilterColumnOffset;

        // R45-commands-autofilter-topbottom-3-1: reopening a column's dropdown must reflect THIS
        // column's own persisted filter selection, never rows an unrelated column's filter happens
        // to be hiding. Excel ANDs criteria across columns via sheet.FilterHiddenRows (the recomputed
        // union), but each column's own checklist stays scoped to its own mechanism -- see
        // sheet.ActiveValueFilterColumns / sheet.ColumnFilterOwnedRows for the per-column state.
        if (sheet.ActiveValueFilterColumns.TryGetValue(filterColumn, out var allowedValues))
        {
            // R108-app-presentation-autofilter-checklist-case-1: match FilterAllowedValueMatcher's
            // case-insensitive semantics (FilterCommand.cs) and AutoFilterChecklistPlanner's own
            // distinct-value dedup comparer -- both are OrdinalIgnoreCase. A case-sensitive
            // comparison here would falsely uncheck a case-variant entry (e.g. checklist shows
            // "apple" today because that row's casing was scanned first, but the persisted filter
            // recorded "Apple") even though the live filter still allows it.
            var allowedSet = new HashSet<string>(allowedValues, StringComparer.OrdinalIgnoreCase);
            return items
                .Select(item => new AutoFilterMenuEntry(item with { IsChecked = allowedSet.Contains(item.Value) }))
                .ToList();
        }

        if (sheet.ColumnFilterOwnedRows.TryGetValue(filterColumn, out var ownedHiddenRows) && ownedHiddenRows.Count > 0)
        {
            var visibleValues = CollectValuesNotOwnedHidden(sheet, plan, filterColumn, ownedHiddenRows);
            return items
                .Select(item => new AutoFilterMenuEntry(item with { IsChecked = visibleValues.Contains(item.Value) }))
                .ToList();
        }

        // No filter mechanism is owned by this column: every value stays checked, regardless of
        // whether some OTHER column's filter is currently hiding rows in the range.
        return items.Select(item => new AutoFilterMenuEntry(item with { IsChecked = true })).ToList();
    }

    private static HashSet<string> CollectValuesNotOwnedHidden(
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        uint filterColumn,
        HashSet<uint> ownedHiddenRows)
    {
        // R108-app-presentation-autofilter-checklist-case-1: sibling of the ActiveValueFilterColumns
        // branch above -- values collected here are matched against checklist item Value text
        // (AutoFilterChecklistPlanner's OrdinalIgnoreCase dedup key), so this set must use the same
        // comparer or a case-variant row that happens to be hidden can leave a differently-cased
        // checklist entry incorrectly checked/unchecked.
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // R104-app-presentation-autofilter-totalsrow-1: exclude a shown structured-table Totals
        // Row from this scan -- it is never a filterable data row (see GetFilterableLastRow).
        var lastRow = AutoFilterRangeResolver.GetFilterableLastRow(sheet, plan.Range);
        for (var row = AutoFilterRangeResolver.GetFilterableFirstRow(sheet, plan.Range); row <= lastRow; row++)
        {
            if (ownedHiddenRows.Contains(row))
                continue;

            values.Add(AutoFilterChecklistPlanner.ToFilterText(sheet.GetValue(row, filterColumn)));
        }

        return values;
    }

    private static bool? ComputeSelectAllState(IReadOnlyList<AutoFilterMenuEntry> checklistEntries)
    {
        if (checklistEntries.Count == 0)
            return false;

        var checkedCount = checklistEntries.Count(entry => entry.IsChecked == true);
        return checkedCount == checklistEntries.Count
            ? true
            : checkedCount == 0
                ? false
                : null;
    }

    private static IReadOnlyList<AutoFilterColorOption> CollectColorOptions(
        Workbook? workbook,
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        IAutoFilterMenuTextProvider textProvider)
    {
        if (workbook is null)
            return [];

        var filterColumn = plan.Range.Start.Col + plan.FilterColumnOffset;
        var fillColors = new List<CellColor>();
        var fontColors = new List<CellColor>();
        var seenFillColors = new HashSet<CellColor>();
        var seenFontColors = new HashSet<CellColor>();
        var hasNoFill = false;

        // R104-app-presentation-autofilter-totalsrow-1: exclude a shown structured-table Totals
        // Row from the color scan -- it is never a filterable data row (see GetFilterableLastRow).
        var lastColorRow = AutoFilterRangeResolver.GetFilterableLastRow(sheet, plan.Range);
        for (var row = AutoFilterRangeResolver.GetFilterableFirstRow(sheet, plan.Range); row <= lastColorRow; row++)
        {
            // filter-by-color-cf: offer the color Excel would actually display for this cell —
            // including any conditional-formatting-driven fill/font color — not just the cell's
            // static stored style, so a CF-red cell shows up under its CF color rather than under
            // "No Fill".
            var cell = sheet.GetCell(row, filterColumn);
            var address = new CellAddress(sheet.Id, row, filterColumn);
            // spill-overlay-root F5/F6: GetCell returns null for a non-anchor dynamic-array spill
            // member (its value lives only in the sheet's spill overlay -- see Sheet.GetValue's
            // remarks), so a value-keyed CF rule (CellValue, ContainsText/BeginsWith/EndsWith,
            // Blanks/Errors) would otherwise always be judged against BlankValue.Instance for that
            // row and never contribute its color to the swatch list. Pass GetValue's spill-aware
            // result as effectiveValue, mirroring the R149 SortCommand fix, so a CF color that only
            // fires on a spill member is offered here too.
            var effectiveValue = sheet.GetValue(row, filterColumn);
            var fillColor = SortCommand.GetEffectiveColor(workbook, sheet, address, cell, wantFill: true, effectiveValue: effectiveValue);
            if (fillColor is { } fill)
            {
                if (seenFillColors.Add(fill))
                    fillColors.Add(fill);
            }
            else
            {
                hasNoFill = true;
            }

            var fontColor = SortCommand.GetEffectiveColor(workbook, sheet, address, cell, wantFill: false, effectiveValue: effectiveValue) ?? CellColor.Black;
            if (!fontColor.IsBlack && seenFontColors.Add(fontColor))
                fontColors.Add(fontColor);
        }

        var options = new List<AutoFilterColorOption>();
        options.AddRange(fillColors.Select(color =>
            new AutoFilterColorOption(FormatHexColor(color), AutoFilterColorFilterKind.CellFillColor, color)));
        // A font-colored column can expose the Filter by Color menu even when none of its cells
        // has a fill. More generally, Excel exposes the color actions for an all-unfilled column
        // too: No Fill is itself a valid color choice, even when it matches every data row.
        if (hasNoFill)
            options.Add(new AutoFilterColorOption(textProvider.Get("AutoFilter_NoFill"), AutoFilterColorFilterKind.NoFill, null));
        options.AddRange(fontColors.Select(color =>
            new AutoFilterColorOption(FormatHexColor(color), AutoFilterColorFilterKind.FontColor, color)));
        return options;
    }

    private static IReadOnlyList<AutoFilterIconOption> CollectIconOptions(
        Workbook? workbook,
        Sheet sheet,
        AutoFilterDropdownPlan plan,
        IAutoFilterMenuTextProvider textProvider)
    {
        if (workbook is null)
            return [];

        var filterColumn = plan.Range.Start.Col + plan.FilterColumnOffset;
        var viewport = new ViewportService();
        var icons = new HashSet<(string Style, int Id)>(new IconKeyComparer());
        var hasNoIcon = false;
        var firstRow = AutoFilterRangeResolver.GetFilterableFirstRow(sheet, plan.Range);
        var lastRow = AutoFilterRangeResolver.GetFilterableLastRow(sheet, plan.Range);
        for (var row = firstRow; row <= lastRow; row++)
        {
            var address = new CellAddress(sheet.Id, row, filterColumn);
            var icon = viewport.GetEffectiveConditionalIcon(workbook, address, sheet.GetValue(address));
            if (icon is { } value)
                icons.Add((value.Style, value.IconIndex));
            else
                hasNoIcon = true;
        }

        var styleOrder = ConditionalFormatIconSetCatalog.GalleryOptions
            .Select((option, index) => (option.Style, index))
            .ToDictionary(item => item.Style, item => item.index, StringComparer.OrdinalIgnoreCase);
        var options = icons
            .OrderBy(item => styleOrder.TryGetValue(item.Style, out var index) ? index : int.MaxValue)
            .ThenBy(item => item.Style, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id)
            .Select(item => new AutoFilterIconOption(
                FormatIconLabel(item.Style, item.Id, textProvider), item.Style, item.Id))
            .ToList();
        if (hasNoIcon)
            options.Add(new AutoFilterIconOption(textProvider.Get("AutoFilter_NoCellIcon"), "NoIcons", 0, IsNoIcon: true));
        return options;
    }

    private static string FormatIconLabel(
        string style,
        int iconId,
        IAutoFilterMenuTextProvider textProvider)
    {
        var option = ConditionalFormatIconSetCatalog.GalleryOptions
            .FirstOrDefault(candidate => string.Equals(candidate.Style, style, StringComparison.OrdinalIgnoreCase));
        var family = option is null ? style : textProvider.Get(option.LabelKey);
        return $"{family} — {iconId + 1}";
    }

    private sealed class IconKeyComparer : IEqualityComparer<(string Style, int Id)>
    {
        public bool Equals((string Style, int Id) x, (string Style, int Id) y) =>
            x.Id == y.Id && string.Equals(x.Style, y.Style, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Style, int Id) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Style), obj.Id);
    }

    /// <summary>
    /// Builds the <see cref="SortCommand"/> a shell runs when the user picks one of the
    /// <see cref="AutoFilterMenuPlan.ColorOptions"/> swatches under the Sort-by-Color entry: rows
    /// whose effective cell/font color matches <paramref name="option"/> move to the top (mirroring
    /// Excel's "Sort by Color"), using <see cref="SortOn.CellColor"/>/<see cref="SortOn.FontColor"/>
    /// with that color as the <see cref="SortKey.TargetColor"/>. For an all-unfilled column, the
    /// sole "No Fill" choice uses the no-target cell-color ordering; because every data row is
    /// unfilled, that remains a stable no-op.
    /// </summary>
    public static SortCommand CreateSortByColorCommand(
        SheetId sheetId,
        GridRange range,
        uint columnOffset,
        AutoFilterColorOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (option.Kind == AutoFilterColorFilterKind.NoFill)
        {
            // With an all-unfilled column this is the only available color sort choice. The
            // existing no-target CellColor ordering keeps unfilled cells last and is stable when
            // every row is unfilled.
            return new SortCommand(sheetId, range, [new SortKey(columnOffset, Ascending: true, SortOn.CellColor)]);
        }

        if (option.Color is not { } color)
            throw new ArgumentException("Sort by Color requires a specific color, not No Fill.", nameof(option));

        var sortOn = option.Kind == AutoFilterColorFilterKind.FontColor ? SortOn.FontColor : SortOn.CellColor;
        return new SortCommand(sheetId, range, [new SortKey(columnOffset, Ascending: true, sortOn, color)]);
    }

    /// <summary>
    /// Returns color choices that have a meaningful Sort-by-Color target. A lone No Fill choice is
    /// retained for an all-unfilled column so Excel's enabled color action has a non-empty submenu;
    /// when actual colors exist, No Fill remains a filter choice rather than a sort target.
    /// </summary>
    public static IReadOnlyList<AutoFilterColorOption> GetSortByColorOptions(
        IReadOnlyList<AutoFilterColorOption> colorOptions)
    {
        ArgumentNullException.ThrowIfNull(colorOptions);
        var coloredOptions = colorOptions.Where(option => option.Color is not null).ToArray();
        if (coloredOptions.Length > 0)
            return coloredOptions;

        return colorOptions.Count == 1 && colorOptions[0].Kind == AutoFilterColorFilterKind.NoFill
            ? colorOptions
            : [];
    }

    /// <summary>
    /// An untouched date-group checklist retains its calendar rule. Applying its current
    /// leaves as literal values would exclude future dates in the selected period.
    /// </summary>
    public static bool ShouldPreserveDateGroupFilter(
        Sheet sheet, GridRange range, uint columnOffset, bool checklistEdited, string? search, string? criteria)
    {
        if (checklistEdited || !string.IsNullOrWhiteSpace(search) || !string.IsNullOrWhiteSpace(criteria) ||
            columnOffset >= range.ColCount)
            return false;

        if (sheet.AutoFilter is { } autoFilter && !string.IsNullOrWhiteSpace(autoFilter.Reference))
        {
            try
            {
                if (GridRange.Parse(autoFilter.Reference, sheet.Id) == range &&
                    autoFilter.FilterColumns.Any(column => column.ColumnId == columnOffset && column.DateGroups.Count > 0))
                    return true;
            }
            catch (FormatException) { }
        }

        return sheet.StructuredTables.Any(table => table.Range == range &&
            table.FilterColumns.Any(column => column.ColumnId == columnOffset && column.DateGroups.Count > 0));
    }

    /// <summary>
    /// True when <paramref name="filterCol"/> specifically (not some other column of the same
    /// AutoFilter range) currently carries an active filter criterion -- either a value-list filter
    /// (<see cref="Sheet.ActiveValueFilterColumns"/>), a row-owning condition/Top-10/Above-Average
    /// filter, or typed worksheet/table color and icon filter metadata.
    /// Used by <see cref="CreateMenuPlan"/> to enable/disable that column's own
    /// "Clear Filter From &lt;Column&gt;" entry, mirroring Excel (which only enables it when the
    /// column itself is filtered).
    /// </summary>
    public static bool HasActiveFilterOnColumn(Sheet sheet, uint filterCol)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (sheet.ActiveValueFilterColumns.ContainsKey(filterCol) ||
            (sheet.ColumnFilterOwnedRows.TryGetValue(filterCol, out var owned) && owned.Count > 0))
        {
            return true;
        }

        // A color, icon or date-group criterion can match every row, leaving no owned hidden rows.
        // Its typed metadata is still an active criterion, so keep Clear Filter enabled.
        if (sheet.AutoFilter is { } autoFilter && !string.IsNullOrWhiteSpace(autoFilter.Reference))
        {
            try
            {
                var range = GridRange.Parse(autoFilter.Reference, sheet.Id);
                if (autoFilter.FilterColumns.Any(column =>
                        (column.IconFilter is not null || column.ColorFilter is not null || column.DateGroups.Count > 0) &&
                        column.ColumnId >= 0 &&
                        range.Start.Col + (uint)column.ColumnId == filterCol))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore malformed retained metadata; it cannot safely identify a column.
            }
        }

        return sheet.StructuredTables.Any(table => table.FilterColumns.Any(column =>
            (column.IconFilter is not null || column.ColorFilter is not null || column.DateGroups.Count > 0) &&
            column.ColumnId >= 0 &&
            column.ColumnId < table.Columns.Count &&
            table.Range.Start.Col + (uint)column.ColumnId == filterCol));
    }

    public static bool HasActiveFilter(Sheet sheet, GridRange range)
    {
        var firstDataRow = AutoFilterRangeResolver.GetFilterableFirstRow(sheet, range);
        var lastDataRow = range.End.Row;
        if (sheet.FilterHiddenRows.Count == 0 || firstDataRow > lastDataRow)
            return false;

        if ((uint)sheet.FilterHiddenRows.Count < range.RowCount)
        {
            foreach (var row in sheet.FilterHiddenRows)
            {
                if (row >= firstDataRow && row <= lastDataRow)
                    return true;
            }

            return false;
        }

        for (var row = firstDataRow; row <= lastDataRow; row++)
        {
            if (sheet.FilterHiddenRows.Contains(row))
                return true;
        }

        return false;
    }

    private static AutoFilterMenuFilterKind DetectFilterKind(Workbook? workbook, Sheet sheet, AutoFilterDropdownPlan plan)
    {
        var filterColumn = plan.Range.Start.Col + plan.FilterColumnOffset;
        var hasTypedValues = false;
        var allNumbers = true;
        var allDates = true;

        // R104-app-presentation-autofilter-totalsrow-1: exclude a shown structured-table Totals
        // Row from kind detection -- its SUBTOTAL aggregate (or custom formula result / text
        // label) is never part of the filterable data set (see GetFilterableLastRow), so it must
        // not sway whether Excel offers Number/Date/Text Filters for this column.
        var lastKindRow = AutoFilterRangeResolver.GetFilterableLastRow(sheet, plan.Range);
        for (var row = AutoFilterRangeResolver.GetFilterableFirstRow(sheet, plan.Range); row <= lastKindRow; row++)
        {
            var value = sheet.GetValue(row, filterColumn);
            if (value is BlankValue)
                continue;

            hasTypedValues = true;
            allNumbers &= value is NumberValue;

            // R103-app-presentation-autofilter-1-1: Excel decides the Date-Filters family purely
            // from the cell's number format, not from any separate "date value" runtime type (it
            // has none -- a date is just a formatted double). FreeX's formula engine mirrors that
            // at the storage layer for literal dates (DateTimeValue), but DATE()/EDATE()/EOMONTH()
            // and any date arithmetic (`=OrderDate+30`, `=TODAY()-7`) always compute a plain
            // NumberValue, so a "Due Date" column built from a formula must also check the cell's
            // resolved number format, not just the ScalarValue's CLR type, or it wrongly gets
            // Number Filters instead of Date Filters even though it visibly displays as dates.
            var isDate = value is DateTimeValue ||
                (workbook is not null && value is NumberValue && IsDateFormattedFilterCell(workbook, sheet, row, filterColumn));
            allDates &= isDate;
        }

        if (hasTypedValues && allDates)
            return AutoFilterMenuFilterKind.Date;
        if (hasTypedValues && allNumbers)
            return AutoFilterMenuFilterKind.Number;
        return AutoFilterMenuFilterKind.Text;
    }

    private static bool IsDateFormattedFilterCell(Workbook workbook, Sheet sheet, uint row, uint col)
    {
        var cell = sheet.GetCell(row, col);
        var styleId = cell is not null && cell.StyleId != StyleId.Default
            ? cell.StyleId
            : sheet.GetStyleOnly(row, col) ?? StyleId.Default;

        var numberFormat = workbook.GetStyle(styleId).NumberFormat;
        return !string.IsNullOrEmpty(numberFormat) && NumberFormatter.IsDateTimeNumberFormat(numberFormat);
    }

    private static string FormatHexColor(CellColor color) =>
        $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
