using System.Reflection;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;
using NPOI.SS.UserModel;
using NPOI.SS.Util;
using NPOI.Util;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// What-If Data Tables in a BIFF8 (.xls) sheet. Excel keeps a table as a TABLE record (its result
/// range, input cells and flags) and gives each result cell a FORMULA record whose only token is
/// tTbl, with the cell's current value. NPOI cannot give the formula text of those cells, so FreeX
/// loads them as their values and registers the table from the TABLE record, as the .xlsx loader
/// does from <c>&lt;f t="dataTable"&gt;</c>.
/// </summary>
internal static class LegacyXlsDataTables
{
    private const int AlwaysCalc = 0x01;
    private const int RowInput = 0x04;
    private const int TwoInputs = 0x08;
    private const int FirstInputDeleted = 0x10;
    private const int SecondInputDeleted = 0x20;
    private const int DeletedInput = 0xFFFF;

    /// <summary>Whether the cell is a result cell of a data table (a FORMULA whose token is tTbl).</summary>
    public static bool IsResultCell(ICell cell) =>
        cell is HSSFCell { CellValueRecord: FormulaRecordAggregate aggregate } &&
        aggregate.FormulaRecord.ParsedExpression is [TblPtg, ..];

    public static void Load(HSSFSheet sourceSheet, Sheet sheet, List<string> warnings)
    {
        var tables = new List<TableRecord>();
        sourceSheet.Sheet.VisitContainedRecords(new TableCollector(tables), 0);
        foreach (var table in tables)
        {
            var twoInputs = (table.Flags & TwoInputs) != 0;
            var body = Name(table.FirstRow, table.FirstColumn) + ":" + Name(table.LastRow, table.LastColumn);
            var formula = new XlsxDataTableFormula(
                body,
                twoInputs,
                (table.Flags & RowInput) != 0,
                Name(table.RowInputRow, table.ColInputRow),
                twoInputs ? Name(table.RowInputCol, table.ColInputCol) : null,
                (table.Flags & FirstInputDeleted) != 0,
                (table.Flags & SecondInputDeleted) != 0);
            if (formula.ToRegistration(sheet.Id) is { } registration)
                sheet.RegisterDataTableRange(registration);
        }
    }

    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? RowsAggregate = typeof(NPOI.HSSF.Model.InternalSheet).GetField("_rowsAggregate", Instance);
    private static readonly FieldInfo? Manager = typeof(RowRecordsAggregate).GetField("_sharedValueManager", Instance);
    private static readonly FieldInfo? TableRecords = typeof(SharedValueManager).GetField("_tableRecords", Instance);

    /// <summary>
    /// For a save: NPOI fails on a tTbl cell whenever it walks the sheet's formulas (reordering
    /// sheets, shifting rows), so the tables are taken out first; the sheet's cells are written
    /// again from the model, and <see cref="Write"/> puts the tables back from it.
    /// </summary>
    public static void RemoveForSave(HSSFWorkbook hssf)
    {
        for (var index = 0; index < hssf.NumberOfSheets; index++)
        {
            var sheet = (HSSFSheet)hssf.GetSheetAt(index);
            if (TableList(sheet) is not { Count: > 0 } tables)
                continue;

            foreach (IRow row in sheet)
            {
                foreach (var cell in row.Cells.Where(IsResultCell).ToList())
                    cell.SetCellType(CellType.Blank);
            }

            tables.Clear();
        }
    }

