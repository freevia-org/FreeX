using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.POIFS.FileSystem;

namespace FreeX.Core.IO;

// Charts of a workbook that did not come from an .xls are written as embedded charts. NPOI writes
// no charts, so each is first drawn as a rectangle at the chart's place: NPOI then writes its shape
// and OBJ record and keeps the drawing's ids and counts right. After NPOI has written the file,
// each such rectangle becomes a chart (its shape type and OBJ object type) and its chart substream
// (LegacyXlsChartWriter) is put after its OBJ record, as Excel writes an embedded chart.
public sealed partial class LegacyXlsFileAdapter
{
    internal sealed record PendingChart(int SheetIndex, HSSFSimpleShape Placeholder, List<(ushort Sid, byte[] Data)> Records);

    // A chart sheet the file does not have as one yet (one from an .xlsx, or a copy made in FreeX):
    // NPOI writes it as an empty worksheet, whose substream its chart's substream then replaces.
    internal sealed record PendingChartSheet(int SheetIndex, List<(ushort Sid, byte[] Data)> Records);

    private sealed partial class BiffWorkbookWriter
    {
        public List<PendingChart> PendingCharts { get; } = [];

        public List<PendingChartSheet> PendingChartSheets { get; } = [];

        /// <summary>Chart sheets whose chart could not be written; named by the save of an .xls.</summary>
        public List<string> ChartSheetsNotWritten { get; } = [];

        private void WriteCharts(Sheet modelSheet, HSSFSheet target)
        {
            if (modelSheet.IsChartsheet)
            {
                WriteChartSheet(modelSheet, target);
                return;
            }

            if (_source is not null || modelSheet.Charts.Count == 0)
                return;
            var sheetIndex = _hssf.GetSheetIndex(target);
            HSSFPatriarch? drawing = null;
            foreach (var chart in modelSheet.Charts)
            {
                if (!XlsxChartXmlWriter.IsSupportedXlsxChart(chart))
                    continue;
                System.Xml.Linq.XDocument xml;
                try
                {
                    xml = XlsxChartXmlWriter.ToChartXml(chart, _workbook, modelSheet);
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
                {
                    // Not written: the save warning names it with the other charts left out.
                    continue;
                }

                if (LegacyXlsChartWriter.TryBuild(xml, _hssf, sheetIndex, chart.Width, chart.Height, ToBiffFormula) is not { } records)
                    continue;
                drawing ??= target.DrawingPatriarch as HSSFPatriarch ?? (HSSFPatriarch)target.CreateDrawingPatriarch();
                var placeholder = drawing.CreateSimpleShape(ToClientAnchor(modelSheet, chart));
                placeholder.ShapeType = HSSFSimpleShape.OBJECT_TYPE_RECTANGLE;
                placeholder.IsNoFill = true;
                PendingCharts.Add(new PendingChart(sheetIndex, placeholder, records));
            }
        }

        // The chart of a chart sheet written as a worksheet (see PendingChartSheet). A chart sheet
        // read from an .xls is written back as the file has it and never comes here.
        private void WriteChartSheet(Sheet modelSheet, HSSFSheet target)
        {
            if (modelSheet.ChartsheetChart is not { } chart)
                return;
            if (!XlsxChartXmlWriter.IsSupportedXlsxChart(chart))
            {
                ChartSheetsNotWritten.Add(modelSheet.Name);
                return;
            }
            System.Xml.Linq.XDocument xml;
            try
            {
                xml = XlsxChartXmlWriter.ToChartXml(chart, _workbook, modelSheet);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
            {
                // Not written: the sheet stays an empty worksheet, and the save names it.
                ChartSheetsNotWritten.Add(modelSheet.Name);
                return;
            }

            var sheetIndex = _hssf.GetSheetIndex(target);
            if (LegacyXlsChartWriter.TryBuild(xml, _hssf, sheetIndex, chart.Width, chart.Height, ToBiffFormula) is { } records)
            {
                // A chart sheet's substream ends with the sheet's window (WINDOW2) before its EOF,
                // as Excel writes it; readers such as NPOI refuse a sheet without one.
                records.Insert(records.Count - 1, (WindowTwoSid, new byte[18]));
                PendingChartSheets.Add(new PendingChartSheet(sheetIndex, records));
            }
            else
                ChartSheetsNotWritten.Add(modelSheet.Name);
        }

        /// <summary>Drops the charts again, for a file NPOI encrypts: the substreams are put in after it writes.</summary>
        public void RemovePendingCharts()
        {
            PendingChartSheets.Clear();
            foreach (var chart in PendingCharts)
                ((HSSFPatriarch)chart.Placeholder.Patriarch).RemoveShape(chart.Placeholder);
            PendingCharts.Clear();
        }

        private static HSSFClientAnchor ToClientAnchor(Sheet sheet, ChartModel chart)
        {
            var (fromColumn, fromColumnOffset) = Locate(chart.Left, 256, column => ColumnPixels(sheet, column));
            var (toColumn, toColumnOffset) = Locate(chart.Left + chart.Width, 256, column => ColumnPixels(sheet, column));
            var (fromRow, fromRowOffset) = Locate(chart.Top, 65536, row => RowPixels(sheet, row));
            var (toRow, toRowOffset) = Locate(chart.Top + chart.Height, 65536, row => RowPixels(sheet, row));
            return new HSSFClientAnchor(
                ToOffset(fromColumnOffset, ColumnPixels(sheet, fromColumn + 1), 1023),
                ToOffset(fromRowOffset, RowPixels(sheet, fromRow + 1), 255),
                ToOffset(toColumnOffset, ColumnPixels(sheet, toColumn + 1), 1023),
                ToOffset(toRowOffset, RowPixels(sheet, toRow + 1), 255),
                fromColumn, fromRow, toColumn, toRow)
            {
                AnchorType = NPOI.SS.UserModel.AnchorType.MoveAndResize
            };
        }

        private static double ColumnPixels(Sheet sheet, int column) =>
            sheet.IsColEffectivelyHidden((uint)column) ? 0 :
                ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault((uint)column, sheet.DefaultColumnWidth));

        private static double RowPixels(Sheet sheet, int row) =>
            sheet.IsRowEffectivelyHidden((uint)row) ? 0 : sheet.RowHeights.GetValueOrDefault((uint)row, sheet.DefaultRowHeight);

        // The zero-based column or row a distance from the sheet's edge falls in, and how far into it.
        private static (int Index, double Offset) Locate(double pixels, int count, Func<int, double> size)
        {
            var remaining = Math.Max(0, pixels);
            for (var index = 0; index < count - 1; index++)
            {
                var current = size(index + 1);
                if (remaining < current)
                    return (index, remaining);
                remaining -= current;
            }
            return (count - 1, 0);
        }

        private static int ToOffset(double offset, double size, int max) =>
            size <= 0 ? 0 : (int)Math.Clamp(Math.Round(offset / size * (max + 1)), 0, max);
    }

