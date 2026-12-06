namespace FreeW.Core.Model;

/// <summary>
/// An admitted, ordered speech snapshot. The capture planner owns exact text slices and their source
/// addresses; a segment's index is transported unchanged so that planner can resolve its own metadata.
/// The currency guard validates the captured source without recapturing a different caret or selection.
/// </summary>
public sealed class ReadAloudScope
{
    private readonly Func<bool> _isCurrent;

    public ReadAloudScope(IEnumerable<ReadAloudSegment> segments, Func<bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(isCurrent);
        Segments = Array.AsReadOnly(segments.ToArray());
        _isCurrent = isCurrent;
    }

    public IReadOnlyList<ReadAloudSegment> Segments { get; }

    /// <summary>Checks the admitted source witness; it does not resolve a new reading target.</summary>
    public bool IsCurrent => _isCurrent();
}
