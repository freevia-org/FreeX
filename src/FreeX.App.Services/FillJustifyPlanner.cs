using System.Globalization;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>Plans Excel's Fill &gt; Justify operation using the selected width and the first column's text.</summary>
public sealed record FillJustifyPlan(IWorkbookCommand? Command, bool ExtendsSelection, string? Error = null);

public static class FillJustifyPlanner
{
    public static FillJustifyPlan Create(Workbook workbook, Sheet sheet, GridRange range)
    {
        if (!range.Start.Sheet.Equals(sheet.Id) || !range.End.Sheet.Equals(sheet.Id))
            return new(null, false, "The selection must be on the active worksheet.");

        double width = 0;
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            if (!sheet.HiddenCols.Contains(col))
                width += ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth));
        }
        width -= 2; // The cell's text inset.
        if (width <= 0)
            return new(null, false, "The selected columns have no visible width.");

        var source = sheet.EnumerateCells()
            .Where(item => item.Address.Row >= range.Start.Row && item.Address.Row <= range.End.Row &&
                item.Address.Col >= range.Start.Col && item.Address.Col <= range.End.Col &&
                (item.Cell.HasFormula || item.Cell.Value is not BlankValue))
            .OrderBy(item => item.Address.Row).ThenBy(item => item.Address.Col).ToArray();
        if (source.Length == 0)
            return new(null, false);
        if (source.Any(item => item.Address.Col != range.Start.Col || item.Cell.HasFormula || item.Cell.Value is not TextValue))
            return new(null, false, "Fill Justify requires text in the first selected column and empty cells in the remaining columns.");
        if (source.Any(item => ((TextValue)item.Cell.Value).Value.Length > 255))
            return new(null, false, "Fill Justify supports up to 255 characters per source cell.");

        var fontSize = workbook.GetStyle(sheet.GetEffectiveStyleId(range.Start.Row, range.Start.Col)).FontSize;
        var text = string.Join(" ", source.Select(item => ((TextValue)item.Cell.Value).Value.Trim()).Where(value => value.Length > 0));
        var lines = Wrap(text, width, fontSize);
        if (lines.Count == 0)
            return new(null, false);
        if ((ulong)range.Start.Row + (ulong)lines.Count - 1 > CellAddress.MaxRow)
            return new(null, false, "Text would extend beyond the worksheet.");

        var endRow = Math.Max(range.End.Row, range.Start.Row + (uint)lines.Count - 1);
        var target = new GridRange(range.Start, new CellAddress(sheet.Id, endRow, range.End.Col));
        if (sheet.MergedRegions.Any(region => region.Overlaps(target)))
            return new(null, false, "Fill Justify cannot be used with merged cells.");
        if (endRow > range.End.Row && sheet.EnumerateCells().Any(item =>
            item.Address.Row > range.End.Row && item.Address.Row <= endRow &&
            item.Address.Col == range.Start.Col && (item.Cell.HasFormula || item.Cell.Value is not BlankValue)))
            return new(null, false, "Fill Justify would overwrite data below the selected range.");

        var edits = new List<(CellAddress Address, Cell NewCell)>();
        for (var index = 0; index < lines.Count; index++)
        {
            var address = new CellAddress(sheet.Id, range.Start.Row + (uint)index, range.Start.Col);
            edits.Add((address, Cell.FromValue(new TextValue(lines[index]))));
        }
        foreach (var item in source)
        {
            if (item.Address.Row >= range.Start.Row + (uint)lines.Count)
                edits.Add((item.Address, Cell.FromValue(BlankValue.Instance)));
        }
        return new(new EditCellsCommand(sheet.Id, edits), endRow > range.End.Row);
    }

    private static IReadOnlyList<string> Wrap(string text, double width, double fontSize)
    {
        var lines = new List<string>();
        var current = "";
        bool Fits(string value) => value.Length <= 255 && AutoFitSizingService.MeasureTextWidthPixels(value, fontSize) <= width;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (Fits(candidate))
            {
                current = candidate;
                continue;
            }
            if (current.Length > 0)
                lines.Add(current);
            current = "";
            // Split an overlong word on text-element boundaries so surrogate pairs remain intact.
            var elements = StringInfo.GetTextElementEnumerator(word);
            while (elements.MoveNext())
            {
                var element = elements.GetTextElement();
                if (current.Length > 0 && !Fits(current + element))
                {
                    lines.Add(current);
                    current = "";
                }
                current += element;
            }
        }
        if (current.Length > 0)
            lines.Add(current);
        return lines;
    }
}
