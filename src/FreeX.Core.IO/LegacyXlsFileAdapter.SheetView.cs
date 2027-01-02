using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // PLV: Excel 2007 and later keep the page layout view, its zoom and its rulers in this record,
    // right after WINDOW2.
    private const short PageLayoutViewSid = 0x088B;
    private const int PageLayoutViewFlag = 0x01;
    private const int RulersVisibleFlag = 0x02;

    private static UnknownRecord? FindPageLayoutView(HSSFSheet sheet) =>
        sheet.Sheet.Records.OfType<UnknownRecord>().FirstOrDefault(record => record.Sid == PageLayoutViewSid);

    // The record is an FrtHeader (rt, grbitFrt, 8 reserved bytes), the page layout zoom, then flags.
    private static (int Zoom, int Flags)? ReadPageLayoutView(HSSFSheet sheet)
    {
        if (FindPageLayoutView(sheet) is not { } record)
            return null;
        var data = record.Serialize().AsSpan(4);
        return data.Length < 16 ? null : (BitConverter.ToUInt16(data[12..]), BitConverter.ToUInt16(data[14..]));
    }

    private static void LoadPageLayoutView(HSSFSheet source, Sheet sheet)
    {
        if (ReadPageLayoutView(source) is not var (zoom, flags))
            return;

        sheet.ShowRulers = (flags & RulersVisibleFlag) != 0;
        if ((flags & PageLayoutViewFlag) == 0)
            return;

        sheet.ViewMode = WorksheetViewMode.PageLayout;
        if (zoom is >= 10 and <= 400)
            sheet.ZoomPercent = zoom;
        else if (GetValidScaleZoom(source) is { } scaleZoom)
            sheet.ZoomPercent = scaleZoom;
    }

    private sealed partial class BiffWorkbookWriter
    {
        // The .xls writer kept the view of the sheet it started from, so zoom, panes, gridlines and
        // the view mode set in FreeX, or read from an .xlsx file, were lost. Each part of the view
        // is written as Excel writes it when the model differs from what the sheet already holds,
        // so a view nobody changed keeps its records as they were.
        private void WriteSheetView(Sheet model, HSSFSheet target)
        {
            var current = new Workbook("view").AddSheet("view");
            LoadPaneState(target, current);
            LoadSheetView(target, current, _hssf.GetCustomPalette());
            LoadPageLayoutView(target, current);
            var window = target.Sheet.WindowTwo;

            if (current.ShowGridlines != model.ShowGridlines)
                window.DisplayGridlines = model.ShowGridlines;
            if (current.ShowHeadings != model.ShowHeadings)
                window.DisplayRowColHeadings = model.ShowHeadings;
            if (current.ShowFormulas != model.ShowFormulas)
                window.DisplayFormulas = model.ShowFormulas;
            if (current.ShowZeros != model.ShowZeros)
                window.DisplayZeros = model.ShowZeros;
            if (current.IsRightToLeft != model.IsRightToLeft)
                window.Arabic = model.IsRightToLeft;

            var zoom = model.ZoomPercent is >= 10 and <= 400 ? model.ZoomPercent : 100;
            if (current.ViewMode != model.ViewMode || current.ZoomPercent != zoom || current.ShowRulers != model.ShowRulers)
                WriteViewMode(model, target, zoom);

            var panesChanged = current.FrozenRows != model.FrozenRows || current.FrozenCols != model.FrozenCols ||
                               current.SplitRow != model.SplitRow || current.SplitColumn != model.SplitColumn ||
                               model.UnalignedSplitPane is not null;
            if (panesChanged)
            {
                if (model.FrozenRows > BiffMaxRows - 1 || model.FrozenCols > BiffMaxColumns - 1)
                {
                    Warnings.Add($"[{model.Name}]: The frozen panes go past the last row or column of the Excel 97-2003 format, so they were not saved.");
                }

                WritePanes(model, target);
                KeepOneSelection(target);
            }

            // WINDOW2 keeps the first cell of the window, or of its upper left pane when it is
            // split, as the sheetView's topLeftCell does in .xlsx.
            if (model.FrozenRows == 0 && model.FrozenCols == 0)
            {
                if (current.ViewTopRow != model.ViewTopRow && (model.ViewTopRow ?? 1) <= BiffMaxRows)
                    target.TopRow = (short)((model.ViewTopRow ?? 1) - 1);
                if (current.ViewLeftCol != model.ViewLeftCol && (model.ViewLeftCol ?? 1) <= BiffMaxColumns)
                    target.LeftCol = (short)((model.ViewLeftCol ?? 1) - 1);
            }

            // New panes reset the selection, so the active cell is written again after them.
            if ((panesChanged || current.ActiveRow != model.ActiveRow || current.ActiveCol != model.ActiveCol) &&
                (model.ActiveRow ?? 1) <= BiffMaxRows && (model.ActiveCol ?? 1) <= BiffMaxColumns)
            {
                target.SetActiveCell((int)(model.ActiveRow ?? 1) - 1, (int)(model.ActiveCol ?? 1) - 1);
            }
        }

        // Excel keeps the zoom of the view the sheet is in as SCL, the page break preview zoom in
        // WINDOW2, and the page layout view, its zoom and rulers in PLV.
        private static void WriteViewMode(Sheet model, HSSFSheet target, int zoom)
        {
            var window = target.Sheet.WindowTwo;
            var records = target.Sheet.Records;
            window.SavedInPageBreakPreview = model.ViewMode == WorksheetViewMode.PageBreakPreview;
            if (model.ViewMode == WorksheetViewMode.PageBreakPreview)
                window.PageBreakZoom = (short)zoom;
            else if (model.ViewMode == WorksheetViewMode.Normal)
                window.NormalZoom = (short)zoom;

            if (records.OfType<SCLRecord>().FirstOrDefault() is { } scale)
                records.Remove(scale);
            if (zoom != 100)
                target.SetZoom(zoom);

            var pageLayout = model.ViewMode == WorksheetViewMode.PageLayout;
            var data = new byte[16];
            BitConverter.TryWriteBytes(data.AsSpan(0, 2), PageLayoutViewSid);
            BitConverter.TryWriteBytes(data.AsSpan(12, 2), (ushort)(pageLayout ? zoom : 0));
            BitConverter.TryWriteBytes(data.AsSpan(14, 2),
                (ushort)((pageLayout ? PageLayoutViewFlag : 0) | (model.ShowRulers ? RulersVisibleFlag : 0)));
            var plv = new UnknownRecord(PageLayoutViewSid, data);
            if (FindPageLayoutView(target) is { } existing)
            {
                records[records.IndexOf(existing)] = plv;
            }
            else
            {
                records.Insert(records.IndexOf(window) + 1, plv);
            }
        }

        private static void WritePanes(Sheet model, HSSFSheet target)
        {
            // Removes any pane, frozen or split.
            target.CreateFreezePane(0, 0, 0, 0);

            if (model.FrozenRows > 0 || model.FrozenCols > 0)
            {
                // A freeze past the grid can't be written: clamped, its row count no longer fits
                // the PANE record (65,535 rows read back as none), so the sheet is left unfrozen.
                if (model.FrozenRows <= BiffMaxRows - 1 && model.FrozenCols <= BiffMaxColumns - 1)
                {
                    var rows = (int)model.FrozenRows;
                    var cols = (int)model.FrozenCols;
                    target.CreateFreezePane(cols, rows, cols, rows);
                }

                return;
            }

            // A split is kept in twips from the top left of the sheet window. One read from an
            // .xlsx file keeps the position Excel wrote; one made in FreeX is placed at the
            // boundary of its row and column, as FreeX writes it to .xlsx.
            var geometry = model.UnalignedSplitPane;
            var x = geometry?.ColumnTwips ??
                    (model.SplitColumn is { } splitColumn ? Twips(XlsxWorksheetViewWriter.SplitColumnToTwips(model, splitColumn)) : 0);
            var y = geometry?.RowTwips ??
                    (model.SplitRow is { } splitRow ? Twips(XlsxWorksheetViewWriter.SplitRowToTwips(model, splitRow)) : 0);
            if (x <= 0 && y <= 0)
                return;

            var topLeft = geometry?.TopLeftCell is { } cell && TryParseCellReference(cell, out var topRow, out var leftCol)
                ? (Row: topRow, Col: leftCol)
                : (Row: (int)(model.SplitRow ?? 1) - 1, Col: (int)(model.SplitColumn ?? 1) - 1);
            target.CreateSplitPane(
                (int)Math.Min(x, ushort.MaxValue), (int)Math.Min(y, ushort.MaxValue),
                Math.Clamp(topLeft.Col, 0, BiffMaxColumns - 1), Math.Clamp(topLeft.Row, 0, BiffMaxRows - 1),
                PanePosition.UpperLeft);
        }

        // Removing a pane leaves its selections behind, and Excel takes the active cell from the
        // selection of the active pane. One selection is kept, for the active pane.
        private static void KeepOneSelection(HSSFSheet target)
        {
            var records = target.Sheet.Records;
            var keep = target.Sheet.Selection;
            foreach (var extra in records.OfType<SelectionRecord>().Where(record => record != keep).ToList())
                records.Remove(extra);
            if (keep is not null)
                keep.Pane = (byte)(records.OfType<PaneRecord>().FirstOrDefault()?.ActivePane ?? 3);
        }

        private static double Twips(string value) =>
            double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var twips)
                ? twips
                : 0;

        private static bool TryParseCellReference(string reference, out int row, out int col)
        {
            row = col = 0;
            try
            {
                var parsed = new NPOI.SS.Util.CellReference(reference);
                row = parsed.Row;
                col = parsed.Col;
                return row >= 0 && col >= 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
