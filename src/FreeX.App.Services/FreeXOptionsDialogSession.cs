using FreeX.App.Services.Ribbon;

namespace FreeX.App.Services;

/// <summary>
/// Renderer-neutral lifetime for the WPF and Avalonia FreeX Options dialogs. Native views render
/// controls and collect primitive values; this session owns the open snapshot, mutable dictionary
/// and Quick Access state, projection, merge, persistence, and runtime adoption.
/// </summary>
public sealed class FreeXOptionsDialogSession
{
    private readonly FreeXOptionsRuntimeSession _runtimeSession;

    internal FreeXOptionsDialogSession(
        FreeXOptionsRuntimeSession runtimeSession,
        AppOptions openSnapshot)
    {
        _runtimeSession = runtimeSession ?? throw new ArgumentNullException(nameof(runtimeSession));
        OpenSnapshot = openSnapshot ?? throw new ArgumentNullException(nameof(openSnapshot));
        QuickAccessToolbar = new QuickAccessToolbarOptionsSession(
            openSnapshot.QuickAccessToolbarCommands,
            openSnapshot.QuickAccessToolbarBelowRibbon,
            openSnapshot.ShowQuickAccessToolbar,
            openSnapshot.ShowQuickAccessToolbarCommandLabels);
        CustomDictionary = new CustomDictionaryEditorSession(
            openSnapshot.SpellCheckCustomDictionaryWords);
        EditedCustomLists = openSnapshot.CustomLists.Select(l => (IReadOnlyList<string>)l.ToList()).ToList();
    }

    public AppOptions OpenSnapshot { get; }

    public QuickAccessToolbarOptionsSession QuickAccessToolbar { get; }

    public CustomDictionaryEditorSession CustomDictionary { get; }

    /// <summary>The user's Custom Lists as edited in this dialog; starts as the open snapshot's lists.</summary>
    public IReadOnlyList<IReadOnlyList<string>> EditedCustomLists { get; set; } = [];

    public FreeXOptionsPersistenceResult Commit(
        OptionsDialogPlanner.OptionsDialogInput input,
        bool enableFillHandleAndCellDragAndDrop,
        bool enableAutoCompleteForCellValues,
        bool quickAccessToolbarBelowRibbon,
        bool? formulaBarExpanded = null,
        bool? showQuickAccessToolbar = null,
        bool? showQuickAccessToolbarCommandLabels = null) =>
        Commit(
            input,
            enableFillHandleAndCellDragAndDrop,
            enableAutoCompleteForCellValues,
            quickAccessToolbarBelowRibbon,
            formulaBarExpanded,
            automaticallyFlashFill: null,
            showQuickAccessToolbar,
            showQuickAccessToolbarCommandLabels);

    public FreeXOptionsPersistenceResult Commit(
        OptionsDialogPlanner.OptionsDialogInput input,
        bool enableFillHandleAndCellDragAndDrop,
        bool enableAutoCompleteForCellValues,
        bool quickAccessToolbarBelowRibbon,
        bool? formulaBarExpanded,
        bool? automaticallyFlashFill,
        bool? showQuickAccessToolbar = null,
        bool? showQuickAccessToolbarCommandLabels = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        QuickAccessToolbar.SetPlacement(quickAccessToolbarBelowRibbon);
        if (showQuickAccessToolbar is { } visible)
            QuickAccessToolbar.SetVisible(visible);
        if (showQuickAccessToolbarCommandLabels is { } showCommandLabels)
            QuickAccessToolbar.SetCommandLabels(showCommandLabels);
        var edited = OptionsDialogPlanner.Project(
            OpenSnapshot,
            input,
            new OptionsDialogPlanner.OptionsDialogSupplementalInput(
                enableFillHandleAndCellDragAndDrop,
                enableAutoCompleteForCellValues,
                QuickAccessToolbar.QuickAccessToolbarBelowRibbon,
                QuickAccessToolbar.CommandIds,
                CustomDictionary.Model.Words,
                formulaBarExpanded,
                QuickAccessToolbar.ShowQuickAccessToolbar,
                QuickAccessToolbar.ShowCommandLabels)
            {
                AutomaticallyFlashFill = automaticallyFlashFill,
            });

        edited.CustomLists = AppOptions.NormalizeCustomLists(EditedCustomLists);
        return _runtimeSession.CommitDialog(OpenSnapshot, edited);
    }
}