    /// <summary>Writes the sheet's data tables: a TABLE record, and a tTbl formula holding the
    /// current value in each result cell. Returns the number of tables kept as values only.</summary>
    public static int Write(Sheet sheet, HSSFSheet target, Func<DateTimeValue, double> toSerial)
    {
        if (!sheet.HasDataTableRanges)
            return 0;

        var notSaved = 0;
        foreach (var registration in sheet.DataTableRegistrations)
        {
            var body = registration.BodyRange;
            if (TableList(target) is not { } tables ||
                body.End.Row > 65536 || body.End.Col > 256 ||
                registration.InputCell.Row > 65536 || registration.InputCell.Col > 256 ||
                registration.SecondInputCell is { Row: > 65536 } or { Col: > 256 })
            {
                notSaved++;
                continue;
            }

            int firstRow = (int)body.Start.Row - 1, firstColumn = (int)body.Start.Col - 1;
            var table = new TableRecord(new CellRangeAddress8Bit(firstRow, (int)body.End.Row - 1, firstColumn, (int)body.End.Col - 1))
            {
                // The flags Excel writes: 0x0D for a table with two inputs, 0x04 along a row.
                // A deleted input adds 0x10 (the first) or 0x20 (the second), as Excel writes them.
                Flags = (registration.SecondInputCell is not null ? AlwaysCalc | RowInput | TwoInputs
                        : registration.IsRowOriented ? RowInput : 0) |
                    (registration.InputCellDeleted ? FirstInputDeleted : 0) |
                    (registration.SecondInputCellDeleted ? SecondInputDeleted : 0),
                RowInputRow = (int)registration.InputCell.Row - 1,
                ColInputRow = (int)registration.InputCell.Col - 1,
                RowInputCol = registration.SecondInputCell is { } second ? (int)second.Row - 1 : 0,
                ColInputCol = registration.SecondInputCell is { } secondInput ? (int)secondInput.Col - 1 : 0,
            };
            // Excel writes a deleted input as row and column 0xFFFF (and, with one input, the
            // unused row as 0xFFFF too); with the old address it refused the file.
            if (registration.InputCellDeleted)
            {
                table.RowInputRow = table.ColInputRow = DeletedInput;
                if (registration.SecondInputCell is null)
                    table.RowInputCol = DeletedInput;
            }

            if (registration.SecondInputCellDeleted)
                table.RowInputCol = table.ColInputCol = DeletedInput;
            tables.Add(table);

            var token = new byte[4];
            LittleEndian.PutUShort(token, 0, firstRow);
            LittleEndian.PutUShort(token, 2, firstColumn);
            for (var row = body.Start.Row; row <= body.End.Row; row++)
            {
                var targetRow = target.GetRow((int)row - 1) ?? target.CreateRow((int)row - 1);
                for (var column = body.Start.Col; column <= body.End.Col; column++)
                {
                    var cell = (HSSFCell)(targetRow.GetCell((int)column - 1) ?? targetRow.CreateCell((int)column - 1));
                    var value = sheet.GetValue(row, column);
                    // NPOI turns an error, text or logical cell into a formula by reading it as a
                    // number, which fails (a table whose input was deleted holds #REF!; one whose
                    // formula cell holds text repeats it): start from a blank cell.
                    if (cell.CellType is not (CellType.Blank or CellType.Numeric or CellType.Formula))
                        cell.SetCellType(CellType.Blank);
                    cell.SetCellType(CellType.Formula);
                    ((FormulaRecordAggregate)cell.CellValueRecord).FormulaRecord.ParsedExpression =
                        [new TblPtg(new LittleEndianByteArrayInputStream(token))];
                    switch (value)
                    {
                        case NumberValue number: cell.SetCellValue(number.Value); break;
                        case DateTimeValue date: cell.SetCellValue(toSerial(date)); break;
                        case BoolValue boolean: cell.SetCellValue(boolean.Value); break;
                        case TextValue text: cell.SetCellValue(text.Value); break;
                        case ErrorValue error when FormulaError.ForString(error.Code) is { } code: cell.SetCellErrorValue(code); break;
                        default: cell.SetCellValue(0d); break;
                    }
                }
            }
        }

        return notSaved;
    }

    private static List<TableRecord>? TableList(HSSFSheet sheet) =>
        RowsAggregate?.GetValue(sheet.Sheet) is RowRecordsAggregate rows &&
        Manager?.GetValue(rows) is SharedValueManager manager
            ? TableRecords?.GetValue(manager) as List<TableRecord>
            : null;

    private static string Name(int row, int column) =>
        FreeX.Core.Model.CellAddress.NumberToColumnName((uint)column + 1) + (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed class TableCollector(List<TableRecord> tables) : RecordVisitor
    {
        public void VisitRecord(Record record)
        {
            if (record is TableRecord table)
                tables.Add(table);
        }
    }
}
