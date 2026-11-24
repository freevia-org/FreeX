using FreeX.Core.Commands;

namespace FreeX.App.Services;

/// <summary>The session-wide options retained by Excel's Find and Replace dialog.</summary>
public sealed record FindReplaceDialogPreferences(
    FindWithin Within,
    FindSearchOrder SearchOrder,
    FindLookIn LookIn,
    bool MatchCase,
    bool MatchEntireCell)
{
    public static FindReplaceDialogPreferences Default { get; } = new(
        FindWithin.Sheet,
        FindSearchOrder.ByRows,
        FindLookIn.Formulas,
        MatchCase: false,
        MatchEntireCell: false);
}

/// <summary>
/// Stores Excel's application-session Find/Replace options. The UI updates this as the controls
/// change, so reopening the modeless dialog or switching workbook windows keeps the same scope.
/// </summary>
public sealed class FindReplaceDialogPreferenceStore
{
    private readonly object _gate = new();
    private FindReplaceDialogPreferences _current = FindReplaceDialogPreferences.Default;

    /// <summary>The single option store shared by all workbook windows in a desktop app process.</summary>
    public static FindReplaceDialogPreferenceStore Application { get; } = new();

    public FindReplaceDialogPreferences Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public void Update(FindReplaceDialogPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        lock (_gate)
            _current = preferences;
    }

    public void Reset() => Update(FindReplaceDialogPreferences.Default);
}
