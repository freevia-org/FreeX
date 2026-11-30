namespace FreeW.Core.IO;

/// <summary>
/// Internal migration route only. Public production readers always use legacy mode until every
/// ordered-story consumer has migrated; this is not a UI setting or ambient process switch.
/// </summary>
public enum HeaderFooterImportMode
{
    Legacy,
    StrictOrdered,
    SupportedOrderedOrPreserveSource,
}

internal sealed record DocxReadOptions(HeaderFooterImportMode HeaderFooterMode)
{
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
