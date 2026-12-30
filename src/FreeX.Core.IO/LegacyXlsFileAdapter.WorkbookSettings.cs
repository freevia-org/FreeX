using System.Globalization;
using FreeX.Core.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Common;
using NPOI.HSSF.UserModel;
using NPOI.SS.Util;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    private const int DefaultMaxCalculationIterations = 100;
    private const double DefaultMaxCalculationChange = 0.001;

    // FEATHEADR's protection options as Excel writes them when only selecting cells is allowed.
    private static readonly byte[] DefaultEnhancedProtection = [0x00, 0x44, 0x00, 0x00];

    private static WorkbookCalculationMode ReadCalculationMode(CalcModeRecord record) =>
        record.GetCalcMode() switch
        {
            CalcModeRecord.MANUAL => WorkbookCalculationMode.Manual,
            CalcModeRecord.AUTOMATIC_EXCEPT_TABLES => WorkbookCalculationMode.AutomaticExceptDataTables,
            _ => WorkbookCalculationMode.Automatic,
        };

    private static short ToCalcMode(WorkbookCalculationMode mode) =>
        mode switch
        {
            WorkbookCalculationMode.Manual => CalcModeRecord.MANUAL,
            WorkbookCalculationMode.AutomaticExceptDataTables => CalcModeRecord.AUTOMATIC_EXCEPT_TABLES,
            _ => CalcModeRecord.AUTOMATIC,
        };

    private static TRecord ReadBiffRecord<TRecord>(byte[] bytes, Func<RecordInputStream, TRecord> create)
    {
        var stream = new RecordInputStream(new MemoryStream(bytes));
        stream.NextRecord();
        return create(stream);
    }

    private sealed partial class BiffWorkbookWriter
    {
        // Calculation mode, iteration and its limits. Excel keeps them in the calculation block at
        // the top of every worksheet, so every sheet gets them.
        private void WriteCalculationOptions()
        {
            var mode = ToCalcMode(_workbook.CalculationMode);
            var iterations = (short)Math.Clamp(_workbook.MaxCalculationIterations ?? DefaultMaxCalculationIterations, 1, 32767);
            var change = _workbook.MaxCalculationChange is > 0 and var value ? value : DefaultMaxCalculationChange;
            for (var index = 0; index < _hssf.NumberOfSheets; index++)
            {
                var records = ((HSSFSheet)_hssf.GetSheetAt(index)).Sheet.Records;
                for (var position = 0; position < records.Count; position++)
                {
                    switch (records[position])
                    {
                        case CalcModeRecord calcMode when calcMode.GetCalcMode() != mode:
                            calcMode.SetCalcMode(mode);
                            break;
                        case IterationRecord iteration when iteration.Iteration != _workbook.IterativeCalculation:
                            iteration.Iteration = _workbook.IterativeCalculation;
                            break;
                        case CalcCountRecord calcCount when calcCount.Iterations != iterations:
                            calcCount.Iterations = iterations;
                            break;
                        case DeltaRecord delta when delta.MaxChange != change:
                            records[position] = new DeltaRecord(change);
                            break;
                    }
                }
            }
        }

        // Excel's Allow Users to Edit Ranges: a FEATHEADR record and one FEAT record for each range,
        // with its title, its cells and its own password. A FEAT record whose cells and password the
        // model still has stays as it is, so its title stays too; the others are replaced. A new
        // range is titled as Excel titles one, Range1, Range2 and so on.
        private void WriteAllowEditRanges(Sheet sheet, HSSFSheet target)
        {
            var wanted = new List<(GridRange Range, int Password)>();
            var outside = new List<string>();
            var withoutPassword = new List<string>();
            foreach (var range in sheet.AllowEditRanges.Distinct())
            {
                if (range.Start.Row < 1 || range.End.Row > BiffMaxRows || range.Start.Col < 1 || range.End.Col > BiffMaxColumns)
                {
                    outside.Add(range.ToString());
                    continue;
                }

                var stored = sheet.AllowEditRangePasswords.GetValueOrDefault(range);
                var password = 0;
                if (!string.IsNullOrEmpty(stored))
                {
                    if (ProtectionPasswordHelper.IsLegacyPasswordHash(stored))
                        password = int.Parse(stored, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    else
                        withoutPassword.Add(A1(range));
                }

                wanted.Add((range, password));
            }

            var records = target.Sheet.Records;
            var existing = records.OfType<FeatRecord>()
                .Where(record => record.Isf_sharedFeatureType == FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION)
                .ToList();
            var remaining = wanted.ToHashSet();
            var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = new HashSet<FeatRecord>();
            foreach (var record in existing)
            {
                var password = record.SharedFeature is FeatProtection protection ? protection.GetPasswordVerifier() & 0xFFFF : 0;
                var cells = (record.CellRefs ?? []).Select(cellRef => (ToGridRange(cellRef, sheet.Id), password)).ToList();
                if (cells.Count > 0 && cells.All(remaining.Contains))
                {
                    kept.Add(record);
                    remaining.ExceptWith(cells);
                    if (record.SharedFeature is FeatProtection { } titled && titled.GetTitle() is { Length: > 0 } title)
                        titles.Add(title);
                }
            }

            if (kept.Count == existing.Count && remaining.Count == 0)
            {
                ReportEditRangeWarnings(sheet, outside, []);
                return;
            }

            foreach (var record in existing.Where(record => !kept.Contains(record)))
                records.Remove(record);

            var added = new List<FeatRecord>();
            var next = 1;
            foreach (var (range, password) in wanted.Where(remaining.Contains))
            {
                while (!titles.Add($"Range{next}"))
                    next++;
                added.Add(CreateEditRangeRecord(range, password, $"Range{next}"));
            }

            // Each kind of shared feature has its own FEATHEADR, followed by its FEAT records. A
            // sheet can have another kind already, such as the ignored errors Excel keeps as FEAT
            // records too, so the editable ranges go after their own header, not after any.
            var header = records.OfType<FeatHdrRecord>().FirstOrDefault(IsProtectionHeader);
            var position = records.FindIndex(record => record is EOFRecord);
            if (position < 0)
                position = records.Count;
            if (header is null && (kept.Count > 0 || added.Count > 0))
            {
                records.Insert(position, CreateEditRangeHeader());
                position++;
            }
            else if (header is not null)
            {
                position = records.IndexOf(header) + 1;
                while (position < records.Count && records[position] is FeatRecord
                       {
                           Isf_sharedFeatureType: FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION,
                       })
                {
                    position++;
                }
            }

            records.InsertRange(position, added);
            ReportEditRangeWarnings(sheet, outside, withoutPassword);
        }

        private void ReportEditRangeWarnings(Sheet sheet, List<string> outside, List<string> withoutPassword)
        {
            if (outside.Count > 0)
                Warnings.Add($"[{sheet.Name}]: The editable ranges {string.Join(", ", outside)} go past the last row or column of the Excel 97-2003 format, so they were not saved and those cells stay locked.");
            if (withoutPassword.Count > 0)
                Warnings.Add($"[{sheet.Name}]: The passwords of the editable ranges {string.Join(", ", withoutPassword)} could not be saved in the Excel 97-2003 format, so those ranges can be edited without a password.");
        }

        // FEATHEADR's feature type follows the 12-byte future record header.
        private static bool IsProtectionHeader(FeatHdrRecord header)
        {
            var bytes = header.Serialize();
            return bytes.Length >= 18 && BitConverter.ToInt16(bytes, 16) == FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION;
        }

        private static string A1(GridRange range) =>
            new CellRangeAddress((int)range.Start.Row - 1, (int)range.End.Row - 1, (int)range.Start.Col - 1, (int)range.End.Col - 1).FormatAsString();

        private static FeatHdrRecord CreateEditRangeHeader()
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(FeatHdrRecord.sid));
            data.AddRange(new byte[10]);
            data.AddRange(BitConverter.GetBytes((short)FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION));
            data.Add(1);
            data.AddRange(BitConverter.GetBytes(-1));
            data.AddRange(DefaultEnhancedProtection);
            return ReadBiffRecord(WithHeader(FeatHdrRecord.sid, data), stream => new FeatHdrRecord(stream));
        }

        // FEAT for one editable range, laid out as Excel writes it: the future record header, the
        // feature type, one cell reference and then the protection: no security descriptor, the
        // password verifier and the title.
        private static FeatRecord CreateEditRangeRecord(GridRange range, int password, string title)
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(FeatRecord.sid));
            data.AddRange(new byte[10]);
            data.AddRange(BitConverter.GetBytes((short)FeatHdrRecord.SHAREDFEATURES_ISFPROTECTION));
            data.Add(0);
            data.AddRange(new byte[4]);
            data.AddRange(BitConverter.GetBytes((short)1));
            data.AddRange(new byte[4]);
            data.AddRange(new byte[2]);
            data.AddRange(BitConverter.GetBytes((ushort)(range.Start.Row - 1)));
            data.AddRange(BitConverter.GetBytes((ushort)(range.End.Row - 1)));
            data.AddRange(BitConverter.GetBytes((ushort)(range.Start.Col - 1)));
            data.AddRange(BitConverter.GetBytes((ushort)(range.End.Col - 1)));
            data.AddRange(new byte[4]);
            data.AddRange(BitConverter.GetBytes(password));
            data.AddRange(BitConverter.GetBytes((ushort)title.Length));
            data.Add(0);
            data.AddRange(System.Text.Encoding.Latin1.GetBytes(title));
            return ReadBiffRecord(WithHeader(FeatRecord.sid, data), stream => new FeatRecord(stream));
        }

        private static byte[] WithHeader(short sid, List<byte> data)
        {
            var bytes = new List<byte>(data.Count + 4);
            bytes.AddRange(BitConverter.GetBytes(sid));
            bytes.AddRange(BitConverter.GetBytes((ushort)data.Count));
            bytes.AddRange(data);
            return bytes.ToArray();
        }
    }
}
