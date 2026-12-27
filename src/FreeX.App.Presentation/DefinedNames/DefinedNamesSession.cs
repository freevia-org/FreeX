using FreeX.App.Presentation.NamedRanges;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DefinedNames;

public sealed record DefinedNameDraftValidation(
    DefinedNameValidationResult Name,
    DefinedNameDraft.RefersToValidationResult RefersTo)
{
    public bool IsValid => Name.IsValid && RefersTo.IsValid;
}

public sealed record DefinedNameCommandPlan(
    DefinedNameDraft Draft,
    DefinedNameDraftValidation Validation,
    IWorkbookCommand? Command)
{
    public bool IsValid => Validation.IsValid && Command is not null;
}

/// <summary>
/// Portable application session for Name Manager and Define Name workflows. It owns workbook projection,
/// scope identity, previews, validation, duplicate detection, and command construction. Renderers retain
/// controls, binding, focus, dialog lifetime, native messages, command execution, and visual refreshes.
/// </summary>
public sealed class DefinedNamesSession
{
    private const int MaxRangePreviewCells = 25;

    private readonly Workbook _workbook;
    private readonly SheetId? _defaultSheetId;

    public DefinedNamesSession(Workbook workbook, SheetId? defaultSheetId = null)
    {
        _workbook = workbook ?? throw new ArgumentNullException(nameof(workbook));
        _defaultSheetId = defaultSheetId is { } candidate && workbook.GetSheet(candidate) is not null
            ? candidate
            : workbook.Sheets.FirstOrDefault()?.Id;
    }

    public IReadOnlyList<DefinedNameScope> ScopeChoices
    {
        get
        {
            var scopes = new List<DefinedNameScope> { DefinedNameScope.Workbook };
            scopes.AddRange(_workbook.Sheets.Select(sheet => DefinedNameScope.ForSheet(sheet.Id, sheet.Name)));
            return scopes;
        }
    }

    public DefinedNameScope GetScope(SheetId? sheetId)
    {
        if (sheetId is null)
            return DefinedNameScope.Workbook;

        var sheet = _workbook.GetSheet(sheetId.Value);
        return DefinedNameScope.ForSheet(sheetId.Value, sheet?.Name ?? "Worksheet");
    }

    public int FindScopeIndex(DefinedNameScope? scope)
    {
        if (scope is null)
            return 0;

        var choices = ScopeChoices;
        for (var index = 0; index < choices.Count; index++)
        {
            if (choices[index].HasSameIdentity(scope.Value))
                return index;
        }

        return 0;
    }

    public IReadOnlyList<DefinedNameRow> BuildRows()
    {
        var rows = new List<DefinedNameRow>();
        var evaluator = new FormulaEvaluator();

        foreach (var (name, range) in _workbook.NamedRanges)
        {
            _workbook.TryGetNamedRangeMetadata(name, out var metadata);
            var refersTo = FormatRefersTo(range);
            rows.Add(DefinedNameListProjector.CreateRow(
                name,
                DefinedNameScope.Workbook,
                refersTo,
                FormatRangeValue(range),
                metadata?.Comment ?? ""));
        }

        foreach (var ((name, sheetId), range) in _workbook.ScopedNamedRanges)
        {
            _workbook.TryGetScopedNamedRangeMetadata(name, sheetId, out var metadata);
            var scope = GetScope(sheetId);
            var refersTo = FormatRefersTo(range);
            rows.Add(DefinedNameListProjector.CreateRow(
                name,
                scope,
                refersTo,
                FormatRangeValue(range),
                metadata.Comment ?? ""));
        }

        foreach (var (name, formulaText) in _workbook.NamedFormulas)
        {
            _workbook.TryGetNamedRangeMetadata(name, out var metadata);
            rows.Add(DefinedNameListProjector.CreateRow(
                name,
                DefinedNameScope.Workbook,
                "=" + formulaText,
                FormatFormulaValue(evaluator, formulaText, null),
                metadata?.Comment ?? ""));
        }

        foreach (var ((name, sheetId), formulaText) in _workbook.ScopedNamedFormulas)
        {
            _workbook.TryGetScopedNamedRangeMetadata(name, sheetId, out var metadata);
            rows.Add(DefinedNameListProjector.CreateRow(
                name,
                GetScope(sheetId),
                "=" + formulaText,
                FormatFormulaValue(evaluator, formulaText, sheetId),
                metadata.Comment ?? ""));
        }

        return rows;
    }

