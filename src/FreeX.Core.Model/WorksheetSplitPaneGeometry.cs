namespace FreeX.Core.Model;

/// <summary>Split positions in twentieths of a point and the imported pane's scroll origin.</summary>
public sealed record WorksheetSplitPaneGeometry(
    double? ColumnTwips,
    double? RowTwips,
    string? TopLeftCell,
    string? ActivePane);