    private const ushort WindowTwoSid = 0x023E;

    private const ushort ObjSid = 0x005D, MsoDrawingSid = 0x00EC, BoundSheetSid = 0x0085, IndexSid = 0x020B;

    /// <summary>
    /// Puts each chart's substream after the OBJ record of its placeholder and makes the placeholder
    /// a chart. The positions the file keeps of its sheets (BOUNDSHEET) and of their row blocks
    /// (INDEX) move with the bytes put in before them.
    /// </summary>
    internal static byte[] InsertChartSubstreams(byte[] file, IReadOnlyList<PendingChart> charts,
        IReadOnlyList<PendingChartSheet>? chartSheets = null)
    {
        chartSheets ??= [];
        if (charts.Count == 0 && chartSheets.Count == 0)
            return file;
        var fileSystem = new POIFSFileSystem(new MemoryStream(file, writable: false));
        byte[] stream;
        using (var input = fileSystem.CreateDocumentInputStream(WorkbookStreamName))
        {
            using var copy = new MemoryStream();
            input.CopyTo(copy);
            stream = copy.ToArray();
        }

        // Each placeholder is found by its sheet and its object id: the sheet's other shapes, text
        // boxes and pictures are Office Art shapes with OBJ records of the same type.
        var pendingByObject = charts.ToDictionary(chart => (chart.SheetIndex, ObjectId: chart.Placeholder.ShapeId % 1024));
        var insertions = new List<(int Position, int Removed, byte[] Bytes)>();
        var chartSheetsByIndex = chartSheets.ToDictionary(chartSheet => chartSheet.SheetIndex);
        var replacedSubstreams = new List<(int Position, int Removed, byte[] Bytes)>();
        var substreamStart = -1;
        var depth = 0;
        var sheetIndex = -2;
        var lastDrawing = -1;
        var firstDrawing = -1;
        for (var position = 0; position + 4 <= stream.Length;)
        {
            int sid = BitConverter.ToUInt16(stream, position);
            int length = BitConverter.ToUInt16(stream, position + 2);
            var next = position + 4 + length;
            if (next > stream.Length)
                break;
            if (sid == NPOI.HSSF.Record.BOFRecord.sid)
            {
                if (depth == 0)
                {
                    sheetIndex++;
                    firstDrawing = -1;
                    substreamStart = position;
                }
                depth++;
            }
            else if (sid == NPOI.HSSF.Record.EOFRecord.sid)
            {
                depth = Math.Max(0, depth - 1);
                if (depth == 0 && chartSheetsByIndex.Remove(sheetIndex, out var chartSheet))
                    replacedSubstreams.Add((substreamStart, next - substreamStart, Serialize(chartSheet.Records)));
            }
            else if (depth == 1 && sid == MsoDrawingSid)
            {
                lastDrawing = position;
                if (firstDrawing < 0)
                    firstDrawing = position;
            }
            else if (depth == 1 && sid == ObjSid && length >= 22 &&
                     BitConverter.ToUInt16(stream, position + 4) == 0x0015 &&
                     BitConverter.ToUInt16(stream, position + 8) == PlaceholderObjectType &&
                     lastDrawing >= 0 && firstDrawing >= 0 &&
                     pendingByObject.Remove((sheetIndex, BitConverter.ToUInt16(stream, position + 10)), out var chart))
            {
                BitConverter.TryWriteBytes(stream.AsSpan(position + 8, 2), (ushort)5);
                BitConverter.TryWriteBytes(stream.AsSpan(position + 12, 2), (ushort)0x4011);
                // NPOI ends the rectangle's shape with an empty text box record after its OBJ, and
                // the text box's own record (TXO, with any CONTINUE records) after that. A chart has
                // neither, so they are taken out and the containers holding the text box shrink.
                var hasTextBox = IsEmptyTextBoxRecord(stream, next);
                var removed = hasTextBox ? 12 + TextObjectLength(stream, next + 12) : 0;
                MarkShapeAsChart(stream, firstDrawing, lastDrawing, hasTextBox ? 8 : 0);
                insertions.Add((next, removed, Serialize(chart.Records)));
            }
            position = next;
        }

        if (insertions.Count != charts.Count || chartSheetsByIndex.Count > 0)
            throw new InvalidOperationException("A chart's place was not found in the written file.");

        // A replaced substream starts where its sheet's offset points, which stays where it is.
        int Moved(long offset) => (int)(offset +
            insertions.Where(insertion => insertion.Position <= offset).Sum(insertion => insertion.Bytes.Length - insertion.Removed) +
            replacedSubstreams.Where(replaced => replaced.Position < offset).Sum(replaced => replaced.Bytes.Length - replaced.Removed));
        var replacedStarts = replacedSubstreams.Select(replaced => replaced.Position).ToHashSet();
        for (var position = 0; position + 4 <= stream.Length;)
        {
            int sid = BitConverter.ToUInt16(stream, position);
            int length = BitConverter.ToUInt16(stream, position + 2);
            if (sid == BoundSheetSid && length >= 6)
            {
                var offset = BitConverter.ToUInt32(stream, position + 4);
                // The sheet's type (BOUNDSHEET dt) is a chart sheet's for a replaced substream.
                if (replacedStarts.Contains((int)offset))
                    stream[position + 9] = 0x02;
                BitConverter.TryWriteBytes(stream.AsSpan(position + 4, 4), Moved(offset));

            }
            else if (sid == IndexSid && length >= 16)
            {
                for (var field = 12; field + 4 <= length; field += 4)
                {
                    if (field == 12 && BitConverter.ToUInt32(stream, position + 4 + field) == 0)
                        continue;
                    BitConverter.TryWriteBytes(stream.AsSpan(position + 4 + field, 4), Moved(BitConverter.ToUInt32(stream, position + 4 + field)));
                }
            }
            position += 4 + length;
        }

        using var patched = new MemoryStream();
        var start = 0;
        foreach (var (position, removed, bytes) in insertions.Concat(replacedSubstreams).OrderBy(insertion => insertion.Position))
        {
            patched.Write(stream, start, position - start);
            patched.Write(bytes);
            start = position + removed;
        }
        patched.Write(stream, start, stream.Length - start);

        fileSystem.Root.CreateOrUpdateDocument(WorkbookStreamName, new MemoryStream(patched.ToArray(), writable: false));
        using var output = new MemoryStream();
        fileSystem.WriteFileSystem(output);
        return output.ToArray();
    }

