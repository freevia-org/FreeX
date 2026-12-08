namespace FreeW.App.Presentation.DocumentView;

/// <summary>Measured flow facts, not estimated fonts, source mutation authority or renderer callbacks.</summary>
public readonly record struct DocumentKeepUnit(double FullHeightDip, double LeadingHeightDip,
    bool KeepsNext, bool BarrierBefore = false, bool BarrierAfter = false);

public readonly record struct DocumentKeepRequirement(double HeightDip, int UnitCount);
public enum DocumentKeepPlacement { Stay, NextPage, OversizedHeadOnFreshPage }
public readonly record struct DocumentKeepRowGroup(int FirstRow, int RowCount, double HeightDip);

public static class DocumentKeepWithNextPlanner
{
    public static DocumentKeepRequirement Measure(IReadOnlyList<DocumentKeepUnit> units)
    {
        ArgumentNullException.ThrowIfNull(units);
        double height = 0; var count = 0;
        for (var index = 0; index < units.Count; index++)
        {
            var unit = units[index];
            if (!double.IsFinite(unit.FullHeightDip) || unit.FullHeightDip < 0
                || !double.IsFinite(unit.LeadingHeightDip) || unit.LeadingHeightDip < 0)
                throw new ArgumentOutOfRangeException(nameof(units));
            if (index > 0 && unit.BarrierBefore) break;
            var continues = unit.KeepsNext && !unit.BarrierAfter;
            height += continues ? unit.FullHeightDip : unit.LeadingHeightDip;
            count++;
            if (!continues) break;
        }
        return new(count > 1 ? height : 0, count);
    }

    public static DocumentKeepPlacement Place(double required, double position, double currentCapacity, double freshCapacity)
    {
        if (!double.IsFinite(required) || required < 0 || !double.IsFinite(position) || position < 0
            || !double.IsFinite(currentCapacity) || currentCapacity < 0 || !double.IsFinite(freshCapacity) || freshCapacity < 0)
            throw new ArgumentOutOfRangeException(nameof(required), "Keep placement requires finite nonnegative measurements.");
        if (required <= 0) return DocumentKeepPlacement.Stay;
        if (required > freshCapacity)
            return position > 0 ? DocumentKeepPlacement.OversizedHeadOnFreshPage : DocumentKeepPlacement.Stay;
        return position + required > currentCapacity + 1e-6 ? DocumentKeepPlacement.NextPage : DocumentKeepPlacement.Stay;
    }

    /// <summary>Union legal whole-row intervals with explicitly authored outgoing row keeps.
    /// Repeating-header flags are deliberately absent: repetition alone is not a keep edge.</summary>
    public static IReadOnlyList<DocumentKeepRowGroup> GroupRows(IReadOnlyList<double> heights,
        IReadOnlyList<int> legalEndsExclusive, IReadOnlyList<bool> keepsNext)
    {
        ArgumentNullException.ThrowIfNull(heights); ArgumentNullException.ThrowIfNull(legalEndsExclusive);
        ArgumentNullException.ThrowIfNull(keepsNext);
        if (heights.Count != legalEndsExclusive.Count || heights.Count != keepsNext.Count)
            throw new ArgumentException("Measured row facts must have the same count.");
        var groups = new List<DocumentKeepRowGroup>();
        for (var first = 0; first < heights.Count;)
        {
            var end = first + 1;
            for (var row = first; row < end; row++)
            {
                if (!double.IsFinite(heights[row]) || heights[row] < 0
                    || legalEndsExclusive[row] <= row || legalEndsExclusive[row] > heights.Count)
                    throw new ArgumentOutOfRangeException(nameof(heights));
                end = Math.Max(end, legalEndsExclusive[row]);
                if (keepsNext[row] && row + 1 < heights.Count) end = Math.Max(end, row + 2);
            }
            double height = 0; for (var row = first; row < end; row++) height += heights[row];
            groups.Add(new(first, end - first, height)); first = end;
        }
        return groups;
    }
}
