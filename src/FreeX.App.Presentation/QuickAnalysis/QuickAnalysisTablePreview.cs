using FreeX.App.Presentation.TableUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>The default table insertion range and theme colors, without changing the sheet.</summary>
public sealed record QuickAnalysisTablePreview(GridRange Range, StructuredTableStyleBanding Banding)
{
    public static QuickAnalysisTablePreview Create(Sheet sheet, GridRange selection, WorkbookTheme theme) =>
        new(TableCreationPlanner.PlanSourceRange(sheet, selection), TableStyleGalleryPlanner.GetDefaultOption(theme).Banding);

    public CellColor Fill(uint row) => row == Range.Start.Row
        ? Banding.HeaderFill
        : Banding.RowFill(row - Range.Start.Row - 1, showRowStripes: true);
}
