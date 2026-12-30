using System.Text;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // HLINKTOOLTIP: Excel writes a link's ScreenTip in this record, right after the link's HLINK.
    private const short HyperlinkTooltipSid = 0x0800;

    // A BIFF8 record holds at most 8,224 bytes of data. Excel leaves a longer link out of an .xls
    // file (about 4,000 characters of address, as each character takes two bytes).
    private const int BiffMaxRecordDataLength = 8224;

    // The model keeps links per cell. A link covering more cells stays in the file as it is.
    private const int MaxLegacyLinkCells = 100_000;

    // HLINK option flag for a link that has a place in the document (a text mark).
    private const int HyperlinkPlaceOption = 0x08;

    private sealed record LegacyLink(HyperlinkRecord Record, UnknownRecord? Tooltip, string Target, HyperlinkMetadata Metadata)
    {
        public long CellCount =>
            (long)(Record.LastRow - Record.FirstRow + 1) * (Record.LastColumn - Record.FirstColumn + 1);

        public IEnumerable<(int Row, int Col)> Cells()
        {
            for (var row = Record.FirstRow; row <= Record.LastRow; row++)
                for (var col = Record.FirstColumn; col <= Record.LastColumn; col++)
                    yield return (row, col);
        }
    }

    // The sheet's links as the model holds them: target, kind, ScreenTip and place.
    private static List<LegacyLink> ReadLegacyLinks(HSSFSheet sheet)
    {
        var records = sheet.Sheet.Records;
        var links = new List<LegacyLink>();
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index] is not HyperlinkRecord record)
                continue;

            var tooltip = index + 1 < records.Count &&
                          records[index + 1] is UnknownRecord { Sid: HyperlinkTooltipSid } next
                ? next
                : null;
            var screenTip = tooltip is null ? "" : ReadTooltip(tooltip);
            string target;
            HyperlinkMetadata metadata;
            if (record.IsFileLink || record.IsUrlLink)
            {
                target = record.Address ?? "";
                var kind = record.IsUrlLink && target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                    ? HyperlinkTargetKind.EmailAddress
                    : HyperlinkTargetKind.ExistingFileOrWebPage;
                var place = (record.LinkOptions & HyperlinkPlaceOption) != 0 ? record.TextMark ?? "" : "";
                metadata = new HyperlinkMetadata(kind, screenTip, place);
            }
            else if (record.IsDocumentLink)
            {
                target = record.TextMark ?? "";
                metadata = new HyperlinkMetadata(HyperlinkTargetKind.PlaceInThisDocument, screenTip, target);
            }
            else
            {
                target = record.Address ?? "";
                metadata = new HyperlinkMetadata(ScreenTip: screenTip);
            }

            links.Add(new LegacyLink(record, tooltip, target.TrimEnd('\0'), metadata));
        }

        return links;
    }

    private static string ReadTooltip(UnknownRecord tooltip)
    {
        // The record is rt (2 bytes), the cells it covers (8 bytes), then NUL-terminated UTF-16.
        var data = tooltip.Serialize().AsSpan(4);
        if (data.Length <= 10)
            return "";
        var text = Encoding.Unicode.GetString(data[10..]);
        var end = text.IndexOf('\0');
        return end < 0 ? text : text[..end];
    }

    private static UnknownRecord CreateTooltip(HyperlinkRecord link, string screenTip)
    {
        var text = Encoding.Unicode.GetBytes(screenTip + "\0");
        var data = new byte[10 + text.Length];
        BitConverter.TryWriteBytes(data.AsSpan(0, 2), HyperlinkTooltipSid);
        BitConverter.TryWriteBytes(data.AsSpan(2, 2), (ushort)link.FirstRow);
        BitConverter.TryWriteBytes(data.AsSpan(4, 2), (ushort)link.LastRow);
        BitConverter.TryWriteBytes(data.AsSpan(6, 2), (ushort)link.FirstColumn);
        BitConverter.TryWriteBytes(data.AsSpan(8, 2), (ushort)link.LastColumn);
        text.CopyTo(data, 10);
        return new UnknownRecord(HyperlinkTooltipSid, data);
    }

    private static void LoadHyperlinks(HSSFSheet source, Sheet sheet)
    {
        foreach (var link in ReadLegacyLinks(source))
        {
            if (string.IsNullOrWhiteSpace(link.Target) || link.CellCount > MaxLegacyLinkCells)
                continue;

            // A link may cover a range; every cell in it follows the link, as in Excel.
            foreach (var (row, col) in link.Cells())
            {
                var address = new CellAddress(sheet.Id, (uint)row + 1, (uint)col + 1);
                sheet.Hyperlinks[address] = link.Target;
                sheet.HyperlinkMetadata[address] = link.Metadata;
            }
        }
    }

    private static void WriteLegacyHyperlinks(Sheet model, HSSFSheet sheet, List<LegacyLink> source, List<string> lost)
    {
        var desired = new Dictionary<(int Row, int Col), (string Target, HyperlinkMetadata Metadata)>();
        foreach (var (address, target) in model.Hyperlinks)
        {
            if (address.Row is < 1 or > BiffMaxRows || address.Col is < 1 or > BiffMaxColumns)
            {
                lost.Add($"the hyperlink in {address.ToA1()} (outside the Excel 97-2003 grid)");
                continue;
            }

            model.HyperlinkMetadata.TryGetValue(address, out var metadata);
            desired[((int)address.Row - 1, (int)address.Col - 1)] = (target, metadata ?? new HyperlinkMetadata());
        }

        // A link of the source file that still says the same on every cell it covers is kept as
        // it is, with what the model doesn't hold (such as a target frame). Any other is removed,
        // and its cells are written from the model below.
        var records = sheet.Sheet.Records;
        foreach (var link in source)
        {
            if (string.IsNullOrWhiteSpace(link.Target) || link.CellCount > MaxLegacyLinkCells)
                continue;

            if (records.Contains(link.Record) &&
                link.Cells().All(cell => desired.TryGetValue(cell, out var wanted) &&
                                         wanted.Target == link.Target && wanted.Metadata == link.Metadata))
            {
                foreach (var cell in link.Cells())
                    desired.Remove(cell);
                continue;
            }

            records.Remove(link.Record);
            if (link.Tooltip is not null)
                records.Remove(link.Tooltip);
        }

        foreach (var (first, last, target, metadata) in LinkRanges(desired))
        {
            var where = first == last
                ? ToA1(first)
                : $"{ToA1(first)}:{ToA1(last)}";
            var record = CreateLegacyLinkRecord(target, metadata, out var problem);
            if (record is null)
            {
                lost.Add($"the hyperlink in {where} ({problem})");
                continue;
            }

            record.FirstRow = first.Row;
            record.FirstColumn = first.Col;
            record.LastRow = last.Row;
            record.LastColumn = last.Col;
            if (record.RecordSize - 4 > BiffMaxRecordDataLength)
            {
                lost.Add($"the hyperlink in {where} (its address is too long for Excel 97-2003)");
                continue;
            }

            var at = sheet.Sheet.FindFirstRecordLocBySid(EOFRecord.sid);
            records.Insert(at, record);
            if (string.IsNullOrEmpty(metadata.ScreenTip))
                continue;

            var tooltip = CreateTooltip(record, metadata.ScreenTip);
            if (tooltip.RecordSize - 4 > BiffMaxRecordDataLength)
                lost.Add($"the ScreenTip of the hyperlink in {where} (too long for Excel 97-2003)");
            else
                records.Insert(at + 1, tooltip);
        }
    }

    // Cells with the same link are written as one link over each rectangle they fill, as Excel
    // writes a link set on a range.
    private static IEnumerable<((int Row, int Col) First, (int Row, int Col) Last, string Target, HyperlinkMetadata Metadata)>
        LinkRanges(Dictionary<(int Row, int Col), (string Target, HyperlinkMetadata Metadata)> links)
    {
        var remaining = new Dictionary<(int Row, int Col), (string Target, HyperlinkMetadata Metadata)>(links);
        foreach (var first in links.Keys.OrderBy(cell => cell.Row).ThenBy(cell => cell.Col))
        {
            if (!remaining.TryGetValue(first, out var link))
                continue;

            var lastCol = first.Col;
            while (remaining.TryGetValue((first.Row, lastCol + 1), out var next) && next == link)
                lastCol++;
            var lastRow = first.Row;
            while (Enumerable.Range(first.Col, lastCol - first.Col + 1)
                   .All(col => remaining.TryGetValue((lastRow + 1, col), out var below) && below == link))
                lastRow++;

            for (var row = first.Row; row <= lastRow; row++)
                for (var col = first.Col; col <= lastCol; col++)
                    remaining.Remove((row, col));
            yield return (first, (lastRow, lastCol), link.Target, link.Metadata);
        }
    }

    private static HyperlinkRecord? CreateLegacyLinkRecord(string target, HyperlinkMetadata metadata, out string problem)
    {
        problem = "";
        var record = new HyperlinkRecord();
        if (metadata.LinkType == HyperlinkTargetKind.PlaceInThisDocument || target.StartsWith('#'))
        {
            var location = (metadata.LinkType == HyperlinkTargetKind.PlaceInThisDocument &&
                            !string.IsNullOrWhiteSpace(metadata.Bookmark)
                ? metadata.Bookmark
                : target).TrimStart('#');
            if (location.Length == 0 || location.Contains('#'))
            {
                problem = "it has no place to go to";
                return null;
            }

            record.CreateDocumentLink();
            record.TextMark = location;
            return record;
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            problem = "it has no address";
            return null;
        }

        if (metadata.LinkType == HyperlinkTargetKind.EmailAddress ||
            target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            // Excel keeps an e-mail link as a URL, with a space in its subject as %20.
            if (!target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                target = "mailto:" + target;
            record.CreateUrlLink();
            record.Address = target.Replace(" ", "%20", StringComparison.Ordinal);
        }
        else if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                 target.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
        {
            record.CreateUrlLink();
            record.Address = target;
        }
        else
        {
            // A file, including one a "create new document" link made.
            record.CreateFileLink();
            record.Address = target;

            // NPOI keeps a file path as 8-bit text only, so a letter outside Latin-1 became ? and
            // the link was broken. Excel writes the 8-bit path with ? as well, and the whole path
            // in the file moniker's Unicode part, which NPOI writes from its address field.
            if (target.Any(character => character > 0x7F))
                FileLinkUnicodePathField.SetValue(record, target);
        }

        if (!string.IsNullOrWhiteSpace(metadata.Bookmark))
        {
            // A place in the linked file or page, such as Sheet1!A1 in another workbook.
            record.TextMark = metadata.Bookmark;
            LinkOptionsField.SetValue(record, record.LinkOptions | HyperlinkPlaceOption);
        }

        return record;
    }

    private static readonly System.Reflection.FieldInfo LinkOptionsField =
        typeof(HyperlinkRecord).GetField("_linkOpts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        ?? throw new InvalidOperationException("NPOI's HyperlinkRecord has no _linkOpts field.");

    private static readonly System.Reflection.FieldInfo FileLinkUnicodePathField =
        typeof(HyperlinkRecord).GetField("_address", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        ?? throw new InvalidOperationException("NPOI's HyperlinkRecord has no _address field.");

    private static string ToA1((int Row, int Col) cell) =>
        CellAddress.NumberToColumnName((uint)cell.Col + 1) + (cell.Row + 1);
}
