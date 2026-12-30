using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel anchors a shape or picture turned 45 to 135 degrees by its rectangle turned a quarter
/// (<see cref="DrawingQuarterTurn"/>), and a row or column edit moves and sizes it by that box's
/// cells. Checked in Excel over COM on a 150 x 45 point rectangle at 90 degrees, whose box spans
/// D8:E18 while the rectangle itself spans C11:F13: inserting rows 9-10 makes it 179 wide, a taller
/// or hidden row 9 widens or narrows it, a wider column F leaves it alone while a wider column D
/// makes it taller, deleting rows 11-13 narrows it, and deleting rows 8-18 or columns D:E deletes it.
/// Around such an edit each turned object is put in its box form, which the edit moves and sizes as
/// any other, and exactly those objects are turned back after: one the edit left alone gets its
/// own position back unchanged.
/// <para>
/// An object whose box would start above row 1 or left of column A is left as it is: its box
/// cannot be placed there, so the two turns would not cancel. Excel never has one (it shrinks such
/// a shape until its box starts at row 1), so there is no Excel behaviour to follow for it.
/// </para>
/// </summary>
internal sealed class QuarterTurnedDrawingBoxes
{
    private readonly record struct Placement(CellAddress Anchor, double OffsetX, double OffsetY, double Width, double Height);

    // Own is null for an object that is not on its sheet when the turn is made (an undo brings it
    // back in its box form).
    private sealed record Turned(Sheet Sheet, object Item, Placement? Own, Placement? Box);

    private readonly List<Turned> _turned;

    private QuarterTurnedDrawingBoxes(List<Turned> turned) => _turned = turned;

    public bool IsEmpty => _turned.Count == 0;

    /// <summary>Whether a command inserts, deletes, sizes or hides rows or columns.</summary>
    public static bool IsRowColumnEdit(IWorkbookCommand command) => command switch
    {
        IRowColumnLayoutCommand or InsertRowsCommand or DeleteRowsCommand or InsertColumnsCommand or
            DeleteColumnsCommand or InsertCellsCommand or DeleteCellsCommand => true,
        CompositeWorkbookCommand composite => composite.Commands.Any(IsRowColumnEdit),
        _ => false,
    };

    /// <summary>Puts every quarter-turned shape and picture that can be in its box form.</summary>
    public static QuarterTurnedDrawingBoxes TurnIntoBoxes(Workbook workbook)
    {
        var turned = new List<Turned>();
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var shape in sheet.DrawingShapes)
            {
                if (DrawingQuarterTurn.Applies(shape.RotationDegrees))
                    TryTurn(sheet, shape, turned);
            }

            foreach (var picture in sheet.Pictures)
            {
                if (DrawingQuarterTurn.Applies(picture.RotationDegrees))
                    TryTurn(sheet, picture, turned);
            }
        }

        return new QuarterTurnedDrawingBoxes(turned);
    }

    /// <summary>
    /// For an undo: puts the same objects in their box form again (those the edit deleted are not
    /// on the sheet, and come back in that form).
    /// </summary>
    public QuarterTurnedDrawingBoxes TurnIntoBoxesAgain()
    {
        var turned = new List<Turned>();
        foreach (var entry in _turned)
        {
            if (IsOnSheet(entry))
                TryTurn(entry.Sheet, entry.Item, turned, force: true);
            else
                turned.Add(entry with { Own = null, Box = null });
        }

        return new QuarterTurnedDrawingBoxes(turned);
    }

    /// <summary>Turns the objects back: one whose box is as it was gets its own placement back exactly.</summary>
    public void TurnBack()
    {
        foreach (var entry in _turned)
        {
            if (!IsOnSheet(entry))
                continue;

            var current = Read(entry.Item);
            if (entry.Own is { } own && entry.Box == current)
            {
                Write(entry.Item, own);
                continue;
            }

            Write(entry.Item, TurnPlacement(entry.Sheet, entry.Item, current));
        }
    }

    private static void TryTurn(Sheet sheet, object item, List<Turned> turned, bool force = false)
    {
        var own = Read(item);
        if (own.Width <= 0 || own.Height <= 0)
            return;
        if (!force && DrawingQuarterTurn.IsClamped(sheet, own.Anchor, own.OffsetX, own.OffsetY, own.Width, own.Height, IsAbsolute(item)))
            return;

        var box = TurnPlacement(sheet, item, own);
        Write(item, box);
        turned.Add(new Turned(sheet, item, own, box));
    }

    private static Placement TurnPlacement(Sheet sheet, object item, Placement placement)
    {
        if (IsAbsolute(item))
        {
            var (x, y, w, h) = DrawingQuarterTurn.TurnAbsolute(placement.OffsetX, placement.OffsetY, placement.Width, placement.Height);
            return placement with { OffsetX = x, OffsetY = y, Width = w, Height = h };
        }

        var (anchor, offsetX, offsetY, width, height) = DrawingQuarterTurn.Turn(
            sheet, placement.Anchor, placement.OffsetX, placement.OffsetY, placement.Width, placement.Height);
        return new Placement(anchor, offsetX, offsetY, width, height);
    }

    private static bool IsOnSheet(Turned entry) => entry.Item switch
    {
        DrawingShapeModel shape => entry.Sheet.DrawingShapes.Contains(shape),
        PictureModel picture => entry.Sheet.Pictures.Contains(picture),
        _ => false,
    };

    private static bool IsAbsolute(object item) => item switch
    {
        DrawingShapeModel shape => shape.DrawingAnchorKind == ChartDrawingAnchorKind.Absolute,
        PictureModel picture => picture.DrawingAnchorKind == ChartDrawingAnchorKind.Absolute,
        _ => false,
    };

    private static Placement Read(object item) => item switch
    {
        DrawingShapeModel s => new Placement(s.Anchor, s.AnchorOffsetX, s.AnchorOffsetY, s.Width, s.Height),
        PictureModel p => new Placement(p.Anchor, p.AnchorOffsetX, p.AnchorOffsetY, p.Width, p.Height),
        _ => throw new ArgumentOutOfRangeException(nameof(item)),
    };

    private static void Write(object item, Placement placement)
    {
        switch (item)
        {
            case DrawingShapeModel s:
                (s.Anchor, s.AnchorOffsetX, s.AnchorOffsetY, s.Width, s.Height) =
                    (placement.Anchor, placement.OffsetX, placement.OffsetY, placement.Width, placement.Height);
                break;
            case PictureModel p:
                (p.Anchor, p.AnchorOffsetX, p.AnchorOffsetY, p.Width, p.Height) =
                    (placement.Anchor, placement.OffsetX, placement.OffsetY, placement.Width, placement.Height);
                break;
        }
    }
}
