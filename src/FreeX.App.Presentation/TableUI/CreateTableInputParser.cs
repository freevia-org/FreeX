using FreeX.Core.Model;

namespace FreeX.App.Presentation.TableUI;

public enum CreateTableInputParseIssue
{
    None,
    MissingRange,
    MinimumRows,
    InvalidRange
}

public sealed record CreateTableInputParseResult(
    GridRange Range,
    bool FirstRowHasHeaders,
    string TableStyleName);

public static class CreateTableInputParser
{
    public static bool TryParse(
        SheetId sheetId,
        string? rangeText,
        bool firstRowHasHeaders,
        string? tableStyleName,
        out CreateTableInputParseResult result,
        out CreateTableInputParseIssue issue)
    {
        result = default!;
        issue = CreateTableInputParseIssue.None;
        if (string.IsNullOrWhiteSpace(rangeText))
        {
            issue = CreateTableInputParseIssue.MissingRange;
            return false;
        }

        // The dialog pre-fills an absolute reference ($A$1:$D$5), and Excel also accepts a leading
        // '=' and a single cell, so parse with the shared reference codec rather than plain A1.
        var trimmedRangeText = rangeText.Trim().TrimStart('=').Trim();
        if (!WorkbookRangeTextCodec.TryParseOnCurrentSheet(sheetId, trimmedRangeText, out var range))
        {
            issue = CreateTableInputParseIssue.InvalidRange;
            return false;
        }

        if (range.End.Row <= range.Start.Row)
        {
            issue = CreateTableInputParseIssue.MinimumRows;
            return false;
        }

        result = new CreateTableInputParseResult(
            range,
            firstRowHasHeaders,
            tableStyleName?.Trim() ?? "");
        return true;
    }
}
