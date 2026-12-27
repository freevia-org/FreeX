using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Renames an existing defined name in its current scope, updating formula text before moving
/// the definition so the operation is atomic and undoable. References are rewritten in cells,
/// other defined formulas, conditional formatting/data validation rules, and chart source text.
/// </summary>
public sealed class RenameDefinedNameCommand : IWorkbookCommand, IAffectedCellsCommand, IWholeWorkbookRecalcCommand
{
    private readonly string _oldName;
    private readonly string _newName;
    private readonly SheetId? _scopeSheetId;
    private readonly IWorkbookCommand _newDefinition;
    private readonly RemoveNamedRangeCommand _removeOld;
    private readonly Dictionary<CellAddress, string> _formulaSnapshot = [];
    private readonly Dictionary<string, string> _namedFormulaSnapshot = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Name, SheetId Sheet), string> _scopedNamedFormulaSnapshot = [];
    private readonly Dictionary<Guid, string?> _conditionalFormatSnapshot = [];
    private readonly Dictionary<(Guid Id, int Slot), string?> _conditionalThresholdSnapshot = [];
    private readonly Dictionary<(Guid Id, int Slot), string?> _validationSnapshot = [];
    private List<RowColumnShiftHelpers.ChartVerbatimWorkbookSnapshot>? _chartSnapshot;
    private bool _oldDefinitionRemoved;
    private bool _newDefinitionApplied;

    public string Label => $"Rename Defined Name '{_oldName}' to '{_newName}'";

    public IReadOnlyList<CellAddress> AffectedCells => _formulaSnapshot.Keys.ToArray();

    public RenameDefinedNameCommand(
        string oldName,
        string newName,
        SheetId? scopeSheetId,
        IWorkbookCommand newDefinition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        ArgumentNullException.ThrowIfNull(newDefinition);
        _oldName = oldName;
        _newName = newName;
        _scopeSheetId = scopeSheetId;
        _newDefinition = newDefinition;
        _removeOld = new RemoveNamedRangeCommand(oldName, scopeSheetId);
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (CommandGuards.RejectIfWorkbookStructureProtected(ctx.Workbook) is { } protectedOutcome)
            return protectedOutcome;
        if (ctx.Workbook.ValidateNamedRangeName(_newName) is { } nameError)
            return new CommandOutcome(false, nameError);
        if (_scopeSheetId is { } scopeSheetId && ctx.Workbook.GetSheet(scopeSheetId) is null)
            return new CommandOutcome(false, "The worksheet scope for this defined name no longer exists.");
        if (!DefinitionExists(ctx.Workbook, _oldName, _scopeSheetId))
            return new CommandOutcome(false, $"The defined name '{_oldName}' no longer exists.");

        ResetSnapshots();
        var op = BuildOperation(ctx.Workbook, _oldName, _newName, _scopeSheetId);

        try
        {
            RowColumnShiftHelpers.RewriteAllFormulas(ctx.Workbook, op, _formulaSnapshot);
            RowColumnShiftHelpers.RewriteNamedFormulas(
                ctx.Workbook, op, _namedFormulaSnapshot, _scopedNamedFormulaSnapshot);
            RowColumnShiftHelpers.RewriteRuleFormulas(
                ctx.Workbook, op, _conditionalFormatSnapshot, _conditionalThresholdSnapshot, _validationSnapshot);
            _chartSnapshot = RowColumnShiftHelpers.CaptureChartVerbatimFormulas(ctx.Workbook);
            RowColumnShiftHelpers.RewriteChartVerbatimFormulas(ctx.Workbook, op);

            var removed = _removeOld.Apply(ctx);
            if (!removed.Success)
            {
                RestoreFormulaReferences(ctx.Workbook);
                return removed;
            }
            _oldDefinitionRemoved = !removed.IsNoOp;

            var defined = _newDefinition.Apply(ctx);
            if (!defined.Success)
            {
                if (_oldDefinitionRemoved)
                    _removeOld.Revert(ctx);
                _oldDefinitionRemoved = false;
                RestoreFormulaReferences(ctx.Workbook);
                return defined;
            }
            _newDefinitionApplied = !defined.IsNoOp;

            return new CommandOutcome(true, AffectedCells: AffectedCells);
        }
        catch (Exception ex)
        {
            if (_newDefinitionApplied)
                _newDefinition.Revert(ctx);
            if (_oldDefinitionRemoved)
                _removeOld.Revert(ctx);
            _newDefinitionApplied = false;
            _oldDefinitionRemoved = false;
            RestoreFormulaReferences(ctx.Workbook);
            return new CommandOutcome(false, ex.Message);
        }
    }

    public void Revert(ICommandContext ctx)
    {
        if (_newDefinitionApplied)
            _newDefinition.Revert(ctx);
        if (_oldDefinitionRemoved)
            _removeOld.Revert(ctx);
        _newDefinitionApplied = false;
        _oldDefinitionRemoved = false;
        RestoreFormulaReferences(ctx.Workbook);
    }

    /// <summary>
    /// Points a name's own references to itself (a recursive LAMBDA) at its new name. The definition
    /// text comes from the caller, so rewriting the workbook's stored formulas does not cover it.
    /// </summary>
    public static string RewriteOwnDefinition(
        Workbook workbook, string oldName, string newName, SheetId? scopeSheetId, string formulaText)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var op = BuildOperation(workbook, oldName, newName, scopeSheetId);
        // An empty host sheet keeps an unqualified self-reference from matching a sheet-level shadow.
        return FormulaRewriter.Rewrite(formulaText, op, op.ScopeSheetName ?? string.Empty) ?? formulaText;
    }

    private static RenameDefinedNameOp BuildOperation(
        Workbook workbook, string oldName, string newName, SheetId? scopeSheetId)
    {
        if (scopeSheetId is { } localSheetId)
            return new RenameDefinedNameOp(oldName, newName, workbook.GetSheet(localSheetId)?.Name);

        var shadowedSheetIds = workbook.ScopedNamedRanges.Keys
            .Where(key => string.Equals(key.Name, oldName, StringComparison.OrdinalIgnoreCase))
            .Select(key => key.Sheet)
            .Concat(workbook.ScopedNamedFormulas.Keys
                .Where(key => string.Equals(key.Name, oldName, StringComparison.OrdinalIgnoreCase))
                .Select(key => key.Sheet))
            .Distinct()
            .ToHashSet();
        var shadowedSheetNames = workbook.Sheets
            .Where(sheet => shadowedSheetIds.Contains(sheet.Id))
            .Select(sheet => sheet.Name)
            .ToArray();
        return new RenameDefinedNameOp(oldName, newName, ShadowedSheetNames: shadowedSheetNames);
    }

    private void RestoreFormulaReferences(Workbook workbook)
    {
        RowColumnShiftHelpers.RestoreFormulas(workbook, _formulaSnapshot);
        RowColumnShiftHelpers.RestoreNamedFormulas(workbook, _namedFormulaSnapshot, _scopedNamedFormulaSnapshot);
        RowColumnShiftHelpers.RestoreRuleFormulas(
            workbook, _conditionalFormatSnapshot, _conditionalThresholdSnapshot, _validationSnapshot);
        RowColumnShiftHelpers.RestoreChartVerbatimFormulas(workbook, _chartSnapshot);
        if (_conditionalFormatSnapshot.Count > 0 || _conditionalThresholdSnapshot.Count > 0)
            foreach (var sheet in workbook.Sheets)
                sheet.ConditionalFormats.NotifyRulesChanged();
        ResetSnapshots();
    }

    private void ResetSnapshots()
    {
        _formulaSnapshot.Clear();
        _namedFormulaSnapshot.Clear();
        _scopedNamedFormulaSnapshot.Clear();
        _conditionalFormatSnapshot.Clear();
        _conditionalThresholdSnapshot.Clear();
        _validationSnapshot.Clear();
        _chartSnapshot = null;
        _oldDefinitionRemoved = false;
        _newDefinitionApplied = false;
    }

    private static bool DefinitionExists(Workbook workbook, string name, SheetId? scopeSheetId) => scopeSheetId is { } sheetId
        ? workbook.ScopedNamedRanges.Keys.Any(key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase) && key.Sheet == sheetId)
            || workbook.ScopedNamedFormulas.Keys.Any(key => string.Equals(key.Name, name, StringComparison.OrdinalIgnoreCase) && key.Sheet == sheetId)
        : workbook.NamedRanges.Keys.Any(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            || workbook.NamedFormulas.Keys.Any(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
}
