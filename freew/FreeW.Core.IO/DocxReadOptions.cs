namespace FreeW.Core.IO;

/// <summary>Explicit IO import profiles. Production defaults remain Legacy; preserving mode is a source-only foundation.</summary>
public enum HeaderFooterImportMode
{
    Legacy,
    StrictOrdered,
    SupportedOrderedOrPreserveSource,
}

internal sealed record DocxReadOptions(HeaderFooterImportMode HeaderFooterMode)
{
    internal IReadOnlyDictionary<string, SnapshotStoryProfile>? SnapshotStories { get; init; }
    internal SnapshotStoryProfile? SnapshotStory(string partPath) =>
        SnapshotStories?.GetValueOrDefault("/" + partPath.TrimStart('/'));
    internal DocxReadOptions(bool PreserveOrderedHeaderFooterStories = false)
        : this(PreserveOrderedHeaderFooterStories ? HeaderFooterImportMode.StrictOrdered : HeaderFooterImportMode.Legacy) { }
    internal bool PreserveOrderedHeaderFooterStories => HeaderFooterMode != HeaderFooterImportMode.Legacy;
    internal static DocxReadOptions Legacy { get; } = new();
}

internal sealed class OrderedHeaderFooterUnsupportedException : NotSupportedException
{
    internal string PartPath { get; }
    internal string XmlPath { get; }
    internal string Reason { get; }

    internal OrderedHeaderFooterUnsupportedException(string partPath, string xmlPath, string reason)
        : base($"Ordered header/footer import does not support {reason} at {partPath}:{xmlPath}.")
    {
        PartPath = partPath; XmlPath = xmlPath; Reason = reason;
    }
}
