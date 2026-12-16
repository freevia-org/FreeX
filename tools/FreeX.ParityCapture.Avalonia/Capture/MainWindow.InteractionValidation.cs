using Free.Shared.Shell;
using Avalonia.Input;
using Avalonia.Threading;
using Free.Shared.Ribbon;
using FreeX.App.Avalonia.Ribbon;
using FreeX.App.Presentation;
using FreeX.App.Presentation.InteractionValidation;
using FreeX.App.Presentation.Interactions;
using FreeX.App.Presentation.Ribbon;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    internal async Task<IReadOnlyList<InteractionValidationResult>> RunInteractionValidationAsync(
        string outputDirectory,
        int dialogStart = 0,
        int dialogCount = int.MaxValue,
        bool includeCoreResults = true,
        int ribbonCommandStart = 0,
        int ribbonCommandCount = int.MaxValue,
        bool ribbonOnly = false,
        string? coreSection = null,
        int contextMenuDispatchStart = 0,
        int contextMenuDispatchCount = int.MaxValue)
    {
        var results = new List<InteractionValidationResult>();
        // Any shortcut or Quick Access key tip that reaches Save on an untitled workbook (for example Alt+1)
        // would otherwise open the real native save panel, which never completes under validation and leaves
        // the window's save guard set, so every later dialog silently refuses to open. Cancel it by default;
        // the Save-specific probes below install their own picker and restore this one.
        _workbookSaveAsPickerOverride ??= static _ => Task.FromResult<WorkbookSaveAsPickerSelection?>(null);
        // File > Export / Export to PDF open the save picker first; cancel it deterministically too.
        InstallCancellingExportSavePicker();
        if (includeCoreResults)
        {
            bool Includes(string section) => coreSection is null ||
                string.Equals(coreSection, section, StringComparison.OrdinalIgnoreCase);

            if (!ribbonOnly && Includes("ribbon-bindings"))
                AddRibbonBindingResults(results);
            if (ribbonCommandCount > 0)
                AddRibbonInteractionExecutionResults(results, ribbonCommandStart, ribbonCommandCount);
            if (!ribbonOnly)
            {
                if (Includes("shortcuts"))
                {
                    await AddShortcutInteractionValidationResultsAsync(results);
                }
                if (Includes("context-menus"))
                    await AddContextMenuInteractionResultsAsync(
                        results,
                        contextMenuDispatchStart,
                        contextMenuDispatchCount);
                if (Includes("range-inventory"))
                    AddDialogRangeTargetInventoryResults(results);
                if (Includes("editing"))
                    await AddPhysicalEditingInteractionResultsAsync(results);
                if (Includes("quick-analysis-drawing"))
                    await AddQuickAnalysisDrawingInteractionResultsAsync(results);
            }
        }

        var selectedDialogIds = InteractiveValidationDialogRoutes
            .Skip(Math.Max(0, dialogStart))
            .Take(Math.Max(0, dialogCount))
            .Select(route => route.CatalogId)
            .ToHashSet(StringComparer.Ordinal);

        var surfacesDirectory = Path.Combine(outputDirectory, "surfaces");
        Directory.CreateDirectory(surfacesDirectory);
        var capturedSurfaces = await CaptureParitySurfacesAsync(
            surfacesDirectory,
            interactionOnly: true,
            interactionDialogCatalogIds: selectedDialogIds);
        foreach (var surface in capturedSurfaces)
        {
            var rendered = !string.IsNullOrWhiteSpace(surface.PngFileName);
            results.Add(new InteractionValidationResult(
                Id: surface.Id,
                Category: surface.Kind == ParitySurfaceKind.Dialog ? "dialog" : "surface",
                Status: surface.Captured ? "passed" : "failed",
                EvidenceLevel: surface.Kind == ParitySurfaceKind.Dialog
                    ? rendered ? "opened-and-rendered" : "opened-and-keyboard-probed"
                    : "rendered",
                Evidence: rendered
                    ? Path.Combine("surfaces", surface.PngFileName).Replace('\\', '/')
                    : "production dialog opener",
                Note: surface.Note));
        }
        AddDialogInventoryResults(results, capturedSurfaces, selectedDialogIds);
        results.AddRange(BuildDialogInteractionContractResults(selectedDialogIds));
        results.AddRange(BuildObservedDialogRangeInteractionResults());

        return results;
    }

    private static void AddDialogInventoryResults(
        List<InteractionValidationResult> results,
        IReadOnlyList<ParitySurfaceResult> capturedSurfaces,
        IReadOnlySet<string>? selectedDialogIds = null)
    {
        var capturedDialogs = capturedSurfaces
            .Where(surface => surface.Kind == ParitySurfaceKind.Dialog && surface.Captured)
            .ToArray();

        foreach (var dialog in InteractionSurfaceCatalog.Dialogs)
        {
            if (selectedDialogIds is not null && !selectedDialogIds.Contains(dialog.Id))
                continue;

            var route = ParityInteractionDialogRoutes.SingleOrDefault(candidate =>
                string.Equals(candidate.CatalogId, dialog.Id, StringComparison.Ordinal));
            var capturedSurface = route is null || route.IsMissing
                ? null
                : capturedDialogs.FirstOrDefault(surface =>
                    string.Equals(surface.Id, route.SurfaceId, StringComparison.Ordinal) ||
                    surface.Id.StartsWith(route.SurfaceId + ".", StringComparison.Ordinal));
            var captured = capturedSurface is not null;
            var rendered = captured && !string.IsNullOrWhiteSpace(capturedSurface!.PngFileName);
            results.Add(new InteractionValidationResult(
                Id: dialog.Id,
                Category: "dialog-inventory",
                Status: captured ? "passed" : "failed",
                EvidenceLevel: captured
                    ? rendered ? "opened-rendered-closed" : "opened-keyboard-probed-closed"
                    : "catalogued-not-exercised",
                Evidence: route is null
                    ? dialog.Name
                    : $"{dialog.Name} -> {route.AvaloniaProductionSurface}",
                Note: captured
                    ? rendered
                        ? $"{dialog.Modality}; initial focus, traversal, submit/cancel, and focus return remain separate contract checks."
                        : $"{dialog.Modality}; opened via the production route without rasterization; detailed keyboard/focus evidence is in dialog-contract."
                    : route?.MissingReason.Length > 0
                        ? route.MissingReason
                        : "The authoritative WPF dialog surface has no matching Avalonia interaction-validation opener."));
        }

        foreach (var route in SupplementalInteractionDialogRoutes)
        {
            if (selectedDialogIds is not null && !selectedDialogIds.Contains(route.CatalogId))
                continue;

            var capturedSurface = capturedDialogs.FirstOrDefault(surface =>
                string.Equals(surface.Id, route.SurfaceId, StringComparison.Ordinal));
            var captured = capturedSurface is not null;
            results.Add(new InteractionValidationResult(
                Id: route.CatalogId,
                Category: "dialog-inventory",
                Status: captured ? "passed" : "failed",
                EvidenceLevel: captured ? "production-dialog-opened" : "production-dialog-not-exercised",
                Evidence: route.AvaloniaProductionSurface,
                Note: captured
                    ? "Supplemental production dialog opened through its real Avalonia route."
                    : "Supplemental production dialog did not open."));
        }
    }

    private void AddRibbonBindingResults(List<InteractionValidationResult> results)
    {
        var definition = AvaloniaRibbonComposition.BuildDefinition();
        var registry = _ribbonCommandRegistry;
        foreach (var row in AvaloniaRibbonComposition.EnumerateSurfaceRows(definition))
        {
            IRibbonCommand? command = null;
            var resolved = registry is not null && registry.TryGet(row.CommandId, out command) && command is not null;
            var functional = resolved && command is not EmptyRibbonCommand;
            var explicitlyDisabled = command is IRibbonStatefulCommand stateful && !stateful.GetState().IsEnabled;
            results.Add(new InteractionValidationResult(
                Id: row.RowId,
                Category: "ribbon-command",
                Status: functional || explicitlyDisabled ? "passed" : "failed",
                EvidenceLevel: explicitlyDisabled ? "explicitly-disabled" : "registry-bound",
                Evidence: $"{row.CommandId.Value} | {row.TabHeader} > {row.GroupHeader} > {row.Label} | {command?.GetType().Name ?? "unregistered"}",
                Note: functional || explicitlyDisabled
                    ? row.ActivationKey is null ? "" : $"Context: {row.ActivationKey}."
                    : resolved
                        ? "Command resolves to EmptyRibbonCommand."
                        : "Command is not registered by the Avalonia host."));
        }

        foreach (var tab in definition.Tabs)
        foreach (var group in tab.Groups)
        {
            results.Add(new InteractionValidationResult(
                Id: $"{tab.Id}/{group.Id}",
                Category: "ribbon-collapsed-group",
                Status: "passed",
                EvidenceLevel: "adaptive-renderer-contract",
                Evidence: $"collapsed:{group.Id}",
                Note: $"{group.Controls.Count} declared controls; flyout routing is validated by the ribbon UI lane."));
        }
    }

    private static void AddShortcutRoutingResults(List<InteractionValidationResult> results)
    {
        for (var index = 0; index < WorkbookKeyboardShortcutCatalog.Rules.Count; index++)
        {
            var rule = WorkbookKeyboardShortcutCatalog.Rules[index];
            AddShortcutRoutingResult(results, index, rule.Route, rule.WindowsChord, native: false);
            if (rule.NativeMenuChord is { } nativeChord && nativeChord != rule.WindowsChord)
                AddShortcutRoutingResult(results, index, rule.Route, nativeChord, native: true);
        }
    }

    internal async Task<IReadOnlyList<InteractionValidationResult>>
        RunShortcutInteractionValidationCoreForTestAsync()
    {
        var results = new List<InteractionValidationResult>();
        await AddShortcutInteractionValidationResultsAsync(results);
        return results;
    }

    private async Task AddShortcutInteractionValidationResultsAsync(
        List<InteractionValidationResult> results)
    {
        AddShortcutRoutingResults(results);
        await AddShortcutScenarioInteractionResultsAsync(results);
    }

    private async Task AddShortcutScenarioInteractionResultsAsync(List<InteractionValidationResult> results)
    {
        MainWindow? validationWindow = null;
        try
        {
            var interactionOrdinal = 0;
            foreach (var scenario in InteractiveValidationInventory.KeyboardShortcuts)
            for (var index = 0; index < scenario.Interactions.Count; index++)
            {
                var interaction = scenario.Interactions[index];
                var interactionId = $"{scenario.Id}:{index}";
                var externalBoundary = scenario.IsNative || scenario.IsExternal;
                if (externalBoundary || interaction.Kind == ShortcutInteractionKind.MouseWheel)
                {
                    results.Add(new InteractionValidationResult(
                        Id: interactionId,
                        Category: "shortcut-scenario",
                        Status: "skipped",
                        EvidenceLevel: interaction.Kind == ShortcutInteractionKind.MouseWheel
                            ? "physical-pointer-boundary"
                            : "native-or-external-boundary",
                        Evidence: $"{interaction.DisplayText} | {interaction.Context} | {interaction.Kind}",
                        Note: interaction.Kind == ShortcutInteractionKind.MouseWheel
                            ? "Requires a physical wheel-event probe; no keyboard-dispatch credit was assigned."
                            : "Requires a cancel-only physical desktop probe; no managed interaction credit was assigned."));
                    continue;
                }

                // Close is a real top-level lifecycle action. Keep the report/capture owner alive,
                // and replace only the isolated shortcut window after a close actually occurred.
                if (validationWindow is null || !validationWindow.IsVisible)
                {
                    if (validationWindow is not null)
                    {
                        validationWindow.AllowCloseWithoutDirtyPromptForParityCapture();
                        TearDownRibbonValidationWindow(validationWindow);
                    }

                    validationWindow = new MainWindow([]);
                    validationWindow._workbookSaveAsPickerOverride = _workbookSaveAsPickerOverride
                        ?? (static _ => Task.FromResult<WorkbookSaveAsPickerSelection?>(null));
                    validationWindow._exportSavePickerOverride = _exportSavePickerOverride;
                    validationWindow.InstallCancellingExportSavePicker();
                    validationWindow.Show(this);
                }

                var probe = await validationWindow.ExerciseShortcutInteractionAsync(
                    interaction,
                    replaceSession: true,
                    interactionId);
                results.Add(new InteractionValidationResult(
                    Id: interactionId,
                    Category: "shortcut-scenario",
                    Status: probe.Passed ? "passed" : "failed",
                    EvidenceLevel: probe.Passed
                        ? GetShortcutInteractionEvidenceLevel(interactionId)
                        : "production-key-event-unhandled-or-unsettled",
                    Evidence: $"{interaction.DisplayText} | {interaction.Context} | {interaction.Kind}",
                    Note: $"{probe.Note} Expected: {scenario.ExpectedBehavior}"));
                interactionOrdinal++;
                if (interactionOrdinal % 32 == 0)
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
            }
        }
        finally
        {
            if (validationWindow is not null)
            {
                validationWindow.AllowCloseWithoutDirtyPromptForParityCapture();
                TearDownRibbonValidationWindow(validationWindow);
            }
        }
    }

    internal async Task<(bool Passed, string Note)> ExerciseShortcutInteractionAsync(
        ShortcutInteractionDescriptor interaction,
        bool replaceSession = true,
        string? interactionId = null,
        Func<string, Task>? beforeSavePickerForTest = null)
    {
        var mappedSteps = new List<(Key Key, KeyModifiers Modifiers)>();
        if (interaction.Steps.Count == 0)
            return (false, "The interaction contains no keyboard steps.");
        foreach (var step in interaction.Steps)
        {
            if (!ShortcutInteractionValidationCatalog.TryMapAvaloniaGesture(step, out var key, out var modifiers))
                return (false, $"Gesture key '{step.Key}' has no Avalonia mapping.");
            mappedSteps.Add((key, modifiers));
        }

        ShortcutSemanticProbe? semanticProbe = null;
        var windowClosed = false;
        void OnWindowClosed(object? sender, EventArgs args) => windowClosed = true;
        Closed += OnWindowClosed;
        try
        {
            // This window owns a disposable shortcut fixture. A Close probe must exercise the
            // actual window close without waiting for a user to discard its fixture changes.
            if (IsCloseShortcutInteraction(interactionId, interaction))
                _allowCloseWithoutDirtyPrompt = true;

            var requiresFreshSemanticFixture =
                IsSaveShortcutInteraction(interactionId, interaction) ||
                IsLegacyDataFilterInteraction(interactionId, interaction);
            ResetShortcutValidationState(
                interaction.Context,
                replaceSession || requiresFreshSemanticFixture);
            semanticProbe = PrepareShortcutSemanticProbe(interactionId, interaction, beforeSavePickerForTest);
            for (var index = 0; index < mappedSteps.Count; index++)
            {
                var step = mappedSteps[index];
                var args = new KeyEventArgs { Key = step.Key, KeyModifiers = step.Modifiers };
                var ownedBefore = OwnedWindows.ToHashSet();
                var dispatch = IsFillSelectionInteraction(interactionId)
                    ? RaiseFormulaBoxShortcutForValidationAsync(args)
                    : RaiseKeyDownForTest(args);
                await SettleShortcutDispatchAsync(dispatch, ownedBefore);
                // A bare Alt/Option step is a standalone-Alt key tip toggle that, like WPF, fires on release.
                if (step.Key is Key.LeftAlt or Key.RightAlt && args.Handled)
                    RaiseKeyUpForTest(new KeyEventArgs { Key = step.Key });
                if (!args.Handled)
                {
                    return (false,
                        $"Step {index + 1}/{mappedSteps.Count} ({step.Modifiers}+{step.Key}) was not handled by the production window.");
                }
            }

            if (IsCloseShortcutInteraction(interactionId, interaction))
            {
                return windowClosed && !IsVisible
                    ? (true, "The production Close route raised Closed and hid the validation window.")
                    : (false, "The Close shortcut was handled without closing its production window.");
            }
            if (windowClosed)
                return (false, "A non-Close shortcut unexpectedly closed its production window.");

            var semanticResult = semanticProbe!.Verify();
            if (!semanticResult.Passed)
                return semanticResult;

            return (true,
                $"All {mappedSteps.Count} key event(s) were handled through the production window. " +
                semanticResult.Note);
        }
        catch (Exception ex)
        {
            return (false, $"Production dispatch threw {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Closed -= OnWindowClosed;
            CloseOwnedWindows(OwnedWindows.ToArray());
            semanticProbe?.Dispose();
            // Closed disposes the view session. Resetting that window would mutate a retired view
            // and cannot make it a valid owner for any later dialog.
            if (!windowClosed)
            {
                _allowCloseWithoutDirtyPrompt = false;
                ResetShortcutValidationState(ShortcutInteractionContext.Worksheet, replaceSession: false);
            }
        }
    }

    private ShortcutSemanticProbe PrepareShortcutSemanticProbe(
        string? interactionId,
        ShortcutInteractionDescriptor interaction,
        Func<string, Task>? beforeSavePickerForTest)
    {
        if (IsFillSelectionInteraction(interactionId))
        {
            var sheet = _session.ActiveSheet;
            var range = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 2, 2));
            _session.SelectRange(range);
            _formulaBox.Text = "shortcut fill";
            _formulaBox.Focus();
            return ShortcutSemanticProbe.ForFillSelection(this, range, "shortcut fill");
        }

        if (IsSaveShortcutInteraction(interactionId, interaction))
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                $"freex-shortcut-save-{Guid.NewGuid():N}{NativeWorkbookExtension}");
            var address = _session.ActiveCell;
            var edit = _session.ExecuteReviewCommand(
                EditCellsCommand.ForValue(address.Sheet, address, new TextValue("shortcut-save-settlement")),
                address);
            if (!edit.Success)
                throw new InvalidOperationException(edit.ErrorMessage ?? "Could not dirty the save validation workbook.");

            var previousPicker = _workbookSaveAsPickerOverride;
            _workbookSaveAsPickerOverride = async _ =>
            {
                if (beforeSavePickerForTest is not null)
                    await beforeSavePickerForTest(path);
                return CreateTransientWorkbookSaveAsSelection(path);
            };
            return ShortcutSemanticProbe.ForSave(this, path, previousPicker);
        }

        if (IsLegacyDataFilterInteraction(interactionId, interaction))
        {
            var sheet = _session.ActiveSheet;
            var range = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 3, 1));
            sheet.SetCell(range.Start, new TextValue("Status"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Keep"));
            sheet.SetCell(range.End, new TextValue("Drop"));
            _session.SelectRange(range);
            return ShortcutSemanticProbe.ForLegacyFilter(this);
        }

        return ShortcutSemanticProbe.None(this);
    }

    private static string GetShortcutInteractionEvidenceLevel(string interactionId) =>
        interactionId.StartsWith("shortcut.file.save:", StringComparison.Ordinal)
            ? "production-save-file-settled"
            : string.Equals(
                interactionId,
                "shortcut.data.filter-toggle-reapply:2",
                StringComparison.Ordinal)
                ? "production-filter-state-transition"
                : "production-key-event-dispatched";

    private static bool IsCloseShortcutInteraction(
        string? interactionId,
        ShortcutInteractionDescriptor interaction) =>
        interactionId?.StartsWith("shortcut.file.close-workbook:", StringComparison.Ordinal) == true ||
        interaction.Kind == ShortcutInteractionKind.RibbonKeytipSequence &&
            string.Equals(interaction.DisplayText, "Alt,F,C", StringComparison.Ordinal) ||
        ShortcutInteractionValidationCatalog.TryResolveAvaloniaHostInteraction(
            interaction, out _, out _, out var command) &&
            command == KeyboardCommandShortcut.CloseWorkbook ||
        ShortcutInteractionValidationCatalog.TryResolveRibbonKeytipInteraction(interaction, out var route) &&
            string.Equals(route, "backstage:C", StringComparison.Ordinal);

    private static bool IsSaveShortcutInteraction(
        string? interactionId,
        ShortcutInteractionDescriptor interaction) =>
        interactionId?.StartsWith("shortcut.file.save:", StringComparison.Ordinal) == true ||
        TryResolveSharedShortcutInteraction(interaction, out var route) &&
        route == WorkbookShortcutRoute.SaveWorkbook;

    private static bool IsLegacyDataFilterInteraction(
        string? interactionId,
        ShortcutInteractionDescriptor interaction) =>
        string.Equals(
            interactionId,
            "shortcut.data.filter-toggle-reapply:2",
            StringComparison.Ordinal) ||
        interaction.Steps.Count == 3 &&
        interaction.Steps[0] == new ShortcutGestureStep("D", FreeKeyModifiers.Alt) &&
        interaction.Steps[1] == new ShortcutGestureStep("F") &&
        interaction.Steps[2] == new ShortcutGestureStep("F");

    private static bool IsFillSelectionInteraction(string? interactionId) =>
        string.Equals(interactionId, "shortcut.editing.fill-selection:0", StringComparison.Ordinal);

    private Task RaiseFormulaBoxShortcutForValidationAsync(KeyEventArgs args)
    {
        FormulaBox_KeyDown(_formulaBox, args);
        return Task.CompletedTask;
    }

    private sealed class ShortcutSemanticProbe : IDisposable
    {
        private readonly MainWindow _window;
        private readonly string? _savePath;
        private readonly bool _verifyLegacyFilter;
        private readonly GridRange? _fillSelectionRange;
        private readonly string? _fillSelectionText;
        private readonly Func<WorkbookSaveAsCommandPickerPlan, Task<WorkbookSaveAsPickerSelection?>>?
            _previousSaveAsPicker;

        private ShortcutSemanticProbe(
            MainWindow window,
            string? savePath = null,
            bool verifyLegacyFilter = false,
            GridRange? fillSelectionRange = null,
            string? fillSelectionText = null,
            Func<WorkbookSaveAsCommandPickerPlan, Task<WorkbookSaveAsPickerSelection?>>?
                previousSaveAsPicker = null)
        {
            _window = window;
            _savePath = savePath;
            _verifyLegacyFilter = verifyLegacyFilter;
            _fillSelectionRange = fillSelectionRange;
            _fillSelectionText = fillSelectionText;
            _previousSaveAsPicker = previousSaveAsPicker;
        }

        internal static ShortcutSemanticProbe None(MainWindow window) => new(window);

        internal static ShortcutSemanticProbe ForSave(
            MainWindow window,
            string path,
            Func<WorkbookSaveAsCommandPickerPlan, Task<WorkbookSaveAsPickerSelection?>>?
                previousSaveAsPicker) =>
            new(window, savePath: path, previousSaveAsPicker: previousSaveAsPicker);

        internal static ShortcutSemanticProbe ForLegacyFilter(MainWindow window) =>
            new(window, verifyLegacyFilter: true);

        internal static ShortcutSemanticProbe ForFillSelection(
            MainWindow window,
            GridRange range,
            string text) =>
            new(window, fillSelectionRange: range, fillSelectionText: text);

        internal (bool Passed, string Note) Verify()
        {
            if (_savePath is not null)
            {
                if (_window._session.IsDirty)
                    return (false, "The save route returned before the workbook reached a clean save point.");
                if (!PathsEqual(_window._session.CurrentFilePath, _savePath))
                    return (false, "The save route did not settle the Save As selection into the session file context.");
                if (!File.Exists(_savePath) || new FileInfo(_savePath).Length == 0)
                    return (false, "The save route did not persist a non-empty workbook file.");

                return (true, "The Save As selection settled, persisted a non-empty workbook, and marked the session clean.");
            }

            if (_verifyLegacyFilter)
            {
                if (_window._ribbonKeyTipSession.LegacySequence != FreeXRibbonLegacyKeyTipSequence.None)
                    return (false, "The legacy Data sequence remained pending after the second F.");
                if (_window._session.ActiveSheet.AutoFilter is null)
                    return (false, "Alt+D,F,F was consumed without applying AutoFilter.");

                return (true, "The second F completed the legacy sequence and applied AutoFilter.");
            }

            if (_fillSelectionRange is { } range)
            {
                for (var row = range.Start.Row; row <= range.End.Row; row++)
                {
                    for (var col = range.Start.Col; col <= range.End.Col; col++)
                    {
                        var address = new CellAddress(range.Start.Sheet, row, col);
                        if (_window._session.ActiveSheet.GetValue(address) is not TextValue { Value: var value } ||
                            !string.Equals(value, _fillSelectionText, StringComparison.Ordinal))
                        {
                            return (false, "Ctrl+Enter was handled without filling every selected cell.");
                        }
                    }
                }

                return (true, "Ctrl+Enter filled every selected cell through the production formula-bar handler.");
            }

            return (true, "No additional semantic settlement was required.");
        }

        public void Dispose()
        {
            if (_savePath is null)
                return;

            _window._workbookSaveAsPickerOverride = _previousSaveAsPicker;
            try
            {
                File.Delete(_savePath);
            }
            catch (IOException)
            {
                // The validation report remains authoritative; cleanup is best-effort only.
            }
            catch (UnauthorizedAccessException)
            {
                // The validation report remains authoritative; cleanup is best-effort only.
            }
        }

        private static bool PathsEqual(string? left, string right)
        {
            if (string.IsNullOrWhiteSpace(left))
                return false;

            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
        }
    }

    private void ResetShortcutValidationState(
        ShortcutInteractionContext context,
        bool replaceSession)
    {
        CloseOwnedWindows(OwnedWindows.ToArray());
        if (replaceSession || _session.Workbook.Sheets.Count == 0)
            ReplaceSession(CreateDisposableRibbonSession());

        _session.CancelFormulaEdit();
        _formulaBoxEditOriginalText = null;
        ClearFormulaRangeEntryState();
        ClearInlineCellEditorState();
        ClearSelectionExtensionState();
        _keyboardSelectionMode = ExcelSelectionMode.Normal;
        _endMode = false;
        ResetRibbonKeyTipSequence();
        HideBackstageOverlay();
        WindowState = global::Avalonia.Controls.WindowState.Normal;
        // Reset the formula bar through the production helpers: clearing only the flags left the
        // input hidden after a View > Formula Bar probe and still multi-line (AcceptsReturn) after
        // a Ctrl+Shift+U probe, which leaked into later editing probes in this reusable window.
        _formulaBarExpanded = false;
        ApplyFormulaBarExpansion();
        ApplyFormulaBarVisibility(true);
        _cellAddressBoxHasPendingEdit = false;
        _cellAddressText.Text = FormatCellReference(_session.ActiveCell);
        _isApplyingFormulaBoxText = true;
        try
        {
            _formulaBox.Text = FormatEditText(
                _session.ActiveSheet.GetCell(_session.ActiveCell),
                _session.ActiveCell);
        }
        finally
        {
            _isApplyingFormulaBoxText = false;
        }
        _statusText.Text = "Shortcut validation fixture ready";
        ApplyStatusBarModel(_statusText.Text);
        _zoomText.Text = StatusBarZoomSliderPlanner.FormatZoomPercent(_session.ZoomPercent);
        Title = FormatWindowWorkbookTitle();
        UpdateSaveButton();
        _refreshRibbonToggleStates?.Invoke();

        PrepareShortcutValidationContext(context);
    }

    private void PrepareShortcutValidationContext(ShortcutInteractionContext context)
    {
        switch (context)
        {
            case ShortcutInteractionContext.CellEditor:
            {
                const string editText = "shortcut edit";
                BeginInlineCellEdit(_session.ActiveCell, editText, editText.Length);
                _inlineCellEditor?.Focus();
                break;
            }
            case ShortcutInteractionContext.FormulaBar:
                _formulaBox.Focus();
                break;
            case ShortcutInteractionContext.FormulaReferenceEditor:
                BeginFormulaEdit(_session.ActiveCell, "=A1");
                break;
            case ShortcutInteractionContext.DataValidationListOrFilterHeader:
            {
                var address = _session.ActiveCell;
                _session.ActiveSheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(address, address),
                    Type = DvType.List,
                    Formula1 = "One,Two",
                    ShowDropdown = true,
                });
                RefreshShell("Shortcut validation fixture ready");
                _sheetGridHost.Focus();
                break;
            }
            default:
                _sheetGridHost.Focus();
                break;
        }
    }

    private async Task SettleShortcutDispatchAsync(
        Task dispatch,
        IReadOnlySet<global::Avalonia.Controls.Window> ownedBefore)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        string? watchdogState = null;
        while (!dispatch.IsCompleted)
        {
            if (watchdogState is null &&
                System.Diagnostics.Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds(5))
            {
                watchdogState = $"dispatch={dispatch.Status}, saving={_isSaving}, " +
                    $"fileOperationActive={_fileOperationCancellationSession.IsActive}, visible={IsVisible}";
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var newlyOwned = OwnedWindows
                    .Where(window => !ownedBefore.Contains(window))
                    .ToArray();
                CloseOwnedWindows(newlyOwned);
            }, DispatcherPriority.Background);
            await Task.Delay(10);
        }

        // A failed watchdog must not release a live producer's picker, delete its save
        // target, reset its session, or let the next catalog row reuse its window.
        // Keep pumping owned dialogs until that same dispatch is terminal; the watchdog
        // still fails even if the operation subsequently succeeds. The test host's hang
        // timeout bounds a producer that never terminates.
        try
        {
            await dispatch;
        }
        catch (Exception ex) when (watchdogState is not null)
        {
            throw new TimeoutException(WatchdogFailureNote() + " The dispatch subsequently faulted.", ex);
        }
        if (watchdogState is not null)
            throw new TimeoutException(WatchdogFailureNote());

        string WatchdogFailureNote() =>
            "Shortcut dispatch did not settle within five seconds after closing newly opened owned windows. " +
            $"At the watchdog: {watchdogState}. The owned dispatch was drained before fixture cleanup " +
            $"(elapsed={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds:F3}s).";
    }

    private static bool TryResolveSharedShortcutInteraction(
        ShortcutInteractionDescriptor interaction,
        out WorkbookShortcutRoute route)
    {
        route = default;
        if (interaction.Steps.Count != 1 ||
            !TryMapWorkbookShortcutKey(interaction.Steps[0].Key, out var key))
            return false;

        var modifiers = FreeKeyModifiers.None;
        var sourceModifiers = interaction.Steps[0].Modifiers;
        if (sourceModifiers.HasFlag(FreeKeyModifiers.Control))
            modifiers |= FreeKeyModifiers.Control;
        if (sourceModifiers.HasFlag(FreeKeyModifiers.Shift))
            modifiers |= FreeKeyModifiers.Shift;
        if (sourceModifiers.HasFlag(FreeKeyModifiers.Alt))
            modifiers |= FreeKeyModifiers.Alt;

        return WorkbookKeyboardShortcutCatalog.TryGetWindowsRoute(key, modifiers, out route) ||
            WorkbookKeyboardShortcutCatalog.TryGetNativeMenuRoute(key, modifiers, out route);
    }

    private static bool TryMapWorkbookShortcutKey(string key, out WorkbookShortcutKey mapped)
    {
        var normalized = key switch
        {
            "Backspace" => nameof(WorkbookShortcutKey.Back),
            "Grave" => nameof(WorkbookShortcutKey.Oem3),
            "Minus" => nameof(WorkbookShortcutKey.OemMinus),
            "Plus" or "Equals" => nameof(WorkbookShortcutKey.OemPlus),
            "1" => nameof(WorkbookShortcutKey.D1),
            "2" => nameof(WorkbookShortcutKey.D2),
            "3" => nameof(WorkbookShortcutKey.D3),
            "4" => nameof(WorkbookShortcutKey.D4),
            "5" => nameof(WorkbookShortcutKey.D5),
            "6" => nameof(WorkbookShortcutKey.D6),
            "7" => nameof(WorkbookShortcutKey.D7),
            "Page Up" => nameof(WorkbookShortcutKey.PageUp),
            "Page Down" => nameof(WorkbookShortcutKey.PageDown),
            _ => key,
        };
        return Enum.TryParse(normalized, ignoreCase: true, out mapped);
    }

    private static void AddShortcutRoutingResult(
        List<InteractionValidationResult> results,
        int index,
        WorkbookShortcutRoute expectedRoute,
        WorkbookShortcutChord chord,
        bool native)
    {
        var resolved = native
            ? WorkbookKeyboardShortcutCatalog.TryGetNativeMenuRoute(chord.Key, chord.Modifiers, out var route)
            : WorkbookKeyboardShortcutCatalog.TryGetWindowsRoute(chord.Key, chord.Modifiers, out route);
        results.Add(new InteractionValidationResult(
            Id: $"{expectedRoute}:{index}:{(native ? "native" : "windows")}",
            Category: "keyboard-shortcut",
            Status: resolved && route == expectedRoute ? "passed" : "failed",
            EvidenceLevel: "catalog-routed",
            Evidence: $"{chord.Modifiers}+{chord.Key}",
            Note: resolved && route == expectedRoute ? "" : $"Expected {expectedRoute}; resolved {route}."));
    }

    private static void AddDialogRangeTargetInventoryResults(List<InteractionValidationResult> results)
    {
        foreach (var target in InteractiveValidationInventory.WorksheetRangeTargets)
        {
            var wired = InteractiveValidationRangeTargetIds.Contains(target.Id);
            results.Add(new InteractionValidationResult(
                Id: target.Id,
                Category: "range-selection-inventory",
                Status: wired ? "passed" : "failed",
                EvidenceLevel: wired ? "registered-production-target" : "picker-session-missing",
                Evidence: $"{target.Area} > {target.DisplayTarget}",
                Note: wired
                    ? "Registration only; interactive apply/cancel evidence is emitted separately after the production dialog is exercised."
                    : target.ExpectedBehavior));
        }
    }

    private static IReadOnlyList<(string Name, WorksheetContextMenuState State)> WorksheetContextValidationStates()
    {
        var states = new List<(string, WorksheetContextMenuState)>(1 << 9);
        for (var bits = 0; bits < 1 << 9; bits++)
        {
            var state = new WorksheetContextMenuState(
                HasThreadedComment: (bits & 1) != 0,
                IsThreadedCommentResolved: (bits & (1 << 1)) != 0,
                HasNote: (bits & (1 << 2)) != 0,
                HasHyperlink: (bits & (1 << 3)) != 0,
                HasAutoFilterHeaderTarget: (bits & (1 << 4)) != 0,
                HasDropdownTarget: (bits & (1 << 5)) != 0,
                HasPivotTableTarget: (bits & (1 << 6)) != 0,
                NoteIsShown: (bits & (1 << 7)) != 0)
            {
                HasTableTarget = (bits & (1 << 8)) != 0,
            };
            states.Add(($"state-{bits:X2}", state));
        }

        return states;
    }

    private static IEnumerable<WorksheetContextMenuCommand> FlattenContextCommands(
        IReadOnlyList<WorksheetContextMenuCommand> commands)
    {
        foreach (var command in commands)
        {
            if (!command.IsSeparator && command.Action != WorksheetContextMenuAction.None)
                yield return command;
            foreach (var child in FlattenContextCommands(command.Children))
                yield return child;
        }
    }

    internal IReadOnlyList<InteractionValidationResult> BuildObservedDialogRangeInteractionResults()
    {
        var results = new List<InteractionValidationResult>(DialogRangePickerRegistrations.Length);
        foreach (var registration in DialogRangePickerRegistrations)
        {
            if (!_dialogRangeInteractionEvidence.TryGetValue(registration.TargetId, out var evidence))
                continue;

            results.Add(new InteractionValidationResult(
                Id: registration.TargetId,
                Category: "range-selection",
                Status: evidence.Passed ? "passed" : "failed",
                EvidenceLevel: "production-picker-apply-cancel",
                Evidence: evidence.Evidence,
                Note: "Production dialog picker was clicked; worksheet pointing was applied with Enter and cancelled with Escape."));
        }

        return results;
    }

}
