using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // The sheet protection options Excel keeps in the protection FEATHEADR (MS-XLS
    // EnhancedProtection): a set bit allows the action while the sheet is protected.
    private static readonly (int Bit, SheetProtectionPermission Permission)[] ProtectionOptionBits =
    [
        (0, SheetProtectionPermission.EditObjects),
        (1, SheetProtectionPermission.EditScenarios),
        (2, SheetProtectionPermission.FormatCells),
        (3, SheetProtectionPermission.FormatColumns),
        (4, SheetProtectionPermission.FormatRows),
        (5, SheetProtectionPermission.InsertColumns),
        (6, SheetProtectionPermission.InsertRows),
        (7, SheetProtectionPermission.InsertHyperlinks),
        (8, SheetProtectionPermission.DeleteColumns),
        (9, SheetProtectionPermission.DeleteRows),
        (10, SheetProtectionPermission.SelectLockedCells),
        (11, SheetProtectionPermission.Sort),
        (12, SheetProtectionPermission.UseAutoFilter),
        (13, SheetProtectionPermission.UsePivotTableReports),
        (14, SheetProtectionPermission.SelectUnlockedCells),
    ];

    // FEATHEADR: 4-byte record header, 12-byte future record header, feature type, reserved
    // byte, cbHdrData, then the 4 bytes of EnhancedProtection.
    private const int ProtectionOptionsOffset = 23;

    private static int? ReadProtectionOptions(HSSFSheet sheet)
    {
        foreach (var header in sheet.Sheet.Records.OfType<FeatHdrRecord>())
        {
            var bytes = header.Serialize();
            if (bytes.Length >= ProtectionOptionsOffset + 4 &&
                BitConverter.ToInt16(bytes, 16) == FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION &&
                BitConverter.ToInt32(bytes, 19) == -1)
            {
                return BitConverter.ToInt32(bytes, ProtectionOptionsOffset);
            }
        }

        return null;
    }

    // Options besides objects and scenarios, which OBJPROTECT and SCENPROTECT carry.
    private static void LoadProtectionOptions(HSSFSheet source, Sheet sheet)
    {
        if (!sheet.IsProtected || ReadProtectionOptions(source) is not { } options)
            return;

        foreach (var (bit, permission) in ProtectionOptionBits)
        {
            if (permission is SheetProtectionPermission.EditObjects or SheetProtectionPermission.EditScenarios)
                continue;

            sheet.ProtectionPermissions.RemoveAll(existing => existing == permission);
            if ((options & (1 << bit)) != 0)
                sheet.ProtectionPermissions.Add(permission);
        }
    }

    private static int ToProtectionOptions(Sheet sheet)
    {
        var options = 0;
        foreach (var (bit, permission) in ProtectionOptionBits)
        {
            if (sheet.ProtectionPermissions.Contains(permission))
                options |= 1 << bit;
        }

        return options;
    }

    private sealed partial class BiffWorkbookWriter
    {
        // Writes a protected sheet's options where they differ from the file's: the protection
        // FEATHEADR is replaced with one holding the new options, or added before EOF.
        private void WriteProtectionOptions(Sheet sheet, HSSFSheet target)
        {
            if (!sheet.IsProtected)
                return;

            const int optionMask = 0x7FFC;
            var wanted = ToProtectionOptions(sheet);
            var current = ReadProtectionOptions(target);
            if ((current ?? DefaultProtectionOptions) is var existing && (existing & optionMask) == (wanted & optionMask) &&
                (current is not null || (wanted & optionMask) == (DefaultProtectionOptions & optionMask)))
            {
                return;
            }

            var records = target.Sheet.Records;
            var header = records.OfType<FeatHdrRecord>().FirstOrDefault(IsProtectionHeader);
            var replacement = CreateProtectionHeader(wanted);
            if (header is not null)
            {
                records[records.IndexOf(header)] = replacement;
                return;
            }

            var position = records.FindIndex(record => record is EOFRecord);
            records.Insert(position < 0 ? records.Count : position, replacement);
        }

        private static FeatHdrRecord CreateProtectionHeader(int options)
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(FeatHdrRecord.sid));
            data.AddRange(new byte[10]);
            data.AddRange(BitConverter.GetBytes((short)FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION));
            data.Add(1);
            data.AddRange(BitConverter.GetBytes(-1));
            data.AddRange(BitConverter.GetBytes(options));
            return ReadBiffRecord(WithHeader(FeatHdrRecord.sid, data), stream => new FeatHdrRecord(stream));
        }
    }

    // Excel's options for a sheet protected with nothing ticked: select locked and unlocked cells.
    private const int DefaultProtectionOptions = 0x4400;
}
