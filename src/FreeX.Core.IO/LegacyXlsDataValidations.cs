using System.Reflection;
using ModelCellAddress = FreeX.Core.Model.CellAddress;
using FreeX.Core.Model;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;
using NPOI.SS.Util;

namespace FreeX.Core.IO;

/// <summary>
/// Data validation in the Excel 97-2003 format: a DVAL record and one DV record for each rule.
/// <para>
/// A DV formula holds its relative references as offsets from the top-left cell of the rule's first
/// range, wrapped at 65,536 rows and 256 columns: Excel's =A10&gt;B12 on A11 is stored as
/// A65536&gt;B2. NPOI's reader shows those offsets as if they were addresses, and gives a number
/// such as 0.5 as no formula at all, and a list from cells without its "=", so the model got
/// =ISNUMBER(A1) for =ISNUMBER(A9), no limit for "at least 0.5", and a list whose only item was
/// the text "$H$1:$H$3". The records are read here instead.
/// </para>
/// <para>
/// The writer did not write validations: a workbook made in FreeX lost them, and a validation
/// added, changed, moved by an inserted row, or deleted in an opened .xls kept the file's version.
/// A sheet whose rules are as the file has them keeps its records untouched, so what the model does
/// not hold (such as the IME mode) stays. Excel 97-2003 has no validation that refers to another
/// sheet; Excel leaves those out of an .xls, and so does FreeX, with a warning.
/// </para>
/// </summary>
internal static class LegacyXlsDataValidations
{
    private const int MaxRows = 65536;
    private const int MaxColumns = 256;
    private const int MaxExplicitListLength = 255;

    // Excel's limits for the texts of a rule; a longer text made NPOI throw, and the save failed.
    private const int MaxTitleLength = 32;
    private const int MaxPromptLength = 255;
    private const int MaxErrorMessageLength = 225;

