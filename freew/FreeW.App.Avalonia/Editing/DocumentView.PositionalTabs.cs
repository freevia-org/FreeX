using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using System.Collections.Generic;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static PositionalTabPlacement? PositionalPlacement(PositionalTab? tab, double pen, double width,
        double marginWidth, ParagraphFormatting formatting) => tab is null ? null :
        PositionalTabLayoutPlanner.Build(tab, pen, width, marginWidth,
            formatting.IndentLeftPt * PxPerPoint, formatting.IndentRightPt * PxPerPoint);

    private static ParagraphTabStopPlacementPlan BuildTabPlacement(PositionalTab? tab, double pen,
        double width, double marginWidth, ParagraphFormatting formatting, double defaultStop, double? decimalOffset)
    {
        if (PositionalPlacement(tab, pen, width, marginWidth, formatting) is { } positional)
        {
            var alignment = tab!.Alignment switch
            {
                PositionalTabAlignment.Center => TabStopAlignment.Center,
                PositionalTabAlignment.Right => TabStopAlignment.Right,
                _ => TabStopAlignment.Left,
            };
            return new(positional.AnchorDip, positional.SegmentStartDip, positional.AdvanceDip,
                alignment, positional.Leader, true);
        }

        return ParagraphTabStopLayoutPlanner.BuildPlacementPlan(pen, width, formatting.TabStops,
            defaultStop, PxPerPoint, decimalOffset);
    }

    private static ParagraphTabStopPlacementPlan ConstrainTabPlacement(ParagraphTabStopPlacementPlan plan,
        PositionalTab? tab, double pen, double width, double lineEnd) =>
        tab is null ? ParagraphTabStopLayoutPlanner.ConstrainToLine(plan, pen, width, lineEnd) : plan;

    private static bool HasMarginRightPositionalTab(IReadOnlyList<Cell> cells, int start, int end)
    {
        for (var index = start; index <= end; index++)
            if (cells[index].Ch == '\t' && cells[index].SourceRun?.PositionalTab is
                { Alignment: PositionalTabAlignment.Right, RelativeTo: PositionalTabRelativeTo.Margin })
                return true;
        return false;
    }
}
