using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A contiguous group of note-table rows, retaining the original cell ownership.</summary>
public sealed record NoteTableRowSlice(Table Source, int FirstRow, int RowCount)
{
    public int SourceEnd { get; init; }
    public IReadOnlyList<NoteTableCellRange>? CellRanges { get; init; }
    public bool IsPartial { get; init; }

    public Table CreateTable(Func<NoteTableCellRange, IReadOnlyList<Paragraph>>? project = null)
    {
        var table = new Table
        {
            Formatting = Source.Formatting,
            TableStyleId = Source.TableStyleId,
            Borders = Source.Borders,
            PreferredWidthPt = Source.PreferredWidthPt,
            PreferredWidthPercent = Source.PreferredWidthPercent,
            Alignment = Source.Alignment,
            IndentFromLeftPt = Source.IndentFromLeftPt,
            RightToLeft = Source.RightToLeft,
            AutoFit = Source.AutoFit
        };
        table.ColumnWidthsPt.AddRange(Source.ColumnWidthsPt);
        if (!IsPartial || CellRanges is null || project is null)
            table.Rows.AddRange(Source.Rows.Skip(FirstRow).Take(RowCount));
        else
        {
            var rangeIndex = 0;
            foreach (var sourceRow in Source.Rows.Skip(FirstRow).Take(RowCount))
            {
                var row = new TableRow { GridBefore = sourceRow.GridBefore, GridAfter = sourceRow.GridAfter };
                foreach (var source in sourceRow.Cells)
                {
                    var cell = new TableCell
                    {
                        ShadingColorHex = source.ShadingColorHex, WidthPt = source.WidthPt, GridSpan = source.GridSpan,
                        VerticalMerge = source.VerticalMerge, VerticalAlignment = source.VerticalAlignment,
                        Margins = source.Margins, Borders = source.Borders, TextDirection = source.TextDirection,
                        WrapText = source.WrapText, FitText = source.FitText
                    };
                    cell.Paragraphs.AddRange(project(CellRanges[rangeIndex++]));
                    if (cell.Paragraphs.Count == 0) cell.Paragraphs.Add(new Paragraph());
                    row.Cells.Add(cell);
                }
                table.Rows.Add(row);
            }
        }
        return table;
    }
}

public readonly record struct NoteTableCellRange(int Start, int End)
{
    public string Text { get; init; } = string.Empty;
}
