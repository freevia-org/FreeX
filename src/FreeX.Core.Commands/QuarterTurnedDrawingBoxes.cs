using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel anchors a shape or picture turned 45 to 135 degrees by its rectangle turned a quarter
/// (<see cref="DrawingQuarterTurn"/>), and a row or column edit moves and sizes it by that box's
/// cells. Checked in Excel over COM on a 150 x 45 point rectangle at 90 degrees, whose box spans
/// D8:E18 while the rectangle itself spans C11:F13: inserting rows 9-10 makes it 179 wide, a taller
/// or hidden row 9 widens or narrows it, a wider column F leaves it alone while a wider column D
/// makes it taller, deleting rows 11-13 narrows it, and deleting rows 8-18 or columns D:E deletes it.
/// Around such an edit every turned object is put in its box form, which the edit moves and sizes as
/// any other, and turned back after.
/// </summary>
internal static class QuarterTurnedDrawingBoxes
{
    /// <summary>Turns every quarter-turned shape and picture into its box, or a box back into its object.</summary>
    public static void Turn(Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var shape in sheet.DrawingShapes)
            {
                if (!DrawingQuarterTurn.Applies(shape.RotationDegrees) || shape.Width <= 0 || shape.Height <= 0)
                    continue;
                if (shape.DrawingAnchorKind == ChartDrawingAnchorKind.Absolute)
                {
                    (shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height) =
                        DrawingQuarterTurn.TurnAbsolute(shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height);
                }
                else
                {
                    (shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height) =
                        DrawingQuarterTurn.Turn(sheet, shape.Anchor, shape.AnchorOffsetX, shape.AnchorOffsetY, shape.Width, shape.Height);
                }
            }

            foreach (var picture in sheet.Pictures)
            {
                if (!DrawingQuarterTurn.Applies(picture.RotationDegrees) || picture.Width <= 0 || picture.Height <= 0)
                    continue;
                if (picture.DrawingAnchorKind == ChartDrawingAnchorKind.Absolute)
                {
                    (picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height) =
                        DrawingQuarterTurn.TurnAbsolute(picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height);
                }
                else
                {
                    (picture.Anchor, picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height) =
                        DrawingQuarterTurn.Turn(sheet, picture.Anchor, picture.AnchorOffsetX, picture.AnchorOffsetY, picture.Width, picture.Height);
                }
            }
        }
    }

    public static bool Applies(Workbook workbook) =>
        workbook.Sheets.Any(sheet =>
            sheet.DrawingShapes.Any(shape => DrawingQuarterTurn.Applies(shape.RotationDegrees)) ||
            sheet.Pictures.Any(picture => DrawingQuarterTurn.Applies(picture.RotationDegrees)));

    /// <summary>Whether a command inserts, deletes, sizes or hides rows or columns.</summary>
    public static bool IsRowColumnEdit(IWorkbookCommand command) => command switch
    {
        IRowColumnLayoutCommand or InsertRowsCommand or DeleteRowsCommand or InsertColumnsCommand or
            DeleteColumnsCommand or InsertCellsCommand or DeleteCellsCommand => true,
        CompositeWorkbookCommand composite => composite.Commands.Any(IsRowColumnEdit),
        _ => false,
    };
}
