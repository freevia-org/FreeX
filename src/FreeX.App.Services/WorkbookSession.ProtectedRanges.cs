using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using FreeX.App.Presentation.TextToColumns;
using FreeX.App.Presentation.Consolidate;

namespace FreeX.App.Services;

public sealed partial class WorkbookSession
{
    /// <summary>Requests a range password from the host. A null result cancels the edit.</summary>
    public Func<Sheet, GridRange, string?>? AllowEditRangePasswordResolver { get; set; }

    private WorkbookCellEditResult? AuthorizeGoalSeek(GoalSeekRequest request)
    {
        var cell = request.ChangingCell;
        if (cell.Row is < 1 or > CellAddress.MaxRow || cell.Col is < 1 or > CellAddress.MaxCol ||
            request.SetCell.Row is < 1 or > CellAddress.MaxRow || request.SetCell.Col is < 1 or > CellAddress.MaxCol ||
            !double.IsFinite(request.TargetValue) || cell == request.SetCell ||
            Workbook.GetSheet(cell.Sheet) is not { } sheet ||
            Workbook.GetSheet(request.SetCell.Sheet)?.GetCell(request.SetCell)?.FormulaText is not { Length: > 0 } ||
            sheet.GetCell(cell)?.FormulaText is { Length: > 0 })
            return null;
        return AuthorizeProtectedEdit([new GridRange(cell, cell)], grouped: false);
    }

    public WorkbookCellEditResult ExecuteImportCommand(ImportSheetCommand command, IWorkbookCommand metadataCommand, bool preserveSelection = false)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(metadataCommand);
        if (AllowEditRangePasswordResolver is not null)
        {
            var targets = command.GetProtectedWriteAddresses(Workbook)
                .Select(address => new GridRange(address, address));
            if (AuthorizeProtectedEdit(targets, grouped: false) is { } failure)
                return failure;
        }