    private static readonly FieldInfo? TableField =
        typeof(InternalSheet).GetField("_dataValidityTable", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo? ListField =
        typeof(DataValidityTable).GetField("_validationList", BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>Reads the sheet's DV records into the model.</summary>
    public static void Load(HSSFWorkbook book, HSSFSheet source, Sheet sheet)
    {
        foreach (var record in Records(source))
        {
            try
            {
                if (ToModel(book, record, sheet.Id) is { } validation)
                    sheet.DataValidations.Add(validation);
            }
            catch (Exception exception) when (exception is FormulaParseException or InvalidOperationException
                                                  or ArgumentException or IndexOutOfRangeException or NotImplementedException)
            {
                // A rule whose formula NPOI cannot show is left out of the model; an unedited
                // sheet keeps its record, since its rules are then as the file has them.
            }
        }
    }

    /// <summary>
    /// Writes the sheet's rules over the records it has. Returns the rules left out because they
    /// refer to another sheet, those the format cannot hold otherwise (beyond row 65,536 or column
    /// IV, a list longer than 255 characters, or a formula the format cannot hold), and the rules
    /// kept with a title or message shortened to Excel's limit.
    /// </summary>
    public static (int OtherSheet, int NotSaved, int Shortened) Write(
        HSSFWorkbook book, int sheetIndex, Sheet sheet, HSSFSheet target, Func<string, string> toBiffFormula)
    {
        if (TableField is null || ListField is null)
            return (0, sheet.DataValidations.Count, 0);
        var existing = TableField.GetValue(target.Sheet) as DataValidityTable;
        if (existing is null && sheet.DataValidations.Count == 0)
            return (0, 0, 0);
        var table = existing ?? target.Sheet.GetOrCreateDataValidityTable();
        if (ListField.GetValue(table) is not List<DVRecord> list)
            return (0, sheet.DataValidations.Count, 0);
        list.Clear();

        var otherSheet = 0;
        var notSaved = 0;
        var shortened = 0;
        foreach (var validation in sheet.DataValidations)
        {
            (DVRecord? Record, bool OtherSheet, bool Shortened) built;
            try
            {
                built = ToRecord(book, sheetIndex, validation, toBiffFormula);
            }
            catch (Exception)
            {
                // Whatever a rule cannot be built for leaves out only that rule, with the
                // warning; it never fails the save.
                built = (null, false, false);
            }

            switch (built)
            {
                case { Record: { } record }:
                    table.AddDataValidation(record);
                    if (built.Shortened)
                        shortened++;
                    break;
                case { OtherSheet: true }:
                    otherSheet++;
                    break;
                default:
                    notSaved++;
                    break;
            }
        }
        return (otherSheet, notSaved, shortened);
    }

    // Cuts a text to the limit without splitting a surrogate pair.
    private static string? Clip(string? text, int limit, ref bool shortened)
    {
        if (text is null || text.Length <= limit)
            return text;
        shortened = true;
        var length = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..length];
    }

    private static IReadOnlyList<DVRecord> Records(HSSFSheet sheet) =>
        TableField?.GetValue(sheet.Sheet) is DataValidityTable table && ListField?.GetValue(table) is List<DVRecord> list
            ? list.ToList()
            : [];

    private static DataValidation? ToModel(HSSFWorkbook book, DVRecord record, SheetId sheetId)
    {
        var regions = record.CellRangeAddress?.CellRangeAddresses;
        if (regions is null || regions.Length == 0)
            return null;
        var anchor = (Row: regions[0].FirstRow, Col: regions[0].FirstColumn);
        var validation = new DataValidation
        {
            AppliesTo = ToGridRange(regions[0], sheetId),
            Type = ToType(record.DataType),
            Operator = ToOperator(record.ConditionOperator),
            AllowBlank = record.EmptyCellAllowed,
            ShowDropdown = !record.SuppressDropdownArrow,
            AlertStyle = record.ErrorStyle switch { 1 => DvAlertStyle.Warning, 2 => DvAlertStyle.Information, _ => DvAlertStyle.Stop },
            ShowInputMessage = record.ShowPromptOnCellSelected,
            ShowErrorMessage = record.ShowErrorOnInvalidValue,
            PromptTitle = Text(record.PromptTitle),
            PromptMessage = Text(record.PromptText),
            ErrorTitle = Text(record.ErrorTitle),
            ErrorMessage = Text(record.ErrorText),
        };
        foreach (var region in regions.Skip(1))
            validation.AdditionalRanges.Add(ToGridRange(region, sheetId));

        if (validation.Type == DvType.List && record.ListExplicitFormula &&
            record.Formula1 is [StringPtg list])
        {
            validation.Formula1 = list.Value.Replace('\0', ',');
        }
        else
        {
            validation.Formula1 = FormulaText(book, record.Formula1, anchor);
            validation.Formula2 = FormulaText(book, record.Formula2, anchor);
            // A list from cells or a formula is "=..." in the model, as in .xlsx; an inline list is not.
            if (validation.Type == DvType.List && validation.Formula1 is { } source)
                validation.Formula1 = "=" + source;
        }
        return validation;
    }

    private static (DVRecord? Record, bool OtherSheet, bool Shortened) ToRecord(
        HSSFWorkbook book, int sheetIndex, DataValidation validation, Func<string, string> toBiffFormula)
    {
        if (validation.IsX14)
            return (null, true, false);
        var regions = new CellRangeAddressList();
        foreach (var range in new[] { validation.AppliesTo }.Concat(validation.AdditionalRanges))
        {
            if (range.Start.Row is 0 or > MaxRows || range.Start.Col is 0 or > MaxColumns)
                continue;
            regions.AddCellRangeAddress(new CellRangeAddress(
                (int)range.Start.Row - 1, (int)Math.Min(range.End.Row, MaxRows) - 1,
                (int)range.Start.Col - 1, (int)Math.Min(range.End.Col, MaxColumns) - 1));
        }
        if (regions.CountRanges() == 0)
            return (null, false, false);
        var anchor = (Row: (int)validation.AppliesTo.Start.Row - 1, Col: (int)validation.AppliesTo.Start.Col - 1);

        Ptg[]? formula1;
        Ptg[]? formula2 = null;
        var explicitList = false;
        try
        {
            if (validation.Type == DvType.List && validation.Formula1 is { } source && !source.TrimStart().StartsWith('='))
            {
                if (source.Length > MaxExplicitListLength)
                    return (null, false, false);
                formula1 = [new StringPtg(source.Replace(',', '\0'))];
                explicitList = true;
            }
            else
            {
                var type = validation.Type == DvType.List ? FormulaType.DataValidationList : FormulaType.Cell;
                formula1 = Parse(book, validation.Formula1, type, sheetIndex, anchor, toBiffFormula);
                formula2 = UsesSecondFormula(validation) ? Parse(book, validation.Formula2, type, sheetIndex, anchor, toBiffFormula) : null;
            }
        }
        catch (Exception exception) when (exception is FormulaParseException or InvalidOperationException
                                              or ArgumentException or NotImplementedException)
        {
            return (null, false, false);
        }
        if (ReferencesOtherSheets(formula1) || ReferencesOtherSheets(formula2))
            return (null, true, false);
        if (HasTokensExcelRefuses(formula1) || HasTokensExcelRefuses(formula2))
            return (null, false, false);

        var shortened = false;
        var promptTitle = Clip(validation.PromptTitle, MaxTitleLength, ref shortened);
        var promptMessage = Clip(validation.PromptMessage, MaxPromptLength, ref shortened);
        var errorTitle = Clip(validation.ErrorTitle, MaxTitleLength, ref shortened);
        var errorMessage = Clip(validation.ErrorMessage, MaxErrorMessageLength, ref shortened);

        return (new DVRecord(
            ToBiffType(validation.Type),
            ToBiffOperator(validation.Operator),
            validation.AlertStyle switch { DvAlertStyle.Warning => 1, DvAlertStyle.Information => 2, _ => 0 },
            validation.AllowBlank,
            !validation.ShowDropdown,
            explicitList,
            validation.ShowInputMessage,
            promptTitle,
            promptMessage,
            validation.ShowErrorMessage,
            errorTitle,
            errorMessage,
            formula1,
            formula2,
            regions), false, shortened);
    }

    private static bool UsesSecondFormula(DataValidation validation) =>
        validation.Type is DvType.WholeNumber or DvType.Decimal or DvType.Date or DvType.Time or DvType.TextLength &&
        validation.Operator is DvOperator.Between or DvOperator.NotBetween;

    private static Ptg[]? Parse(
        HSSFWorkbook book, string? text, FormulaType type, int sheetIndex, (int Row, int Col) anchor, Func<string, string> toBiffFormula)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        // As for a cell: a function newer than the format is called through a hidden name, as
        // Excel does (_xlfn.IFERROR); NPOI's add-in call showed in Excel but never applied.
        var ptgs = HSSFFormulaParser.Parse(toBiffFormula(text.Trim()), book, type, sheetIndex);
        // A range passed to such a function is a reference, as Excel writes it.
        ExcelNamedCallArguments.UseReferenceClass(ptgs);
        return Relocate(ptgs, -anchor.Row, -anchor.Col);
    }

