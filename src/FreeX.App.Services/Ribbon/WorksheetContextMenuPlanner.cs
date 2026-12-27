using FreeX.App.Presentation.Filtering;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Ribbon;

public static class WorksheetContextMenuPlanner
{
    private const int WorksheetStateCacheSize = 1 << 9;

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> PictureCommands =
        BuildPictureCommands();

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> ShapeCommands =
        BuildDrawingObjectCommands("Format Shape...", includeReorder: true);

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> TextBoxCommands =
        BuildDrawingObjectCommands("Format Text Box...", includeReorder: false);

    public static WorksheetContextMenuState ResolveWorksheetState(Sheet sheet, CellAddress address)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        sheet.ThreadedComments.TryGetValue(address, out var threadedComment);
        var hasAutoFilterHeaderTarget =
            SelectionRangeService.GetCurrentRegion(sheet, address) is { } currentRegion &&
            AutoFilterDropdownMenuPlanner.TryPlan(currentRegion, address, out _);
        var hasValidationDropdown =
            sheet.DataValidations.Count > 0 &&
            DataValidationService.GetApplicable(sheet, address)
                .Any(rule => rule.Type == DvType.List && rule.ShowDropdown);

        return new WorksheetContextMenuState(
            HasThreadedComment: threadedComment is not null,
            IsThreadedCommentResolved: threadedComment?.IsResolved == true,
            HasNote: sheet.Comments.ContainsKey(address),
            HasHyperlink: sheet.Hyperlinks.ContainsKey(address),
            HasAutoFilterHeaderTarget: hasAutoFilterHeaderTarget,
            HasDropdownTarget: hasAutoFilterHeaderTarget || hasValidationDropdown,
            HasPivotTableTarget: PivotUiPlanner.FindPivotTableContainingCell(sheet, address) is not null,
            NoteIsShown: sheet.ShownComments.Contains(address))
        {
            HasTableTarget = sheet.StructuredTables.Any(table => table.Range.Contains(address)),
            Protection = sheet.IsProtected ? sheet.ProtectionPermissions.ToHashSet() : null,
        };
    }

    public static WorksheetContextMenuState ResolveWorksheetState(
        Workbook workbook, Sheet sheet, CellAddress address, IReadOnlyList<GridRange> selections)
    {
        var state = ResolveWorksheetState(sheet, address);
        if (!sheet.IsProtected)
            return state;

        // Match ClearContentsCommand's populated scope, including each disjoint selection.
        // An empty selection still uses the clicked cell's protection state.
        var ranges = selections.Count > 0 ? selections : [new GridRange(address, address)];
        var canClear = ranges.All(range =>
        {
            var scope = SheetRangeScope.ClampToPopulated(sheet, range);
            if (scope is null)
                return CommandGuards.CanEditCell(workbook, sheet, range.Start);

            return scope.Value.AllCells().All(cell => CommandGuards.CanEditCell(workbook, sheet, cell));
        });
        return state with { CanClearContents = canClear };
    }

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> ChartCommands =
        BuildChartCommands();

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> RowSelectionCommands =
        BuildRowSelectionCommands();

    private static readonly IReadOnlyList<WorksheetContextMenuCommand> ColumnSelectionCommands =
        BuildColumnSelectionCommands();

    private static readonly IReadOnlyList<WorksheetContextMenuCommand>[] WorksheetCommandCache =
        CreateWorksheetCommandCache();

    public static IReadOnlyList<WorksheetContextMenuCommand> BuildCommands(
        WorksheetContextMenuTargetKind targetKind = WorksheetContextMenuTargetKind.Worksheet,
        WorksheetContextMenuState? state = null)
    {
        state ??= WorksheetContextMenuState.Default;

        return targetKind switch
        {
            WorksheetContextMenuTargetKind.Picture => PictureCommands,
            WorksheetContextMenuTargetKind.Shape => ShapeCommands,
            WorksheetContextMenuTargetKind.TextBox => TextBoxCommands,
            WorksheetContextMenuTargetKind.Chart => ChartCommands,
            WorksheetContextMenuTargetKind.RowSelection => state.Protection is { } rowProtection
                ? ApplySheetProtection(RowSelectionCommands, rowProtection, state.CanClearContents)
                : RowSelectionCommands,
            WorksheetContextMenuTargetKind.ColumnSelection => state.Protection is { } columnProtection
                ? ApplySheetProtection(ColumnSelectionCommands, columnProtection, state.CanClearContents)
                : ColumnSelectionCommands,
            _ => GetWorksheetCommands(state)
        };
    }

    // Variants of the cached worksheet plans for "nothing copied" and "cut", built on first use.
    private static readonly IReadOnlyList<WorksheetContextMenuCommand>?[] WorksheetNoClipboardCache =
        new IReadOnlyList<WorksheetContextMenuCommand>?[WorksheetStateCacheSize];

    private static readonly IReadOnlyList<WorksheetContextMenuCommand>?[] WorksheetCutCache =
        new IReadOnlyList<WorksheetContextMenuCommand>?[WorksheetStateCacheSize];

    private static IReadOnlyList<WorksheetContextMenuCommand> GetWorksheetCommands(WorksheetContextMenuState state)
    {
        // A cell-specific pivot field target contains the axis and field identity needed when its
        // context-menu command is dispatched. Do not put that value in the compact worksheet-state
        // cache: build this uncommon dynamic plan directly so two pivot cells cannot share a stale target.
        var commands = state.PivotFieldExpandCollapseTarget is null
            ? GetClipboardAwareCommands(state)
            : ApplyClipboardState(BuildWorksheetCommands(state), state.Clipboard);
        return state.Protection is { } protection ? ApplySheetProtection(commands, protection, state.CanClearContents) : commands;
    }

    private static IReadOnlyList<WorksheetContextMenuCommand> GetClipboardAwareCommands(WorksheetContextMenuState state)
    {
        var index = GetStateCacheIndex(state);
        var copied = WorksheetCommandCache[index];
        var variants = state.Clipboard switch
        {
            WorksheetContextMenuClipboardState.Copied => null,
            WorksheetContextMenuClipboardState.Cut => WorksheetCutCache,
            _ => WorksheetNoClipboardCache,
        };
        if (variants is null)
            return copied;

        var cached = Volatile.Read(ref variants[index]);
        if (cached is not null)
            return cached;

        var built = ApplyClipboardState(copied, state.Clipboard);
        return Interlocked.CompareExchange(ref variants[index], built, null) ?? built;
    }

    // Commands a protected sheet always refuses, whatever options the protection allows.
    private static readonly HashSet<WorksheetContextMenuAction> AlwaysDisabledOnProtectedSheet =
    [
        WorksheetContextMenuAction.Cut, WorksheetContextMenuAction.Paste, WorksheetContextMenuAction.PasteSpecial,
        WorksheetContextMenuAction.InsertCopiedCells, WorksheetContextMenuAction.InsertCells,
        WorksheetContextMenuAction.DeleteCells, WorksheetContextMenuAction.PickFromDropDown,
        WorksheetContextMenuAction.DefineName, WorksheetContextMenuAction.CreateTable,
        WorksheetContextMenuAction.FormatAsTable, WorksheetContextMenuAction.TextToColumns,
        WorksheetContextMenuAction.RemoveDuplicates, WorksheetContextMenuAction.DataValidation,
        WorksheetContextMenuAction.Group, WorksheetContextMenuAction.Ungroup,
        WorksheetContextMenuAction.NewComment, WorksheetContextMenuAction.EditComment,
        WorksheetContextMenuAction.ResolveComment, WorksheetContextMenuAction.UnresolveComment,
        WorksheetContextMenuAction.DeleteComment, WorksheetContextMenuAction.NewNote,
        WorksheetContextMenuAction.EditNote, WorksheetContextMenuAction.DeleteNote,
        WorksheetContextMenuAction.ShowHideNote, WorksheetContextMenuAction.ClearAll,
        WorksheetContextMenuAction.ClearComments,
        WorksheetContextMenuAction.ConvertTableToRange,
        WorksheetContextMenuAction.InsertTableRowAbove, WorksheetContextMenuAction.InsertTableRowBelow,
        WorksheetContextMenuAction.InsertTableColumnLeft, WorksheetContextMenuAction.InsertTableColumnRight,
        WorksheetContextMenuAction.DeleteTableRows, WorksheetContextMenuAction.DeleteTableColumns,
    ];

    // Commands a protected sheet allows only when its protection options permit that kind of action.
    private static readonly Dictionary<WorksheetContextMenuAction, SheetProtectionPermission> ProtectedSheetPermissions = new()
    {
        [WorksheetContextMenuAction.InsertRowAbove] = SheetProtectionPermission.InsertRows,
        [WorksheetContextMenuAction.InsertRowBelow] = SheetProtectionPermission.InsertRows,
        [WorksheetContextMenuAction.InsertColumnLeft] = SheetProtectionPermission.InsertColumns,
        [WorksheetContextMenuAction.InsertColumnRight] = SheetProtectionPermission.InsertColumns,
        [WorksheetContextMenuAction.DeleteRows] = SheetProtectionPermission.DeleteRows,
        [WorksheetContextMenuAction.DeleteColumns] = SheetProtectionPermission.DeleteColumns,
        [WorksheetContextMenuAction.SortAscending] = SheetProtectionPermission.Sort,
        [WorksheetContextMenuAction.SortDescending] = SheetProtectionPermission.Sort,
        [WorksheetContextMenuAction.CustomSort] = SheetProtectionPermission.Sort,
        [WorksheetContextMenuAction.Filter] = SheetProtectionPermission.UseAutoFilter,
        [WorksheetContextMenuAction.ClearFilter] = SheetProtectionPermission.UseAutoFilter,
        [WorksheetContextMenuAction.ReapplyFilter] = SheetProtectionPermission.UseAutoFilter,
        [WorksheetContextMenuAction.FilterBySelectedCellValue] = SheetProtectionPermission.UseAutoFilter,
        [WorksheetContextMenuAction.FormatCells] = SheetProtectionPermission.FormatCells,
        [WorksheetContextMenuAction.ClearFormats] = SheetProtectionPermission.FormatCells,
        [WorksheetContextMenuAction.RowHeight] = SheetProtectionPermission.FormatRows,
        [WorksheetContextMenuAction.AutoFitRowHeight] = SheetProtectionPermission.FormatRows,
        [WorksheetContextMenuAction.HideRows] = SheetProtectionPermission.FormatRows,
        [WorksheetContextMenuAction.UnhideRows] = SheetProtectionPermission.FormatRows,
        [WorksheetContextMenuAction.ColumnWidth] = SheetProtectionPermission.FormatColumns,
        [WorksheetContextMenuAction.AutoFitColumnWidth] = SheetProtectionPermission.FormatColumns,
        [WorksheetContextMenuAction.HideColumns] = SheetProtectionPermission.FormatColumns,
        [WorksheetContextMenuAction.UnhideColumns] = SheetProtectionPermission.FormatColumns,
        [WorksheetContextMenuAction.Hyperlink] = SheetProtectionPermission.InsertHyperlinks,
        [WorksheetContextMenuAction.RemoveHyperlinks] = SheetProtectionPermission.InsertHyperlinks,
        [WorksheetContextMenuAction.ClearHyperlinks] = SheetProtectionPermission.InsertHyperlinks,
        [WorksheetContextMenuAction.PivotTableOptions] = SheetProtectionPermission.UsePivotTableReports,
        [WorksheetContextMenuAction.RefreshPivotTable] = SheetProtectionPermission.UsePivotTableReports,
    };

    // Excel greys out what a protected sheet refuses, and a submenu whose every entry is greyed out.
    private static IReadOnlyList<WorksheetContextMenuCommand> ApplySheetProtection(
        IReadOnlyList<WorksheetContextMenuCommand> commands,
        IReadOnlySet<SheetProtectionPermission> allowed,
        bool canClearContents)
    {
        WorksheetContextMenuCommand Adjust(WorksheetContextMenuCommand command)
        {
            if (command.IsSeparator)
                return command;

            if (command.HasChildren)
            {
                var children = command.Children.Select(Adjust).ToArray();
                var anyEnabled = children.Any(child => !child.IsSeparator && child.IsEnabled);
                return command with
                {
                    Children = Freeze(children),
                    IsEnabled = command.IsEnabled && anyEnabled,
                };
            }

            var blocked =
                AlwaysDisabledOnProtectedSheet.Contains(command.Action) ||
                (command.Action == WorksheetContextMenuAction.ClearContents && !canClearContents) ||
                (ProtectedSheetPermissions.TryGetValue(command.Action, out var permission) && !allowed.Contains(permission));
            return blocked ? command with { IsEnabled = false } : command;
        }

        return Freeze(commands.Select(Adjust).ToArray());
    }

    // Excel only offers "Insert Copied Cells..." while copied cells are outlined, and calls it
    // "Insert Cut Cells..." after a cut. Without an outlined copy the entry is greyed out.
    private static IReadOnlyList<WorksheetContextMenuCommand> ApplyClipboardState(
        IReadOnlyList<WorksheetContextMenuCommand> commands,
        WorksheetContextMenuClipboardState clipboard)
    {
        if (clipboard == WorksheetContextMenuClipboardState.Copied)
            return commands;

        WorksheetContextMenuCommand Adjust(WorksheetContextMenuCommand command)
        {
            if (command.Action == WorksheetContextMenuAction.InsertCopiedCells)
            {
                return clipboard == WorksheetContextMenuClipboardState.Cut
                    ? command with { Header = "Insert Cut Cells...", AccessHeader = "Insert Cut _Cells..." }
                    : command with { IsEnabled = false };
            }

            return command.HasChildren
                ? command with { Children = Freeze(command.Children.Select(Adjust).ToArray()) }
                : command;
        }

        return Freeze(commands.Select(Adjust).ToArray());
    }

    /// <summary>
    /// Maps a selected drawing object's <see cref="FreeX.Core.Model.SelectionPaneObjectKind"/> to the
    /// matching per-target context-menu kind, so the shells can raise the right object menu
    /// (Picture / Shape / TextBox / Chart) when a drawing object is right-clicked in the grid.
    /// Kinds without a dedicated drawing menu (slicers, timelines, form controls) fall back to the
    /// generic worksheet menu.
    /// </summary>
    public static WorksheetContextMenuTargetKind TargetKindForObject(FreeX.Core.Model.SelectionPaneObjectKind kind) =>
        kind switch
        {
            FreeX.Core.Model.SelectionPaneObjectKind.Picture => WorksheetContextMenuTargetKind.Picture,
            FreeX.Core.Model.SelectionPaneObjectKind.Shape => WorksheetContextMenuTargetKind.Shape,
            FreeX.Core.Model.SelectionPaneObjectKind.TextBox => WorksheetContextMenuTargetKind.TextBox,
            FreeX.Core.Model.SelectionPaneObjectKind.Chart => WorksheetContextMenuTargetKind.Chart,
            _ => WorksheetContextMenuTargetKind.Worksheet
        };

    private static IReadOnlyList<WorksheetContextMenuCommand>[] CreateWorksheetCommandCache()
    {
        var cache = new IReadOnlyList<WorksheetContextMenuCommand>[WorksheetStateCacheSize];
        for (var index = 0; index < cache.Length; index++)
            cache[index] = BuildWorksheetCommands(CreateState(index));

        return cache;
    }

    private static WorksheetContextMenuState CreateState(int index) =>
        new(
            HasThreadedComment: (index & 1) != 0,
            IsThreadedCommentResolved: (index & (1 << 1)) != 0,
            HasNote: (index & (1 << 2)) != 0,
            HasHyperlink: (index & (1 << 3)) != 0,
            HasAutoFilterHeaderTarget: (index & (1 << 4)) != 0,
            HasDropdownTarget: (index & (1 << 5)) != 0,
            HasPivotTableTarget: (index & (1 << 6)) != 0,
            NoteIsShown: (index & (1 << 7)) != 0)
        {
            HasTableTarget = (index & (1 << 8)) != 0,
        };

    private static int GetStateCacheIndex(WorksheetContextMenuState state)
    {
        var index = 0;
        if (state.HasThreadedComment)
            index |= 1;
        if (state.IsThreadedCommentResolved)
            index |= 1 << 1;
        if (state.HasNote)
            index |= 1 << 2;
        if (state.HasHyperlink)
            index |= 1 << 3;
        if (state.HasAutoFilterHeaderTarget)
            index |= 1 << 4;
        if (state.HasDropdownTarget)
            index |= 1 << 5;
        if (state.HasPivotTableTarget)
            index |= 1 << 6;
        if (state.NoteIsShown)
            index |= 1 << 7;
        if (state.HasTableTarget)
            index |= 1 << 8;

        return index;
    }

    private static IReadOnlyList<WorksheetContextMenuCommand> Freeze(WorksheetContextMenuCommand[] commands) =>
        Array.AsReadOnly(commands);

    private static WorksheetContextMenuCommand Submenu(
        string header,
        string accessHeader,
        params WorksheetContextMenuCommand[] children) =>
        new(header, WorksheetContextMenuAction.None, AccessHeader: accessHeader, Children: Freeze(children));

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildWorksheetCommands(WorksheetContextMenuState state) =>
        Freeze([
        new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
        new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
        new("Paste", WorksheetContextMenuAction.Paste, AccessHeader: "_Paste"),
        WorksheetContextMenuCommand.Separator,
        Submenu(
            "Paste Options",
            "_Paste Options",
            new WorksheetContextMenuCommand("Paste Special...", WorksheetContextMenuAction.PasteSpecial, AccessHeader: "Paste _Special..."),
            new WorksheetContextMenuCommand("Insert Copied Cells...", WorksheetContextMenuAction.InsertCopiedCells, AccessHeader: "Insert Copied _Cells...")),
        Submenu(
            "Insert and Delete",
            "_Insert and Delete",
            [
            new WorksheetContextMenuCommand("Insert...", WorksheetContextMenuAction.InsertCells, AccessHeader: "_Insert..."),
            new WorksheetContextMenuCommand("Insert Row Above", WorksheetContextMenuAction.InsertRowAbove, AccessHeader: "Insert Row _Above"),
            new WorksheetContextMenuCommand("Insert Row Below", WorksheetContextMenuAction.InsertRowBelow, AccessHeader: "Insert Row _Below"),
            new WorksheetContextMenuCommand("Insert Column Left", WorksheetContextMenuAction.InsertColumnLeft, AccessHeader: "Insert Column _Left"),
            new WorksheetContextMenuCommand("Insert Column Right", WorksheetContextMenuAction.InsertColumnRight, AccessHeader: "Insert Column _Right"),
            .. BuildTableInsertCommands(state),
            WorksheetContextMenuCommand.Separator,
            new WorksheetContextMenuCommand("Delete...", WorksheetContextMenuAction.DeleteCells, AccessHeader: "_Delete..."),
            new WorksheetContextMenuCommand("Delete Row(s)", WorksheetContextMenuAction.DeleteRows, AccessHeader: "Delete _Row(s)"),
            new WorksheetContextMenuCommand("Delete Column(s)", WorksheetContextMenuAction.DeleteColumns, AccessHeader: "Delete _Column(s)"),
            .. BuildTableDeleteCommands(state)]),
        WorksheetContextMenuCommand.Separator,
        Submenu(
            "Sort and Filter",
            // E, Excel's key for its Filter submenu; F belongs to Format Cells, and two items on one
            // key only move the highlight instead of opening either.
            "Sort and Filt_er",
            new WorksheetContextMenuCommand("Sort A to Z", WorksheetContextMenuAction.SortAscending, AccessHeader: "Sort _A to Z"),
            new WorksheetContextMenuCommand("Sort Z to A", WorksheetContextMenuAction.SortDescending, AccessHeader: "Sort _Z to A"),
            new WorksheetContextMenuCommand("Custom Sort...", WorksheetContextMenuAction.CustomSort, AccessHeader: "C_ustom Sort..."),
            WorksheetContextMenuCommand.Separator,
            new WorksheetContextMenuCommand("Filter...", WorksheetContextMenuAction.Filter, AccessHeader: "_Filter..."),
            new WorksheetContextMenuCommand("Filter by Selected Cell's Value", WorksheetContextMenuAction.FilterBySelectedCellValue, AccessHeader: "Filter by Selected Cell's _Value"),
            new WorksheetContextMenuCommand("Clear Filter", WorksheetContextMenuAction.ClearFilter, AccessHeader: "C_lear Filter", IsEnabled: state.HasAutoFilterHeaderTarget),
            new WorksheetContextMenuCommand("Reapply Filter", WorksheetContextMenuAction.ReapplyFilter, AccessHeader: "_Reapply Filter", IsEnabled: state.HasAutoFilterHeaderTarget),
            new WorksheetContextMenuCommand("Pick From Drop-down List...", WorksheetContextMenuAction.PickFromDropDown, AccessHeader: "Pick From _Drop-down List...")),
        new("Quick Analysis", WorksheetContextMenuAction.QuickAnalysis, AccessHeader: "_Quick Analysis"),
        Submenu(
            "Data Tools",
            "Data _Tools",
            new WorksheetContextMenuCommand("Define Name...", WorksheetContextMenuAction.DefineName, AccessHeader: "Define _Name..."),
            new WorksheetContextMenuCommand("Create Table...", WorksheetContextMenuAction.CreateTable, AccessHeader: "Create Ta_ble..."),
            new WorksheetContextMenuCommand("Format as Table...", WorksheetContextMenuAction.FormatAsTable, AccessHeader: "Format as _Table..."),
            WorksheetContextMenuCommand.Separator,
            new WorksheetContextMenuCommand("Text to Columns...", WorksheetContextMenuAction.TextToColumns, AccessHeader: "Te_xt to Columns..."),
            new WorksheetContextMenuCommand("Remove Duplicates...", WorksheetContextMenuAction.RemoveDuplicates, AccessHeader: "Remove D_uplicates..."),
            new WorksheetContextMenuCommand("Data Validation...", WorksheetContextMenuAction.DataValidation, AccessHeader: "Data _Validation...")),
        Submenu(
            "Rows and Columns",
            "_Rows and Columns",
            [.. BuildRowSizingVisibilityCommands(), WorksheetContextMenuCommand.Separator, .. BuildColumnSizingVisibilityCommands()]),
        WorksheetContextMenuCommand.Separator,
        Submenu(
            "Comments and Notes",
            "Co_mments and Notes",
            new WorksheetContextMenuCommand("New Comment", WorksheetContextMenuAction.NewComment, AccessHeader: "New Co_mment"),
            new WorksheetContextMenuCommand("Edit Comment...", WorksheetContextMenuAction.EditComment, AccessHeader: "_Edit Comment...", IsEnabled: state.HasThreadedComment),
            BuildThreadedCommentResolveCommand(state),
            new WorksheetContextMenuCommand("Delete Comment", WorksheetContextMenuAction.DeleteComment, AccessHeader: "Delete _Comment", IsEnabled: state.HasThreadedComment),
            WorksheetContextMenuCommand.Separator,
            new WorksheetContextMenuCommand("New Note", WorksheetContextMenuAction.NewNote, AccessHeader: "New No_te"),
            new WorksheetContextMenuCommand("Edit Note...", WorksheetContextMenuAction.EditNote, AccessHeader: "_Edit Note...", IsEnabled: state.HasNote),
            new WorksheetContextMenuCommand("Delete Note", WorksheetContextMenuAction.DeleteNote, AccessHeader: "De_lete Note", IsEnabled: state.HasNote),
            new WorksheetContextMenuCommand(state.NoteIsShown ? "Hide Note" : "Show Note", WorksheetContextMenuAction.ShowHideNote, AccessHeader: state.NoteIsShown ? "_Hide Note" : "S_how Note", IsEnabled: state.HasNote),
            new WorksheetContextMenuCommand("Show Notes", WorksheetContextMenuAction.ShowAllNotes, AccessHeader: "_Show Notes")),
        .. BuildHyperlinkCommands(state),
        .. BuildPivotTableCommands(state),
        .. BuildTableCommands(state),
        WorksheetContextMenuCommand.Separator,
        new("Format Cells...", WorksheetContextMenuAction.FormatCells, AccessHeader: "_Format Cells..."),
        Submenu(
            "Clear",
            "C_lear",
            new WorksheetContextMenuCommand("Clear Contents", WorksheetContextMenuAction.ClearContents, AccessHeader: "Clear C_ontents"),
            new WorksheetContextMenuCommand("Clear All", WorksheetContextMenuAction.ClearAll, AccessHeader: "Clear _All"),
            new WorksheetContextMenuCommand("Clear Formats", WorksheetContextMenuAction.ClearFormats, AccessHeader: "Clear _Formats"),
            new WorksheetContextMenuCommand("Clear Comments and Notes", WorksheetContextMenuAction.ClearComments, AccessHeader: "Clear Co_mments and Notes"),
            new WorksheetContextMenuCommand("Clear Hyperlinks", WorksheetContextMenuAction.ClearHyperlinks, AccessHeader: "Clear _Hyperlinks", IsEnabled: state.HasHyperlink))
    ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildPictureCommands() =>
        Freeze([
        new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
        new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
        new("Paste", WorksheetContextMenuAction.Paste, AccessHeader: "_Paste"),
        // R121-model-drawing-delete-1: the picture's own analogue of Delete Row(s)/Delete Comment --
        // before this, the ONLY way to remove a picture was Cut (which leaves it on the clipboard)
        // or the Delete key (see MainWindow.ClipboardCommands.cs's ExecuteClearSelection); a
        // right-click "Delete" entry gives it the same reachability every other deletable worksheet
        // object already has.
        new("Delete", WorksheetContextMenuAction.DeleteObject, AccessHeader: "_Delete"),
        WorksheetContextMenuCommand.Separator,
        new("Format Picture...", WorksheetContextMenuAction.FormatPicture, AccessHeader: "_Format Picture..."),
        new("Crop...", WorksheetContextMenuAction.CropPicture, AccessHeader: "_Crop..."),
        new("Reset Crop", WorksheetContextMenuAction.ResetPictureCrop, AccessHeader: "_Reset Crop"),
        WorksheetContextMenuCommand.Separator,
        new("Edit Alt Text...", WorksheetContextMenuAction.EditAltText, AccessHeader: "Edit _Alt Text..."),
        new("Selection Pane...", WorksheetContextMenuAction.SelectionPane, AccessHeader: "_Selection Pane...")
    ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildChartCommands() =>
        Freeze([
        new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
        new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
        new("Paste", WorksheetContextMenuAction.Paste, AccessHeader: "_Paste"),
        // R121-model-drawing-delete-1: see BuildPictureCommands' identical addition above.
        new("Delete", WorksheetContextMenuAction.DeleteObject, AccessHeader: "_Delete"),
        WorksheetContextMenuCommand.Separator,
        new("Format Chart Area...", WorksheetContextMenuAction.FormatChartArea, AccessHeader: "_Format Chart Area..."),
        new("Select Data...", WorksheetContextMenuAction.SelectChartData, AccessHeader: "Select _Data..."),
        new("Change Chart Type...", WorksheetContextMenuAction.ChangeChartType, AccessHeader: "_Change Chart Type..."),
        new("Chart Styles...", WorksheetContextMenuAction.ChartStyles, AccessHeader: "Chart _Styles..."),
        new("Chart Titles...", WorksheetContextMenuAction.ChartTitles, AccessHeader: "Chart _Titles..."),
        new("Size and Properties...", WorksheetContextMenuAction.ChartSizeAndProperties, AccessHeader: "Si_ze and Properties..."),
        new("Move Chart...", WorksheetContextMenuAction.MoveChart, AccessHeader: "_Move Chart..."),
        WorksheetContextMenuCommand.Separator,
        new("Selection Pane...", WorksheetContextMenuAction.SelectionPane, AccessHeader: "_Selection Pane...")
    ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildRowSizingVisibilityCommands(
        bool rowSelectionOrder = false) =>
        rowSelectionOrder
            ? Freeze([
                new("Row Height...", WorksheetContextMenuAction.RowHeight, AccessHeader: "Row _Height..."),
                new("AutoFit Row Height", WorksheetContextMenuAction.AutoFitRowHeight, AccessHeader: "AutoFit Row He_ight"),
                new("Hide Rows", WorksheetContextMenuAction.HideRows, AccessHeader: "_Hide Rows"),
                new("Unhide Rows", WorksheetContextMenuAction.UnhideRows, AccessHeader: "Unhide Ro_ws")
            ])
            : Freeze([
                new("Hide Rows", WorksheetContextMenuAction.HideRows, AccessHeader: "_Hide Rows"),
                new("Unhide Rows", WorksheetContextMenuAction.UnhideRows, AccessHeader: "Unhide Ro_ws"),
                new("Row Height...", WorksheetContextMenuAction.RowHeight, AccessHeader: "Row _Height..."),
                new("AutoFit Row Height", WorksheetContextMenuAction.AutoFitRowHeight, AccessHeader: "AutoFit Row He_ight")
            ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildColumnSizingVisibilityCommands(
        bool columnSelectionOrder = false) =>
        columnSelectionOrder
            ? Freeze([
                new("Column Width...", WorksheetContextMenuAction.ColumnWidth, AccessHeader: "Column _Width..."),
                new("AutoFit Column Width", WorksheetContextMenuAction.AutoFitColumnWidth, AccessHeader: "AutoFit Column Wi_dth"),
                new("Hide Columns", WorksheetContextMenuAction.HideColumns, AccessHeader: "Hide Col_umns"),
                new("Unhide Columns", WorksheetContextMenuAction.UnhideColumns, AccessHeader: "Unhide Co_lumns")
            ])
            : Freeze([
                new("Hide Columns", WorksheetContextMenuAction.HideColumns, AccessHeader: "Hide Col_umns"),
                new("Unhide Columns", WorksheetContextMenuAction.UnhideColumns, AccessHeader: "Unhide Co_lumns"),
                new("Column Width...", WorksheetContextMenuAction.ColumnWidth, AccessHeader: "Column _Width..."),
                new("AutoFit Column Width", WorksheetContextMenuAction.AutoFitColumnWidth, AccessHeader: "AutoFit Column Wi_dth")
            ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildRowSelectionCommands() =>
        Freeze([
        new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
        new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
        Submenu(
            "Paste Options",
            "_Paste Options",
            new WorksheetContextMenuCommand("Paste Special", WorksheetContextMenuAction.PasteSpecial, AccessHeader: "Paste _Special")),
        WorksheetContextMenuCommand.Separator,
        new("Insert", WorksheetContextMenuAction.InsertRowAbove, AccessHeader: "_Insert"),
        new("Delete", WorksheetContextMenuAction.DeleteRows, AccessHeader: "_Delete"),
        WorksheetContextMenuCommand.Separator,
        new("Clear Contents", WorksheetContextMenuAction.ClearContents, AccessHeader: "Clear C_ontents"),
        new("Format Cells...", WorksheetContextMenuAction.FormatCells, AccessHeader: "Format _Cells..."),
        WorksheetContextMenuCommand.Separator,
        new("Row Height...", WorksheetContextMenuAction.RowHeight, AccessHeader: "Row _Height..."),
        new("Hide", WorksheetContextMenuAction.HideRows, AccessHeader: "_Hide"),
        new("Unhide", WorksheetContextMenuAction.UnhideRows, AccessHeader: "Un_hide")
    ]);

    private static WorksheetContextMenuCommand BuildThreadedCommentResolveCommand(WorksheetContextMenuState state) =>
        state.IsThreadedCommentResolved
            ? new("Unresolve Comment", WorksheetContextMenuAction.UnresolveComment, AccessHeader: "Un_resolve Comment", IsEnabled: state.HasThreadedComment)
            : new("Resolve Comment", WorksheetContextMenuAction.ResolveComment, AccessHeader: "Resol_ve Comment", IsEnabled: state.HasThreadedComment);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildColumnSelectionCommands() =>
        Freeze([
        new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
        new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
        Submenu(
            "Paste Options",
            "_Paste Options",
            new WorksheetContextMenuCommand("Paste Special", WorksheetContextMenuAction.PasteSpecial, AccessHeader: "Paste _Special")),
        WorksheetContextMenuCommand.Separator,
        new("Insert", WorksheetContextMenuAction.InsertColumnLeft, AccessHeader: "_Insert"),
        new("Delete", WorksheetContextMenuAction.DeleteColumns, AccessHeader: "_Delete"),
        WorksheetContextMenuCommand.Separator,
        new("Clear Contents", WorksheetContextMenuAction.ClearContents, AccessHeader: "Clear C_ontents"),
        new("Format Cells...", WorksheetContextMenuAction.FormatCells, AccessHeader: "Format _Cells..."),
        WorksheetContextMenuCommand.Separator,
        new("Column Width...", WorksheetContextMenuAction.ColumnWidth, AccessHeader: "Column _Width..."),
        new("Hide", WorksheetContextMenuAction.HideColumns, AccessHeader: "_Hide"),
        new("Unhide", WorksheetContextMenuAction.UnhideColumns, AccessHeader: "Un_hide")
    ]);

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildDrawingObjectCommands(
        string formatHeader,
        bool includeReorder)
    {
        var commands = new List<WorksheetContextMenuCommand>
        {
            new("Cut", WorksheetContextMenuAction.Cut, AccessHeader: "Cu_t"),
            new("Copy", WorksheetContextMenuAction.Copy, AccessHeader: "_Copy"),
            new("Paste", WorksheetContextMenuAction.Paste, AccessHeader: "_Paste"),
            // R121-model-drawing-delete-1: shared by both shapes and text boxes -- see BuildPictureCommands'
            // identical addition.
            new("Delete", WorksheetContextMenuAction.DeleteObject, AccessHeader: "_Delete"),
            WorksheetContextMenuCommand.Separator,
            new(formatHeader, WorksheetContextMenuAction.FormatDrawingObject, AccessHeader: $"_Format {formatHeader["Format ".Length..]}"),
            new("Size and Properties...", WorksheetContextMenuAction.ResizeDrawingObject, AccessHeader: "_Size and Properties..."),
            new("Rotate...", WorksheetContextMenuAction.RotateDrawingObject, AccessHeader: "_Rotate..."),
            new("Shape Fill...", WorksheetContextMenuAction.ShapeFill, AccessHeader: "Shape _Fill..."),
            new("Shape Outline...", WorksheetContextMenuAction.ShapeOutline, AccessHeader: "Shape _Outline..."),
            WorksheetContextMenuCommand.Separator,
            new("Edit Alt Text...", WorksheetContextMenuAction.EditAltText, AccessHeader: "Edit _Alt Text..."),
            new("Selection Pane...", WorksheetContextMenuAction.SelectionPane, AccessHeader: "_Selection Pane...")
        };

        if (includeReorder)
        {
            commands.Add(WorksheetContextMenuCommand.Separator);
            commands.Add(new WorksheetContextMenuCommand("Bring Forward", WorksheetContextMenuAction.BringForward, AccessHeader: "Bring _Forward"));
            commands.Add(new WorksheetContextMenuCommand("Send Backward", WorksheetContextMenuAction.SendBackward, AccessHeader: "Send _Backward"));
        }

        return Freeze(commands.ToArray());
    }

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildHyperlinkCommands(WorksheetContextMenuState state) =>
        state.HasHyperlink
            ? Freeze([
                Submenu(
                    "Hyperlink",
                    "_Hyperlink",
                    new WorksheetContextMenuCommand("Open Hyperlink", WorksheetContextMenuAction.OpenHyperlink, AccessHeader: "_Open Hyperlink"),
                    new WorksheetContextMenuCommand("Edit Hyperlink...", WorksheetContextMenuAction.Hyperlink, AccessHeader: "_Edit Hyperlink..."),
                    new WorksheetContextMenuCommand("Remove Hyperlink", WorksheetContextMenuAction.RemoveHyperlinks, AccessHeader: "_Remove Hyperlink"))
            ])
            : Freeze([
                new("Hyperlink...", WorksheetContextMenuAction.Hyperlink, AccessHeader: "_Hyperlink...")
            ]);

    // Excel adds the table-scoped Insert (Table Rows Above/Below, Table Columns to the Left/Right) and
    // Delete (Table Rows, Table Columns) entries to the cell menu when the clicked cell is in a table.
    private static WorksheetContextMenuCommand[] BuildTableInsertCommands(WorksheetContextMenuState state) =>
        state.HasTableTarget
            ?
            [
                WorksheetContextMenuCommand.Separator,
                new WorksheetContextMenuCommand("Table Rows Above", WorksheetContextMenuAction.InsertTableRowAbove, AccessHeader: "Table Ro_ws Above"),
                new WorksheetContextMenuCommand("Table Rows Below", WorksheetContextMenuAction.InsertTableRowBelow, AccessHeader: "Table Rows Be_low"),
                new WorksheetContextMenuCommand("Table Columns to the Left", WorksheetContextMenuAction.InsertTableColumnLeft, AccessHeader: "Table Colu_mns to the Left"),
                new WorksheetContextMenuCommand("Table Columns to the Right", WorksheetContextMenuAction.InsertTableColumnRight, AccessHeader: "Table Columns to the Rig_ht"),
            ]
            : [];

    private static WorksheetContextMenuCommand[] BuildTableDeleteCommands(WorksheetContextMenuState state) =>
        state.HasTableTarget
            ?
            [
                new WorksheetContextMenuCommand("Delete Table Rows", WorksheetContextMenuAction.DeleteTableRows, AccessHeader: "Delete Table Row_s"),
                new WorksheetContextMenuCommand("Delete Table Columns", WorksheetContextMenuAction.DeleteTableColumns, AccessHeader: "Delete Table Colu_mns"),
            ]
            : [];

    // Excel adds a "Table" submenu to the cell menu when the cell is inside a table.
    private static IReadOnlyList<WorksheetContextMenuCommand> BuildTableCommands(WorksheetContextMenuState state) =>
        state.HasTableTarget
            ? Freeze([
                Submenu(
                    "Table",
                    "T_able",
                    new WorksheetContextMenuCommand("Convert to Range", WorksheetContextMenuAction.ConvertTableToRange, AccessHeader: "Convert to _Range"))
            ])
            : [];

    private static IReadOnlyList<WorksheetContextMenuCommand> BuildPivotTableCommands(WorksheetContextMenuState state)
    {
        if (!state.HasPivotTableTarget && state.PivotFieldExpandCollapseTarget is null)
            return [];

        var commands = new List<WorksheetContextMenuCommand>();
        if (state.PivotFieldExpandCollapseTarget is not null)
        {
            commands.Add(Submenu(
                "Expand/Collapse",
                "_Expand/Collapse",
                new WorksheetContextMenuCommand(
                    "Collapse Entire Field",
                    WorksheetContextMenuAction.CollapseEntirePivotField,
                    AccessHeader: "Collapse Entire _Field"),
                new WorksheetContextMenuCommand(
                    "Expand Entire Field",
                    WorksheetContextMenuAction.ExpandEntirePivotField,
                    AccessHeader: "Expand Entire F_ield")));
        }

        if (state.HasPivotTableTarget)
        {
            if (commands.Count > 0)
                commands.Add(WorksheetContextMenuCommand.Separator);
            commands.Add(new WorksheetContextMenuCommand(
                "Refresh",
                WorksheetContextMenuAction.RefreshPivotTable,
                AccessHeader: "_Refresh"));
            commands.Add(WorksheetContextMenuCommand.Separator);
            commands.Add(Submenu(
                "PivotTable",
                "_PivotTable",
                new WorksheetContextMenuCommand("PivotTable Options...", WorksheetContextMenuAction.PivotTableOptions, AccessHeader: "PivotTable _Options...")));
        }

        return Freeze(commands.ToArray());
    }
}

public sealed record WorksheetContextMenuCommand(
    string Header,
    WorksheetContextMenuAction Action,
    bool IsSeparator = false,
    string? AccessHeader = null,
    bool IsEnabled = true,
    IReadOnlyList<WorksheetContextMenuCommand>? Children = null)
{
    public static WorksheetContextMenuCommand Separator { get; } =
        new("", WorksheetContextMenuAction.None, IsSeparator: true, IsEnabled: false);

    public string AccessHeader { get; init; } = AccessHeader ?? Header;

    public IReadOnlyList<WorksheetContextMenuCommand> Children { get; init; } = Children ?? [];

    public bool HasChildren => Children.Count > 0;
}

public sealed record WorksheetContextMenuState(
    bool HasThreadedComment = false,
    bool IsThreadedCommentResolved = false,
    bool HasNote = false,
    bool HasHyperlink = false,
    bool HasAutoFilterHeaderTarget = false,
    bool HasDropdownTarget = false,
    bool HasPivotTableTarget = false,
    bool NoteIsShown = false)
{
    public static WorksheetContextMenuState Default { get; } = new();

    /// <summary>Whether cells are currently outlined after Copy or Cut (marching ants).</summary>
    public WorksheetContextMenuClipboardState Clipboard { get; init; } = WorksheetContextMenuClipboardState.None;

    /// <summary>Whether the current selection can be cleared on a protected sheet.</summary>
    public bool CanClearContents { get; init; }

    /// <summary>True when the clicked cell is inside a structured table.</summary>
    public bool HasTableTarget { get; init; }

    /// <summary>The visible pivot hierarchy label under the pointer, if it can expand or collapse.</summary>
    public PivotFieldExpandCollapseTarget? PivotFieldExpandCollapseTarget { get; init; }

    /// <summary>
    /// The actions the sheet's protection still allows, or null when the sheet is not protected. A
    /// protected sheet greys out the commands that would edit it, as Excel does.
    /// </summary>
    public IReadOnlySet<SheetProtectionPermission>? Protection { get; init; }
}

public enum WorksheetContextMenuClipboardState
{
    None,
    Copied,
    Cut,
}

public enum WorksheetContextMenuAction
{
    None,
    Cut,
    Copy,
    Paste,
    PasteSpecial,
    InsertCopiedCells,
    InsertCells,
    InsertRowAbove,
    InsertRowBelow,
    InsertColumnLeft,
    InsertColumnRight,
    DeleteCells,
    DeleteRows,
    DeleteColumns,
    SortAscending,
    SortDescending,
    CustomSort,
    Filter,
    ClearFilter,
    ReapplyFilter,
    PickFromDropDown,
    QuickAnalysis,
    DefineName,
    CreateTable,
    FormatAsTable,
    TextToColumns,
    RemoveDuplicates,
    DataValidation,
    HideRows,
    UnhideRows,
    RowHeight,
    AutoFitRowHeight,
    HideColumns,
    UnhideColumns,
    ColumnWidth,
    AutoFitColumnWidth,
    Group,
    Ungroup,
    NewComment,
    EditComment,
    ResolveComment,
    UnresolveComment,
    DeleteComment,
    NewNote,
    EditNote,
    DeleteNote,
    ShowNotes,
    ShowHideNote,
    ShowAllNotes,
    OpenHyperlink,
    Hyperlink,
    PivotTableOptions,
    RefreshPivotTable,
    CollapseEntirePivotField,
    ExpandEntirePivotField,
    FormatCells,
    ClearAll,
    ClearFormats,
    ClearComments,
    ClearHyperlinks,
    RemoveHyperlinks,
    ClearContents,
    FormatPicture,
    CropPicture,
    ResetPictureCrop,
    FormatDrawingObject,
    ResizeDrawingObject,
    RotateDrawingObject,
    ShapeFill,
    ShapeOutline,
    FormatChartArea,
    SelectChartData,
    ChangeChartType,
    ChartStyles,
    ChartTitles,
    ChartSizeAndProperties,
    MoveChart,
    BringForward,
    SendBackward,
    EditAltText,
    SelectionPane,
    DeleteObject,
    FilterBySelectedCellValue,
    ConvertTableToRange,
    InsertTableRowAbove,
    InsertTableRowBelow,
    InsertTableColumnLeft,
    InsertTableColumnRight,
    DeleteTableRows,
    DeleteTableColumns
}

public enum WorksheetContextMenuTargetKind
{
    Worksheet,
    Picture,
    Shape,
    TextBox,
    Chart,
    RowSelection,
    ColumnSelection
}