    public IReadOnlyList<DefinedNameRow> ProjectRows(
        DefinedNameFilter filter = DefinedNameFilter.All,
        DefinedNameSortColumn sortColumn = DefinedNameSortColumn.Name,
        bool descending = false) =>
        ProjectRows(BuildRows(), filter, sortColumn, descending);

    public IReadOnlyList<DefinedNameRow> ProjectRows(
        IEnumerable<DefinedNameRow> rows,
        DefinedNameFilter filter = DefinedNameFilter.All,
        DefinedNameSortColumn sortColumn = DefinedNameSortColumn.Name,
        bool descending = false) =>
        DefinedNameListProjector.Project(rows, filter, sortColumn, descending);

    public DefinedNameValidationResult ValidateName(
        string? name,
        DefinedNameScope scope,
        DefinedNameIdentity? original = null)
    {
        var originalName = original is { } identity && identity.Scope.HasSameIdentity(scope)
            ? identity.Name
            : null;
        return DefinedNameValidator.Validate(
            name?.Trim(),
            ExistingNamesInScope(scope),
            originalName);
    }

    public DefinedNameValidationResult ValidateNameStructure(string? name)
    {
        var normalized = name?.Trim();
        var validation = DefinedNameValidator.Validate(normalized);
        return validation.IsValid && ExistingTableNames().Any(tableName =>
                string.Equals(tableName, normalized, StringComparison.OrdinalIgnoreCase))
            ? DefinedNameValidationResult.Fail(DefinedNameError.Duplicate)
            : validation;
    }

    public DefinedNameDraft.RefersToValidationResult ValidateRefersTo(string? refersTo) =>
        DefinedNameDraft.ValidateRefersTo(refersTo?.Trim());

    public DefinedNameDraftValidation ValidateDraft(
        DefinedNameDraft draft,
        DefinedNameIdentity? original = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var normalized = Normalize(draft);
        return new(
            ValidateName(normalized.Name, normalized.Scope, original),
            ValidateRefersTo(normalized.RefersTo));
    }

    public DefinedNameCommandPlan PlanSave(
        DefinedNameDraft draft,
        DefinedNameIdentity? original = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var normalized = Normalize(draft);
        var validation = ValidateDraft(normalized, original);
        if (!validation.IsValid)
            return new DefinedNameCommandPlan(normalized, validation, null);

        var isSameEntry = original is { } identity
            && string.Equals(identity.Name, normalized.Name, StringComparison.OrdinalIgnoreCase)
            && identity.Scope.HasSameIdentity(normalized.Scope);
        var isRename = original is { } originalIdentity
            && !string.Equals(originalIdentity.Name, normalized.Name, StringComparison.Ordinal)
            && originalIdentity.Scope.HasSameIdentity(normalized.Scope);
        var isRange = TryParseRange(normalized.RefersTo, out var range)
            && !IsExplicitRelativeAddress(normalized.RefersTo);
        var currentlyRange = isSameEntry && IsRangeEntry(normalized.Name, normalized.Scope);

        IWorkbookCommand command;
        if (isRange)
        {
            var define = BuildRangeCommand(normalized, range, allowRedefine: isSameEntry);
            command = isSameEntry && !currentlyRange
                ? BuildKindChangeCommand(normalized.Name, normalized.Scope, define)
                : define;
        }
        else
        {
            var define = BuildFormulaCommand(
                normalized,
                isRename
                    ? text => RenameDefinedNameCommand.RewriteOwnDefinition(
                        _workbook, original!.Value.Name, normalized.Name, original.Value.Scope.SheetId, text)
                    : null);
            command = isSameEntry && currentlyRange
                ? BuildKindChangeCommand(normalized.Name, normalized.Scope, define)
                : define;
        }

        if (isRename)
            command = new RenameDefinedNameCommand(original!.Value.Name, normalized.Name, original.Value.Scope.SheetId, command);

        return new DefinedNameCommandPlan(normalized, validation, command);
    }

