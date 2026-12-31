using NPOI.HSSF.Record;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    private const short StyleExtSid = 0x0892;

    private static readonly System.Reflection.FieldInfo WorkbookRecordListField =
        typeof(NPOI.HSSF.Model.InternalWorkbook).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(NPOI.HSSF.Model.WorkbookRecordList));

    private sealed partial class BiffWorkbookWriter
    {
        // "Read-only recommended" and the password to modify (FILESHARING), where the model's
        // settings differ from the file's.
        private void WriteFileSharing()
        {
            var sharing = _workbook.FileSharing;
            var readOnly = sharing?.ReadOnlyRecommended == true;
            var password = ToLegacyReservationHash(sharing?.ReservationPassword);
            // Excel 2013 and later keep only a SHA-512 hash of the password to modify in .xlsx
            // (fileSharing hashValue), which the Excel 97-2003 format cannot hold.
            if (password is null && (!string.IsNullOrWhiteSpace(sharing?.ReservationPassword) ||
                                     sharing?.NativeAttributes.ContainsKey("hashValue") == true))
            {
                Warnings.Add(
                    "The password to modify this workbook could not be saved in the Excel 97-2003 format, so the file opens for editing without it.");
            }

            var record = _hssf.Workbook.FindFirstRecordBySid(FileSharingRecord.sid) as FileSharingRecord;
            var currentReadOnly = (record?.ReadOnly ?? 0) != 0;
            var currentPassword = (ushort)(record?.Password ?? 0);
            if (currentReadOnly == readOnly && currentPassword == (password ?? 0))
                return;

            if (record is null)
            {
                record = _hssf.Workbook.FileSharing;
                record.Username ??= password is null ? "" : sharing?.UserName ?? "";
            }

            record.ReadOnly = readOnly ? (short)1 : (short)0;
            record.Password = unchecked((short)(password ?? 0));
        }

        // The 16-bit hash Excel 97-2003 keeps for the password to modify, given as four hex digits.
        private static ushort? ToLegacyReservationHash(string? value) =>
            value is { Length: 4 } &&
            ushort.TryParse(value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hash) &&
            hash != 0
                ? hash
                : null;

        // NPOI puts the PALETTE record it creates for a file that had none right after the
        // workbook's BOF. Excel stops reading the records before CODEPAGE there, so it no longer
        // saw FILESHARING and opened a read-only recommended file without asking. Excel writes
        // PALETTE after the cell styles, and it is moved there. A palette that is already past
        // CODEPAGE, as in every file Excel saved, stays where it is.
        private void PlacePalette()
        {
            if (WorkbookRecordListField.GetValue(_hssf.Workbook) is not NPOI.HSSF.Model.WorkbookRecordList records)
                return;

            var palette = records.Records.FindIndex(record => record is PaletteRecord);
            var codepage = records.Records.FindIndex(record => record is CodepageRecord);
            var lastStyle = records.Records.FindLastIndex(record => record is StyleRecord);
            if (palette < 0 || palette > codepage || lastStyle < palette)
                return;

            // Keep a STYLEEXT with the STYLE it extends.
            while (lastStyle + 1 < records.Count && records[lastStyle + 1].Sid == StyleExtSid)
                lastStyle++;

            var record = records[palette];
            records.Remove(record);
            records.Add(lastStyle, record);
            records.Palettepos = lastStyle;
        }

    }
}