    private static string? FormulaText(HSSFWorkbook book, Ptg[]? ptgs, (int Row, int Col) anchor) =>
        ptgs is null || ptgs.Length == 0
            ? null
            // A function newer than the format reads as Excel shows it (IFERROR, not _xlfn.IFERROR).
            : XlsxClosedXmlCellMapper.RemoveFormulaPrefixes(HSSFFormulaParser.ToFormulaString(book, Relocate(ptgs, anchor.Row, anchor.Col)));

    // Moves the relative parts of each reference by the given rows and columns, wrapping as the
    // format does; the absolute parts stay. Works on copies, so the file's records are untouched.
    private static Ptg[] Relocate(Ptg[] ptgs, int rows, int cols)
    {
        var moved = new Ptg[ptgs.Length];
        for (var index = 0; index < ptgs.Length; index++)
        {
            var ptg = (Ptg)ptgs[index].Clone();
            switch (ptg)
            {
                case RefPtgBase reference:
                    if (reference.IsRowRelative)
                        reference.Row = Wrap(reference.Row + rows, MaxRows);
                    if (reference.IsColRelative)
                        reference.Column = Wrap(reference.Column + cols, MaxColumns);
                    break;
                case AreaPtgBase area:
                    if (area.IsFirstRowRelative)
                        area.FirstRow = Wrap(area.FirstRow + rows, MaxRows);
                    if (area.IsLastRowRelative)
                        area.LastRow = Wrap(area.LastRow + rows, MaxRows);
                    if (area.IsFirstColRelative)
                        area.FirstColumn = Wrap(area.FirstColumn + cols, MaxColumns);
                    if (area.IsLastColRelative)
                        area.LastColumn = Wrap(area.LastColumn + cols, MaxColumns);
                    break;
            }
            moved[index] = ptg;
        }
        return moved;
    }

