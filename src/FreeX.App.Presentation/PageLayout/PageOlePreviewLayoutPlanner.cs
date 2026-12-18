using FreeX.App.Presentation.Drawing;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Projects imported OLE presentation images through the worksheet picture pagination rules.</summary>
public static class PageOlePreviewLayoutPlanner
{
    public static IReadOnlyList<PagePictureBlock> Build(Sheet sheet, IReadOnlyList<uint> rows,
        IReadOnlyList<uint> columns, double gridLeft, double gridTop, PrintGridMeasurement measurement,
        double scaleRatio, IReadOnlyList<uint> bodyRows, IReadOnlyList<uint> bodyColumns)
    {
        var pictures = new List<PictureModel>();
        var previews = new Dictionary<Guid, OleObjectPreviewPlan>();
        foreach (var item in sheet.OleObjects)
        {
            if (!item.IsVisible || !item.PrintObject ||
                !OleObjectPreviewPlanner.TryCreateAnchorRange(item, out var anchor) || anchor is null)
                continue;
            var from = anchor.From;
            var to = anchor.To;
            if (from.Column >= 16384 || to.Column >= 16384 || from.Row >= 1048576 || to.Row >= 1048576)
                continue;
            double width = (to.ColumnOffsetEmu - (double)from.ColumnOffsetEmu) / 9525;
            double height = (to.RowOffsetEmu - (double)from.RowOffsetEmu) / 9525;
            for (uint col = from.Column + 1; col <= to.Column; col++)
                if (!sheet.IsColEffectivelyHidden(col))
                    width += ColumnWidthPixelMapper.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth));
            for (uint row = from.Row + 1; row <= to.Row; row++)
                if (!sheet.IsRowEffectivelyHidden(row))
                    height += sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight);
            if (width <= 0 || height <= 0)
                continue;
            var picture = new PictureModel
            {
                Anchor = new CellAddress(sheet.Id, from.Row + 1, from.Column + 1),
                AnchorOffsetX = from.ColumnOffsetEmu / 9525d,
                AnchorOffsetY = from.RowOffsetEmu / 9525d,
                Width = width, Height = height, Kind = PictureKind.Image,
                ImageBytes = [0], ContentType = "application/x-ole-preview"
            };
            pictures.Add(picture);
            previews.Add(picture.Id, OleObjectPreviewPlanner.GetPlan(item));
        }
        return PagePictureLayoutPlanner.Build(pictures, rows, columns, gridLeft, gridTop, measurement,
                scaleRatio, sheet.IsRightToLeft, sheet, bodyRows, bodyColumns)
            .Select(block => block with { OlePreview = previews[block.Id] }).ToArray();
    }
}