    // NPOI writes a rectangle with OBJ type 0x1E (an Office Art shape).
    private const ushort PlaceholderObjectType = 0x1E;

    private static bool IsEmptyTextBoxRecord(byte[] stream, int position) =>
        position + 12 <= stream.Length &&
        BitConverter.ToUInt16(stream, position) == MsoDrawingSid &&
        BitConverter.ToUInt16(stream, position + 2) == 8 &&
        BitConverter.ToUInt16(stream, position + 6) == 0xF00D &&
        BitConverter.ToUInt32(stream, position + 8) == 0;

    // The length of a TXO record at the position and the CONTINUE records that hold its text.
    private static int TextObjectLength(byte[] stream, int position)
    {
        if (position + 4 > stream.Length || BitConverter.ToUInt16(stream, position) != TextObjectSid)
            return 0;
        var end = position + 4 + BitConverter.ToUInt16(stream, position + 2);
        while (end + 4 <= stream.Length && BitConverter.ToUInt16(stream, end) == ContinueSid)
            end += 4 + BitConverter.ToUInt16(stream, end + 2);
        return end - position;
    }

    private const ushort TextObjectSid = 0x01B6;

    // The placeholder's shape record (FSP, 0xF00A) is the last in the drawing record before its
    // OBJ: its instance, the shape type, becomes 201, the type Excel gives an embedded chart. When
    // its text box record is taken out, its shape container (the last before it) and the sheet's
    // drawing and group containers (at the start of the sheet's first drawing record) shrink.
    private static void MarkShapeAsChart(byte[] stream, int firstDrawing, int drawingPosition, int shrink)
    {
        int length = BitConverter.ToUInt16(stream, drawingPosition + 2);
        var start = drawingPosition + 4;
        var shape = -1;
        for (var offset = start + length - 16; offset >= start; offset--)
        {
            if (stream[offset + 2] == 0x0A && stream[offset + 3] == 0xF0 &&
                BitConverter.ToUInt32(stream, offset + 4) == 8 && (stream[offset] & 0x0F) == 2)
            {
                BitConverter.TryWriteBytes(stream.AsSpan(offset, 2), (ushort)((201 << 4) | 2));
                shape = offset;
                break;
            }
        }

        if (shrink == 0 || shape < 0)
            return;
        for (var offset = shape - 8; offset >= start; offset--)
        {
            if (stream[offset + 2] == 0x04 && stream[offset + 3] == 0xF0 && (stream[offset] & 0x0F) == 0x0F)
            {
                Shrink(stream, offset, shrink);
                break;
            }
        }

        var first = firstDrawing + 4;
        if (BitConverter.ToUInt16(stream, first + 2) == 0xF002)
            Shrink(stream, first, shrink);
        // The drawing container holds the group container after its 16-byte drawing record (FDG).
        var group = first + 8 + 16;
        if (BitConverter.ToUInt16(stream, group + 2) == 0xF003)
            Shrink(stream, group, shrink);
    }

    private static void Shrink(byte[] stream, int header, int bytes) =>
        BitConverter.TryWriteBytes(stream.AsSpan(header + 4, 4), BitConverter.ToUInt32(stream, header + 4) - (uint)bytes);

    private static byte[] Serialize(List<(ushort Sid, byte[] Data)> records)
    {
        using var buffer = new MemoryStream();
        foreach (var (sid, data) in records)
        {
            buffer.Write(BitConverter.GetBytes(sid));
            buffer.Write(BitConverter.GetBytes((ushort)data.Length));
            buffer.Write(data);
        }
        return buffer.ToArray();
    }
}