    private static int Wrap(int value, int size) => ((value % size) + size) % size;

    // Excel refuses the whole file ("Office has detected a problem with this file") for an array
    // constant or a union in a validation or a conditional format, as its own dialogs refuse them
    // and intersections. Checked in Excel 365.
    internal static bool HasTokensExcelRefuses(Ptg[]? ptgs) =>
        ptgs is not null && ptgs.Any(ptg => ptg is ArrayPtg or UnionPtg or IntersectionPtg or MemFuncPtg or MemAreaPtg or MemErrPtg);

    private static bool ReferencesOtherSheets(Ptg[]? ptgs) =>
        ptgs is not null && ptgs.Any(ptg => ptg is Ref3DPtg or Area3DPtg or DeletedRef3DPtg or DeletedArea3DPtg);

    private static string? Text(string? value) =>
        string.IsNullOrEmpty(value) || value == "\0" ? null : value;

    private static GridRange ToGridRange(CellRangeAddressBase range, SheetId sheetId) =>
        new(
            new ModelCellAddress(sheetId, (uint)range.FirstRow + 1, (uint)range.FirstColumn + 1),
            new ModelCellAddress(sheetId, (uint)range.LastRow + 1, (uint)range.LastColumn + 1));

    private static DvType ToType(int type) => type switch
    {
        1 => DvType.WholeNumber,
        2 => DvType.Decimal,
        3 => DvType.List,
        4 => DvType.Date,
        5 => DvType.Time,
        6 => DvType.TextLength,
        7 => DvType.Custom,
        _ => DvType.Any,
    };

    private static int ToBiffType(DvType type) => type switch
    {
        DvType.WholeNumber => 1,
        DvType.Decimal => 2,
        DvType.List => 3,
        DvType.Date => 4,
        DvType.Time => 5,
        DvType.TextLength => 6,
        DvType.Custom => 7,
        _ => 0,
    };

    private static DvOperator ToOperator(int op) => op switch
    {
        1 => DvOperator.NotBetween,
        2 => DvOperator.Equal,
        3 => DvOperator.NotEqual,
        4 => DvOperator.GreaterThan,
        5 => DvOperator.LessThan,
        6 => DvOperator.GreaterThanOrEqual,
        7 => DvOperator.LessThanOrEqual,
        _ => DvOperator.Between,
    };

    private static int ToBiffOperator(DvOperator op) => op switch
    {
        DvOperator.NotBetween => 1,
        DvOperator.Equal => 2,
        DvOperator.NotEqual => 3,
        DvOperator.GreaterThan => 4,
        DvOperator.LessThan => 5,
        DvOperator.GreaterThanOrEqual => 6,
        DvOperator.LessThanOrEqual => 7,
        _ => 0,
    };
}
