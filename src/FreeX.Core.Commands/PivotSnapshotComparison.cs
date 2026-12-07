using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// r256: content comparison for the pivot state a command captures for undo, so a command can decide
/// post-hoc whether it wrote anything.
///
/// <para>Every pivot snapshot is a record of lists captured with <c>ToList()</c>, so record equality
/// compares them by reference and always reports "changed" -- the same trap the AutoFilter models
/// carried (r253-r255), for the fifth and sixth model family. The lists themselves hold records, and
/// of those <see cref="PivotFieldModel"/> carries collection members of its own
/// (<c>SelectedItems</c> and <c>ItemStates</c>); the rest are scalars throughout, so <c>EqualityComparer&lt;T&gt;.Default</c>
/// is the right comparison for their elements and stays right as scalar members are added.
/// <c>R256_PivotSnapshotComparisonCoverageContractTests</c> fails if that stops being true.</para>
/// </summary>
internal static class PivotSnapshotComparison
{
    private static readonly IReadOnlyList<string> NoStrings = [];

    /// <summary>
    /// Element-wise, in order. Order is content for every one of these lists: the row/column/page
    /// field order is the pivot's layout, and the filter and sort order is the order they are
    /// applied and written.
    /// </summary>
    internal static bool SameFields(IReadOnlyList<PivotFieldModel> left, IReadOnlyList<PivotFieldModel> right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (!SameField(left[i], right[i]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// <see cref="PivotFieldModel.SelectedItems"/> and <see cref="PivotFieldModel.ItemStates"/> are
    /// rebuilt rather than shared whenever a command changes field state, so both are stripped to
    /// shared instances and compared by content, leaving record equality to cover the scalar members.
    /// </summary>
    private static bool SameField(PivotFieldModel left, PivotFieldModel right) =>
        (left with { SelectedItems = NoStrings, ItemStates = NoItemStates })
            == (right with { SelectedItems = NoStrings, ItemStates = NoItemStates })
        && SameStrings(left.SelectedItems, right.SelectedItems)
        && SameItemStates(left.ItemStates, right.ItemStates);

    private static readonly IReadOnlyList<PivotFieldItemState> NoItemStates = [];

    private static bool SameItemStates(
        IReadOnlyList<PivotFieldItemState>? left,
        IReadOnlyList<PivotFieldItemState>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
                return false;
        }
        return true;
    }

    /// <summary>
    /// For element types with no collection member of their own, where record equality IS content
    /// equality. The coverage contract checks that claim against the types rather than trusting it.
    /// </summary>
    internal static bool SameScalarRecords<T>(IReadOnlyList<T> left, IReadOnlyList<T> right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
                return false;
        }
        return true;
    }


    private static readonly IReadOnlyList<char> NoChars = [];

    /// <summary>
    /// r262: <see cref="PivotCacheFieldModel"/> carries THREE collection members -- <c>SharedItems</c>,
    /// <c>SharedItemKinds</c> and <c>GroupItems</c> -- and a refresh rebuilds the cache's field list in place from the
    /// source, so both must be stripped and compared by content.
    ///
    /// <para>r261 stripped only the first, which left the second compared by REFERENCE inside the
    /// stripped record equality. That made this comparison answer "changed" after every refresh,
    /// which is why r261's RefreshPivotTable guard could never report a no-op and was reverted. The
    /// diagnosis took a round because the symptom -- a guard that never fires -- looks identical
    /// whether the command really does write every time or the comparison is simply wrong.</para>
    ///
    /// <para>The third member, <c>GroupItems</c>, was missed AGAIN when this was rewritten by hand in
    /// r262 -- and caught on its first run by the coverage contract that should have existed in r261.
    /// The fourth, <c>DiscreteGroupMap</c> (Group Selection), is stripped and compared by content too;
    /// <c>R262_CacheFieldComparisonCoverageContractTests</c> fails if a fifth is added.</para>
    /// </summary>
    internal static bool SameCacheFields(IReadOnlyList<PivotCacheFieldModel> left, IReadOnlyList<PivotCacheFieldModel> right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (Strip(left[i]) != Strip(right[i]))
                return false;
            if (!SameStrings(left[i].SharedItems, right[i].SharedItems))
                return false;
            if (!SameChars(left[i].SharedItemKinds, right[i].SharedItemKinds))
                return false;
            if (!SameStrings(left[i].GroupItems, right[i].GroupItems))
                return false;
            if (!SameInts(left[i].DiscreteGroupMap, right[i].DiscreteGroupMap))
                return false;
        }
        return true;
    }

    private static PivotCacheFieldModel Strip(PivotCacheFieldModel field) => field with
    {
        SharedItems = NoStrings,
        SharedItemKinds = NoChars,
        GroupItems = NoStrings,
        DiscreteGroupMap = null,
    };

    private static bool SameInts(IReadOnlyList<int>? left, IReadOnlyList<int>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return (left?.Count ?? 0) == 0 && (right?.Count ?? 0) == 0;
        return left.SequenceEqual(right);
    }

    private static bool SameChars(IReadOnlyList<char>? left, IReadOnlyList<char>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
                return false;
        }
        return true;
    }
    internal static bool SameStrings(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (left.Count != right.Count) return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    /// <summary>
    /// The rendered-cell half, shared by every pivot command: a pivot command's
    /// <c>_targetSnapshot</c> is the block the re-render overwrote, so comparing it against the sheet
    /// answers empirically the question r219 could not answer by reasoning -- whether the re-render
    /// produced anything different from what was already on the sheet.
    /// </summary>
    internal static bool RenderedCellsUnchanged(Sheet sheet, List<(CellAddress Address, Cell? Cell)>? targetSnapshot)
    {
        if (targetSnapshot is null)
            return true;

        foreach (var (address, cell) in targetSnapshot)
        {
            if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, address, cell))
                return false;
        }
        return true;
    }

    /// <summary>
    /// The merged-region half, for the commands that capture the merges their re-render can strip.
    /// Compared as a set over the same footprint the capture used, since re-adding the same regions
    /// in a different order is not a change the user can see or the file can record.
    /// </summary>
    internal static bool MergedRegionsUnchanged(
        Sheet sheet,
        List<GridRange>? captured,
        Func<GridRange, bool> overlapsCapturedFootprint)
    {
        if (captured is null)
            return true;

        // The predicate is the caller's own capture filter, passed in rather than reconstructed here,
        // so the set compared is by construction the set captured -- one command scopes its capture to
        // a single footprint, another to the union of two.
        var current = sheet.MergedRegions.Where(overlapsCapturedFootprint).ToList();
        if (current.Count != captured.Count)
            return false;

        foreach (var region in captured)
        {
            if (!current.Contains(region))
                return false;
        }
        return true;
    }
}
