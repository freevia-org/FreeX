using FreeX.App.Presentation;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public sealed record DataValidationDropdownCellBounds(
    double Left,
    double Top,
    double Width,
    double Height);

public sealed record DataValidationDropdownBounds(
    double Left,
    double Top,
    double Width,
    double Height);

public sealed record DataValidationDropdownPlan(
    IReadOnlyList<string> Items,
    string? SelectedItem,
    DataValidationDropdownBounds Bounds);

public static class DataValidationDropdownPlanner
{
    // Excel displays up to 32,767 items for a worksheet-backed data-validation list.
    public const int MaximumValidationDropdownItems = 32_767;
    // Keep the text-entry "Pick From Drop-down List" guard independent from DV's Excel limit.
    public const int MaximumTextEntryPickListItems = 10_000;
    public const double MinimumWidth = 18;
    public const double MaximumWidth = 160;
    public const double MinimumHeight = 18;

    /// <summary>
    /// True when <paramref name="activeCell"/> carries an in-cell list validation that shows a
    /// dropdown with at least one selectable item. This is the layout-free predicate behind the
    /// "Pick From Drop-down List" cell context-menu command: it answers "is there a list to pick from?"
    /// without needing the cell's pixel bounds (which <see cref="TryPlan"/> requires for placement).
    /// </summary>
    public static bool HasDropdownList(Workbook workbook, Sheet sheet, CellAddress activeCell)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        if (activeCell.Sheet != sheet.Id)
            return false;

        if (TryGetValidationDropdownItems(workbook, sheet, activeCell, out var validationItems))
            return validationItems.Count > 0;

        var pickListItems = GetTextEntryPickListItems(sheet, activeCell);
        return pickListItems.Count > 0 && pickListItems.Count <= MaximumTextEntryPickListItems;
    }

    public static bool TryPlan(
        Workbook workbook,
        Sheet sheet,
        CellAddress activeCell,
        DataValidationDropdownCellBounds cellBounds,
        out DataValidationDropdownPlan plan)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        plan = default!;
        if (activeCell.Sheet != sheet.Id || !HasUsableBounds(cellBounds))
            return false;

        if (!TryGetValidationDropdownItems(workbook, sheet, activeCell, out var items))
            return false;

        if (items.Count == 0)
            return false;

        // Expose an indexed list so UI item views can retain the lazy worksheet source.
        // Limit the displayed prefix without changing the values accepted by the rule.
        items = new DropdownItems(items, Math.Min(items.Count, MaximumValidationDropdownItems));

        var currentText = FormatCellValue(sheet.GetValue(activeCell));
        var selectedItem = FindSelectedItem(items, currentText);

        var width = Math.Max(MinimumWidth, Math.Min(cellBounds.Width, MaximumWidth));
        var height = Math.Max(MinimumHeight, cellBounds.Height);
        plan = new DataValidationDropdownPlan(
            items,
            selectedItem,
            new DataValidationDropdownBounds(
                cellBounds.Left + cellBounds.Width - width,
                cellBounds.Top,
                width,
                height));
        return true;
    }

    private sealed class DropdownItems(IReadOnlyList<string> source, int count) : IReadOnlyList<string>, System.Collections.IList
    {
        public int Count => count;
        public string this[int index] => (uint)index < (uint)count
            ? source[index]
            : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<string> GetEnumerator()
        {
            for (var index = 0; index < count; index++)
                yield return source[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        object? System.Collections.IList.this[int index]
        {
            get => this[index];
            set => throw new NotSupportedException();
        }

        bool System.Collections.IList.IsReadOnly => true;
        bool System.Collections.IList.IsFixedSize => true;
        bool System.Collections.ICollection.IsSynchronized => false;
        object System.Collections.ICollection.SyncRoot => this;
        int System.Collections.IList.IndexOf(object? value)
        {
            if (value is not string text)
                return -1;
            for (var index = 0; index < count; index++)
                if (string.Equals(this[index], text, StringComparison.Ordinal))
                    return index;
            return -1;
        }

        bool System.Collections.IList.Contains(object? value) => ((System.Collections.IList)this).IndexOf(value) >= 0;
        void System.Collections.ICollection.CopyTo(Array array, int index)
        {
            for (var i = 0; i < count; i++)
                array.SetValue(this[i], index + i);
        }

        int System.Collections.IList.Add(object? value) => throw new NotSupportedException();
        void System.Collections.IList.Clear() => throw new NotSupportedException();
        void System.Collections.IList.Insert(int index, object? value) => throw new NotSupportedException();
        void System.Collections.IList.Remove(object? value) => throw new NotSupportedException();
        void System.Collections.IList.RemoveAt(int index) => throw new NotSupportedException();
    }

    private static bool HasUsableBounds(DataValidationDropdownCellBounds bounds) =>
        IsFinite(bounds.Left) &&
        IsFinite(bounds.Top) &&
        IsFinite(bounds.Width) &&
        IsFinite(bounds.Height) &&
        bounds.Width >= 0 &&
        bounds.Height >= 0;

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);

    private static DataValidation? FindDropdownRule(IEnumerable<DataValidation> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Type == DvType.List && rule.ShowDropdown)
                return rule;
        }

        return null;
    }

    /// <summary>
    /// Resolves the items "Pick From Drop-down List" should offer for <paramref name="activeCell"/>:
    /// the in-cell list validation's items when one applies, otherwise (matching Excel, where this
    /// command works on any plain text column with no Data Validation at all) the distinct text
    /// values from the contiguous run of non-blank cells in the same column as the active cell.
    /// </summary>
    public static IReadOnlyList<string> GetTextEntryPickListItems(Sheet sheet, CellAddress activeCell)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (activeCell.Sheet != sheet.Id)
            return Array.Empty<string>();

        var candidates = CellValueAutoCompleteSuggester.CollectContiguousColumnTextEntries(sheet, activeCell);
        if (candidates.Count == 0)
            return Array.Empty<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<string>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (seen.Add(candidate))
                items.Add(candidate);
        }

        // Excel displays the distinct entries alphabetically in the plain-cell
        // Pick From Drop-down List. The collector's nearest-first order is useful
        // for autocomplete, but makes this menu appear in reverse row order.
        items.Sort(StringComparer.CurrentCultureIgnoreCase);
        return items;
    }

    private static bool TryGetValidationDropdownItems(
        Workbook workbook,
        Sheet sheet,
        CellAddress activeCell,
        out IReadOnlyList<string> items)
    {
        var rule = FindDropdownRule(DataValidationService.GetApplicable(sheet, activeCell));
        if (rule is not null)
        {
            try
            {
                items = DataValidationService.GetListItems(rule, sheet, activeCell, workbook);
                return true;
            }
            catch
            {
                items = Array.Empty<string>();
                return false;
            }
        }

        items = Array.Empty<string>();
        return false;
    }

    private static string? FindSelectedItem(IReadOnlyList<string> items, string currentText)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (string.Equals(item, currentText, StringComparison.OrdinalIgnoreCase))
                return item;
        }

        return null;
    }

    private static string FormatCellValue(ScalarValue? value) =>
        SpreadsheetDisplayFormatter.FormatCellValue(value);
}
