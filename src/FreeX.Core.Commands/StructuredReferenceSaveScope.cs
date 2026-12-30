using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// The Excel 97-2003 format has no structured references. Excel saves a formula such as
/// <c>=SUM(Sales[Qty])</c> or <c>=[@Qty]*2</c> as the cells it names (<c>=SUM(Sheet1!$B$2:$B$4)</c>,
/// <c>=Sheet1!$B3*2</c>), as Convert to Range does; FreeX's .xls writer could not parse them and
/// saved the cached value instead of the formula. For the length of a save this scope lowers every
/// structured reference in cell, conditional format, data validation and defined-name formulas to
/// A1 references, the same way <see cref="ConvertStructuredTableToRangeCommand"/> does, and disposing
/// it puts the formulas back. As in Excel, a this-row reference with no row to name (=Sales[@Qty]
/// below the table) is saved as #REF!, and a defined name as qualified absolute cells
/// (=SUM(Sheet1!$B$2:$B$3)).
/// </summary>
public sealed class StructuredReferenceSaveScope : IDisposable
{
    private readonly Workbook _workbook;
    private readonly Dictionary<CellAddress, string> _formulas = [];
    private readonly Dictionary<Guid, string?> _conditionalFormats = [];
    private readonly Dictionary<(Guid Id, int Slot), string?> _conditionalFormatThresholds = [];
    private readonly Dictionary<(Guid Id, int Slot), string?> _dataValidations = [];
    private readonly Dictionary<string, string> _namedFormulas = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Name, SheetId Sheet), string> _scopedNamedFormulas = [];

    private StructuredReferenceSaveScope(Workbook workbook) => _workbook = workbook;

    public static StructuredReferenceSaveScope LowerForLegacyFormat(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var scope = new StructuredReferenceSaveScope(workbook);
        try
        {
            ConvertToRangeStructuredReferenceLowering.LowerForLegacyFormat(scope.LowerAll);
        }
        catch
        {
            // Put back what was lowered before the failure: the open workbook must keep its
            // structured references whatever happens to the save.
            scope.Dispose();
            throw;
        }

        return scope;
    }

    private void LowerAll()
    {
        var workbook = _workbook;
        var scope = this;
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var table in sheet.StructuredTables.ToList())
            {
                // Each table's pass sees the text the passes before it left; only the first
                // (original) text of a formula is kept to restore.
                // Merged in finally, so a failure part way still restores what was lowered.
                var formulas = new Dictionary<CellAddress, string>();
                try
                {
                    ConvertToRangeStructuredReferenceLowering.LowerAllFormulas(workbook, sheet, table, formulas);
                }
                finally
                {
                    Merge(scope._formulas, formulas);
                }

                var conditionalFormats = new Dictionary<Guid, string?>();
                var thresholds = new Dictionary<(Guid Id, int Slot), string?>();
                var validations = new Dictionary<(Guid Id, int Slot), string?>();
                try
                {
                    ConvertToRangeStructuredReferenceLowering.LowerRuleFormulas(
                        workbook, sheet, table, conditionalFormats, thresholds, validations);
                }
                finally
                {
                    Merge(scope._conditionalFormats, conditionalFormats);
                    Merge(scope._conditionalFormatThresholds, thresholds);
                    Merge(scope._dataValidations, validations);
                }

                // Named formulas are recorded as they are lowered, so a failure here restores too.
                ConvertToRangeStructuredReferenceLowering.LowerNamedFormulas(
                    workbook, sheet, table, scope._namedFormulas, scope._scopedNamedFormulas);
            }
        }
    }

    public void Dispose()
    {
        RowColumnShiftHelpers.RestoreFormulas(_workbook, _formulas);
        RowColumnShiftHelpers.RestoreRuleFormulas(_workbook, _conditionalFormats, _conditionalFormatThresholds, _dataValidations);
        foreach (var (name, formula) in _namedFormulas)
            _workbook.NamedFormulas[name] = formula;
        foreach (var ((name, sheetId), formula) in _scopedNamedFormulas)
            _workbook.DefineNamedFormula(name, formula, sheetId);
        _namedFormulas.Clear();
        _scopedNamedFormulas.Clear();
        _formulas.Clear();
        _conditionalFormats.Clear();
        _conditionalFormatThresholds.Clear();
        _dataValidations.Clear();
    }

    private static void Merge<TKey, TValue>(Dictionary<TKey, TValue> into, Dictionary<TKey, TValue> from)
        where TKey : notnull
    {
        foreach (var (key, value) in from)
            into.TryAdd(key, value);
    }
}