    public RemoveNamedRangeCommand BuildDeleteCommand(DefinedNameRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return BuildDeleteCommand(row.Identity);
    }

    public RemoveNamedRangeCommand BuildDeleteCommand(DefinedNameIdentity identity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.Name);
        return new RemoveNamedRangeCommand(identity.Name, identity.Scope.SheetId);
    }

    public IReadOnlyList<DefineNamedRangeCommand> BuildCreateCommands(
        IEnumerable<PlannedDefinedName> plannedNames)
    {
        ArgumentNullException.ThrowIfNull(plannedNames);
        return plannedNames
            .Select(planned => new DefineNamedRangeCommand(
                planned.Name,
                planned.Range,
                NamedRangeMetadata.WorkbookScope,
                allowRedefine: false))
            .ToList();
    }

    public IReadOnlyList<PlannedDefinedName> PlanCreateNamesFromSelection(
        GridRange selection,
        CreateNamesFromSelectionOptions options,
        Func<CellAddress, string?> readLabel) =>
        CreateNamesFromSelectionPlanner.Plan(
            selection,
            options,
            readLabel,
            ExistingNamesInScope(DefinedNameScope.Workbook));

    public string FormatRefersTo(GridRange range)
    {
        var sheetName = _workbook.GetSheet(range.Start.Sheet)?.Name ?? "Sheet1";
        return $"{SheetNameFormatter.QuoteIfNeeded(sheetName)}!{range.Start.ToA1()}:{range.End.ToA1()}";
    }

    private static DefinedNameDraft Normalize(DefinedNameDraft draft) =>
        draft with
        {
            Name = draft.Name.Trim(),
            RefersTo = draft.RefersTo.Trim(),
            Comment = draft.Comment?.Trim() ?? ""
        };

    private IEnumerable<string> ExistingNamesInScope(DefinedNameScope scope)
    {
        if (scope.IsWorkbook)
        {
            return _workbook.NamedRanges.Keys
                .Concat(_workbook.NamedFormulas.Keys)
                .Concat(ExistingTableNames());
        }

        if (scope.SheetId is not { } sheetId)
            return ExistingTableNames();

        return _workbook.ScopedNamedRanges.Keys
            .Where(key => key.Sheet.Equals(sheetId))
            .Select(key => key.Name)
            .Concat(_workbook.ScopedNamedFormulas.Keys
                .Where(key => key.Sheet.Equals(sheetId))
                .Select(key => key.Name))
            .Concat(ExistingTableNames());
    }

    private IEnumerable<string> ExistingTableNames() =>
        DefinedNameIdentifierCatalog.GetTableNames(_workbook);

    /// <summary>
    /// True for a typed "=Sheet1!B1"-style refers-to whose address has a relative (non-$) component.
    /// Excel evaluates such a name relative to the cell that uses it, so it must be stored as a named
    /// formula (re-anchored per using cell by the evaluator) instead of being frozen into an absolute
    /// range. The dialogs seed and display range names WITHOUT a leading '=' (and without '$'), which
    /// keeps meaning "this exact range"; only text the user wrote with '=' is treated as relative.
    /// </summary>
    internal static bool IsExplicitRelativeAddress(string refersTo)
    {
        var text = refersTo.Trim();
        if (!text.StartsWith('='))
            return false;

        text = text[1..].Trim();
        var bang = text.LastIndexOf('!');
        var address = (bang >= 0 ? text[(bang + 1)..] : text).Trim();
        if (!AddressShapePattern.IsMatch(address))
            return false;

        foreach (var bound in address.Split(':'))
        {
            if (!FullyAbsoluteBoundPattern.IsMatch(bound))
                return true;
        }

        return false;
    }

    private static readonly System.Text.RegularExpressions.Regex AddressShapePattern = new(
        @"^(\$?[A-Za-z]{1,3}\$?\d{1,7}(:\$?[A-Za-z]{1,3}\$?\d{1,7})?|\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}|\$?\d{1,7}:\$?\d{1,7})$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex FullyAbsoluteBoundPattern = new(
        @"^(\$[A-Za-z]{1,3}\$\d{1,7}|\$[A-Za-z]{1,3}|\$\d{1,7})$",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    public bool TryParseRange(string text, out GridRange range)
    {
        if (_defaultSheetId is not { } defaultSheetId)
        {
            range = default;
            return false;
        }

        return NamedRangeInputParser.TryParseRange(_workbook, defaultSheetId, text, out range);
    }

    private bool IsRangeEntry(string name, DefinedNameScope scope) =>
        scope.SheetId is { } sheetId
            ? _workbook.ScopedNamedRanges.ContainsKey((name, sheetId))
            : _workbook.NamedRanges.ContainsKey(name);

    private static DefineNamedRangeCommand BuildRangeCommand(
        DefinedNameDraft draft,
        GridRange range,
        bool allowRedefine) =>
        new(
            draft.Name,
            range,
            new NamedRangeMetadata(draft.Scope.Label, draft.Comment),
            draft.Scope.SheetId,
            allowRedefine);

    private static DefineNamedFormulaCommand BuildFormulaCommand(
        DefinedNameDraft draft, Func<string, string>? rewriteText = null)
    {
        var formulaText = draft.RefersTo.StartsWith('=')
            ? draft.RefersTo[1..].Trim()
            : draft.RefersTo;
        return new DefineNamedFormulaCommand(
            draft.Name,
            rewriteText?.Invoke(formulaText) ?? formulaText,
            draft.Scope.SheetId,
            new NamedRangeMetadata(draft.Scope.Label, draft.Comment));
    }

    private static CompositeWorkbookCommand BuildKindChangeCommand(
        string name,
        DefinedNameScope scope,
        IWorkbookCommand define) =>
        new(
            $"Update Defined Name '{name}'",
            [new RemoveNamedRangeCommand(name, scope.SheetId), define]);

    private string FormatRangeValue(GridRange range)
    {
        if (_workbook.GetSheet(range.Start.Sheet) is not { } sheet)
            return FormatRefersTo(range);

        var rowCount = checked((int)(range.End.Row - range.Start.Row + 1));
        var colCount = checked((int)(range.End.Col - range.Start.Col + 1));
        if (rowCount == 1 && colCount == 1)
            return SpreadsheetDisplayFormatter.FormatScalarValue(
                sheet.GetValue(range.Start),
                SpreadsheetScalarFormatProfile.InvariantContent);

        if ((long)rowCount * colCount > MaxRangePreviewCells)
            return FormatRefersTo(range);

        var rowTexts = new List<string>(rowCount);
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            var cellTexts = new List<string>(colCount);
            for (var col = range.Start.Col; col <= range.End.Col; col++)
                cellTexts.Add(SpreadsheetDisplayFormatter.FormatScalarValue(
                    sheet.GetValue(row, col),
                    SpreadsheetScalarFormatProfile.InvariantContent));
            rowTexts.Add(string.Join(",", cellTexts));
        }

        return "{" + string.Join(";", rowTexts) + "}";
    }

    private string FormatFormulaValue(FormulaEvaluator evaluator, string formulaText, SheetId? scopeSheetId)
    {
        var sheet = (scopeSheetId is { } sheetId ? _workbook.GetSheet(sheetId) : null)
            ?? _workbook.Sheets.FirstOrDefault();
        return sheet is null
            ? formulaText
            : SpreadsheetDisplayFormatter.FormatScalarValue(
                evaluator.Evaluate(formulaText, sheet, _workbook),
                SpreadsheetScalarFormatProfile.InvariantContent);
    }
}
