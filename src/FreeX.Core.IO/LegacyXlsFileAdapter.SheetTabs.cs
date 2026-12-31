using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // SHEETEXT (0x0862) as Excel 2007 and later write it: the future record header, its size
    // (40), the tab color as a palette index (with "evaluate conditional formats" set), then the
    // exact color: type 2 (RGB), the red, green, blue and alpha bytes, and no tint.
    private const int SheetExtSize = 40;
    private const int SheetExtColorTypeOffset = 24;
    private const int SheetExtRgbColorType = 2;
    private const int SheetExtAutomaticColor = 0x7F;

    // The tab color Excel saved in full, where the palette index is only the nearest of 56.
    private static CellColor? ReadExactTabColor(HSSFSheet sheet)
    {
        if (sheet.Sheet.Records.OfType<SheetExtRecord>().FirstOrDefault() is not { } record)
            return null;

        var data = record.Serialize().AsSpan(4);
        if (data.Length < SheetExtColorTypeOffset + 8 ||
            BitConverter.ToInt32(data[SheetExtColorTypeOffset..]) != SheetExtRgbColorType)
        {
            return null;
        }

        return new CellColor(data[SheetExtColorTypeOffset + 4], data[SheetExtColorTypeOffset + 5], data[SheetExtColorTypeOffset + 6]);
    }

    private sealed partial class BiffWorkbookWriter
    {
        // The sheet's tab color, where it differs from the file's: Excel 97-2003 shows the nearest
        // of the palette's 56 colors and Excel 2007 and later the exact one.
        private void WriteTabColor(Sheet sheet, HSSFSheet target)
        {
            var current = new Sheet(sheet.Id, sheet.Name);
            LoadTabColor(target, current, _hssf.GetCustomPalette());
            if (current.TabColor == sheet.TabColor)
                return;

            var records = target.Sheet.Records;
            var existing = records.FindIndex(record => record is SheetExtRecord);
            if (existing >= 0)
                records.RemoveAt(existing);

            if (sheet.TabColor is not { } color)
                return;

            var nearest = _hssf.GetCustomPalette().FindSimilarColor(color.R, color.G, color.B);
            var index = nearest?.Indexed is short indexed and >= 8 and < 64 ? indexed : (short)SheetExtAutomaticColor;
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(SheetExtRecord.sid));
            data.AddRange(new byte[10]);
            data.AddRange(BitConverter.GetBytes(SheetExtSize));
            data.AddRange(BitConverter.GetBytes(index & 0x7F));
            data.AddRange(BitConverter.GetBytes((index & 0x7F) | 0x80));
            data.AddRange(BitConverter.GetBytes(SheetExtRgbColorType));
            data.AddRange([color.R, color.G, color.B, 0xFF]);
            data.AddRange(new byte[8]);
            var bytes = new List<byte>(data.Count + 4);
            bytes.AddRange(BitConverter.GetBytes(SheetExtRecord.sid));
            bytes.AddRange(BitConverter.GetBytes((ushort)data.Count));
            bytes.AddRange(data);
            var stream = new RecordInputStream(new MemoryStream(bytes.ToArray()));
            stream.NextRecord();
            var record = new SheetExtRecord(stream);

            var position = existing >= 0 ? existing : records.FindIndex(item => item is EOFRecord);
            records.Insert(position < 0 ? records.Count : position, record);
        }

        // Sheet tabs shown, the tab bar's share of the window and the first tab scrolled into view.
        private void WriteWorkbookWindow()
        {
            var window = _hssf.Workbook.WindowOne;
            if (_workbook.ShowSheetTabs is { } showTabs && window.DisplayTabs != showTabs)
                window.DisplayTabs = showTabs;
            if (_workbook.SheetTabRatio is { } ratio && window.TabWidthRatio != ratio)
                window.TabWidthRatio = (short)Math.Clamp(ratio, 0, 1000);
            if (_workbook.FirstVisibleSheetIndex is { } first && first >= 0 && first < _hssf.NumberOfSheets)
                _hssf.FirstVisibleTab = first;
        }
    }
}
