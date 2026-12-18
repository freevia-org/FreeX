using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves chart ranges and worksheet-scoped names in the chart's workbook.</summary>
internal static class ChartWorkbookReferenceResolver
{
    internal static bool TryParseReferenceRange(
        string text, SheetId defaultSheet, Func<string, SheetId?> resolveSheet,
        IReadOnlyDictionary<string, GridRange>? names, Func<string, SheetId, GridRange?>? resolveScopedName,
        out GridRange range)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed[0] == ':' || trimmed[^1] == ':' ||
            WorkbookRangeTextCodec.SplitReferences(trimmed).Count != 1)
        {
            range = default;
            return false;
        }

        if (WorkbookRangeTextCodec.TryParse(defaultSheet, text, resolveSheet, out range))
            return true;

        var name = text.Trim();
        var scope = defaultSheet;
        if (WorkbookRangeTextCodec.TryResolveReferenceSheet(defaultSheet, name, resolveSheet, out var sheet, out var remainder))
        {
            scope = sheet;
            if (!string.IsNullOrWhiteSpace(remainder))
                name = remainder;
        }

        if (resolveScopedName?.Invoke(name, scope) is { } scoped)
        {
            range = scoped;
            return true;
        }

        if (names is not null && names.TryGetValue(name, out var named))
        {
            range = named;
            return true;
        }

        range = default;
        return false;
    }
}
