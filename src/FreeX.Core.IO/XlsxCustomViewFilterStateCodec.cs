using System.Text.Json;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Encodes FreeX's runtime filter ownership inside its custom-view extension.</summary>
internal static class XlsxCustomViewFilterStateCodec
{
    internal static string Write(WorksheetCustomViewFilterState state) => JsonSerializer.Serialize(state);

    internal static WorksheetCustomViewFilterState? Read(string json)
    {
        try
        {
            var state = JsonSerializer.Deserialize<WorksheetCustomViewFilterState>(json);
            if (state?.ActiveValueFilterColumns is null || state.ValueFilterHiddenRows is null ||
                state.ColumnFilterOwnedRows is null)
                return null;

            return new WorksheetCustomViewFilterState(
                state.ActiveValueFilterColumns
                    .Where(pair => NativeJsonValueSanitizer.IsValidColumnIndex(pair.Key) && pair.Value is not null)
                    .ToDictionary(pair => pair.Key, pair => pair.Value),
                state.ValueFilterHiddenRows.Where(NativeJsonValueSanitizer.IsValidRowIndex).Distinct().Order().ToArray(),
                state.ColumnFilterOwnedRows
                    .Where(pair => NativeJsonValueSanitizer.IsValidColumnIndex(pair.Key) && pair.Value is not null)
                    .ToDictionary(pair => pair.Key, IReadOnlyList<uint> (pair) =>
                        pair.Value.Where(NativeJsonValueSanitizer.IsValidRowIndex).Distinct().Order().ToArray()));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
