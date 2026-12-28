using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A contiguous group of note-table rows, retaining the original cell ownership.</summary>
public sealed record NoteTableRowSlice(Table Source, int FirstRow, int RowCount)
{
    public int SourceEnd { get; init; }

    public Table CreateTable()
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
        table.Rows.AddRange(Source.Rows.Skip(FirstRow).Take(RowCount));
        return table;
    }
}