        var composite = new CompositeWorkbookCommand("Import Data", [command, metadataCommand]);
        return preserveSelection ? ExecuteCommandPreservingSelection(composite) : ExecuteReviewCommand(composite);
    }

    public WorkbookCellEditResult ExecuteTextToColumns(GridRange sourceRange, TextToColumnsDialogResult options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var sheets = GetCurrentGroupedEditSheetIds();
        if (AllowEditRangePasswordResolver is not null)
        {
            var plans = TextToColumnsApplyPlanner.BuildSheetPlans(Workbook, sheets, sourceRange, options);
            var targets = plans.SelectMany(plan => plan.Edits.Select(edit => new GridRange(edit.Address, edit.Address)));
            if (AuthorizeProtectedEdit(targets, grouped: false) is { } failure)
                return failure;
        }

        return ExecuteRepeatableCommandPreservingSelection(() =>
            TextToColumnsCommandPlanner.CreateCommand(Workbook, sheets, ActiveSheet.Id, sourceRange, options, CellEntryParser.ParseScalarValue));
    }

    public WorkbookCellEditResult ExecuteConsolidate(ConsolidateApplyPlan plan, Func<IWorkbookCommand> commandFactory)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(commandFactory);
        if (AuthorizeProtectedEdit(plan.Edits.Select(edit => new GridRange(edit.Address, edit.Address)), grouped: false) is { } failure)
            return failure;
        return ExecuteRepeatableCommandPreservingSelection(commandFactory);
    }

    private WorkbookCellEditResult? AuthorizeSort(GridRange range)
    {
        if (AllowEditRangePasswordResolver is null)
            return null;

        var sheets = CurrentGroupedEditSheetIds().Select(id => Workbook.GetSheet(id)).Where(sheet => sheet is not null).ToArray();
        // Sort permission is independent of the range password. Let the command reject sheets
        // where sorting is forbidden without asking for a password that cannot enable it.
        if (sheets.Any(sheet => sheet!.IsProtected && !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.Sort)))
            return null;

        var targets = sheets.Select(sheet => SheetRangeScope.ClampEndToPopulated(sheet!, RemapRangeToSheet(range, sheet!.Id)))
            .Where(target => target.HasValue).Select(target => target!.Value);
        return AuthorizeProtectedEdit(targets, grouped: false);
    }

    // Repeatable factories are evaluated again for the current selection on F4.
    // Recheck the new target before constructing the sort command.
    private IWorkbookCommand CreateAuthorizedSortCommand(GridRange range, Func<IWorkbookCommand> createCommand)
    {
        if (AuthorizeSort(range) is { } failure)
            return new RejectedFilterCommand(failure.ErrorMessage ?? "The sort was canceled.");
        return createCommand();
    }

    private IWorkbookCommand CreateAuthorizedFilterSortCommand(
        SheetId sheetId, GridRange range, Func<IWorkbookCommand> createCommand)
    {
        if (AllowEditRangePasswordResolver is null || Workbook.GetSheet(sheetId) is not { IsProtected: true } sheet ||
            !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.Sort))
            return createCommand();

        var dataRange = WorksheetFilterWorkflowSession.GetSortDataRange(sheet, RemapRangeToSheet(range, sheetId));
        if (SheetRangeScope.ClampEndToPopulated(sheet, dataRange) is { } populated &&
            AuthorizeProtectedEdit([populated], grouped: false) is { } failure)
            return new RejectedFilterCommand(failure.ErrorMessage ?? "The sort was canceled.");

        return createCommand();
    }

    private sealed class RejectedFilterCommand(string message, string label = "Sort") : IWorkbookCommand
    {
        public string Label => label;
        public CommandOutcome Apply(ICommandContext ctx) => new(false, message);
        public void Revert(ICommandContext ctx) { }
    }

    private WorkbookCellEditResult? AuthorizeProtectedEdit(IEnumerable<GridRange> ranges, bool grouped = true)
    {
        if (AllowEditRangePasswordResolver is not { } prompt ||
            !Workbook.Sheets.Any(sheet => sheet.IsProtected &&
                sheet.AllowEditRanges.Any(range => CommandGuards.IsPasswordProtected(sheet, range) &&
                    !sheet.UnlockedAllowEditRanges.Contains(range))))
            return null;

        foreach (var target in ranges)
        {
            var sheetIds = grouped && target.Start.Sheet == ActiveSheet.Id
                ? CurrentGroupedEditSheetIds()
                : [target.Start.Sheet];
            foreach (var sheetId in sheetIds)
            {
                var sheet = Workbook.GetSheet(sheetId);
                if (sheet is null || !sheet.IsProtected)
                    continue;

                var destination = RemapRangeToSheet(target, sheetId);
                foreach (var allowed in sheet.AllowEditRanges)
                {
                    if (!CommandGuards.IsPasswordProtected(sheet, allowed) ||
                        sheet.UnlockedAllowEditRanges.Contains(allowed) ||
                        !GridRange.TryIntersect(destination, allowed, out var intersection) ||
                        !intersection.AllCells().Any(address => !CommandGuards.CanEditCell(Workbook, sheet, address)))
                        continue;

                    var password = prompt(sheet, allowed);
                    if (password is null)
                        return new(false, "Range password entry was canceled.", [], null);
                    if (!CommandGuards.TryUnlockAllowEditRange(sheet, allowed, password))
                        return new(false, "The password you supplied is not correct.", [], null);
                }
            }
        }
        // Command guards still validate every destination, including locked cells outside a range.
        return null;
    }

    private WorkbookCellEditResult? AuthorizeHyperlinkRemoval()
    {
        if (AllowEditRangePasswordResolver is null)
            return null;

        var areas = GetSelectionSizingRanges();
        var targets = CurrentGroupedEditSheetIds().Select(Workbook.GetSheet)
            .Where(sheet => sheet is not null)
            .SelectMany(sheet => sheet!.Hyperlinks.Keys.Where(address =>
                areas.Any(area => RemapRangeToSheet(area, sheet.Id).Contains(address))))
            .Distinct()
            .Select(address => new GridRange(address, address));
        return AuthorizeProtectedEdit(targets, grouped: false);
    }

    /// <summary>
    /// Excel refuses to start an edit in a locked cell on a protected sheet: the warning appears on
    /// the first keystroke (or F2), not when the entry is committed. Returns the message to show, or
    /// null when the cell can be edited. A password-protected Allow Edit Range asks for its password
    /// here, as Excel does when editing starts.
    /// </summary>
    public string? GetCellEditStartRejection(CellAddress address)
    {
        if (Workbook.GetSheet(address.Sheet) is not { IsProtected: true } sheet)
            return null;
        if (AuthorizeProtectedEdit([new GridRange(address, address)], grouped: false) is { } failure)
            return failure.ErrorMessage;
        return CommandGuards.CanEditCell(Workbook, sheet, address)
            ? null
            : CommandGuards.RejectSheetProtected().ErrorMessage;
    }

    public WorkbookCellEditResult? AuthorizeHyperlinkInsertion(CellAddress address)
    {
        // A range password cannot grant the sheet's Insert Hyperlinks permission.
        if (CurrentGroupedEditSheetIds().Select(Workbook.GetSheet).Any(sheet =>
                sheet is { IsProtected: true } &&
                !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.InsertHyperlinks)))
            return null;

        return AuthorizeProtectedEdit([new GridRange(address, address)]);
    }

    private static IEnumerable<GridRange> GetFlashFillTargets(Sheet sheet, FlashFillCommandPlan plan)
    {
        for (var row = plan.StartRow; row <= plan.EndRow; row++)
        {
            var value = sheet.GetValue(row, plan.FillColumn);
            var source = sheet.GetValue(row, plan.SourceColumn);
            if (value is not (BlankValue or TextValue { Value: "" }) ||
                source is not (TextValue { Value.Length: > 0 } or NumberValue or BoolValue))
                continue;

            var address = new CellAddress(sheet.Id, row, plan.FillColumn);
            yield return new GridRange(address, address);
        }
    }

    private WorkbookCellEditResult? AuthorizePaste(IEnumerable<GridRange> destinations, ulong rows, ulong columns)
    {
        if (AllowEditRangePasswordResolver is null || rows == 0 || columns == 0)
            return null;

        var ranges = new List<GridRange>();
        foreach (var destination in destinations)
        {
            if (TryGetRectangleEnd(destination.Start, Math.Max(rows, destination.RowCount),
                Math.Max(columns, destination.ColCount), out var end))
                ranges.Add(new GridRange(destination.Start, end));
        }
        return AuthorizeProtectedEdit(ranges);
    }
}
