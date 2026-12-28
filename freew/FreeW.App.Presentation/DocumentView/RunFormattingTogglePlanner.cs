using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Writes toggle intent without losing an inherited on value when switching it off.</summary>
public static class RunFormattingTogglePlanner
{
    public static RunFormatting Apply(
        RunFormatting direct, Func<RunFormatting, bool, RunFormatting> set, bool value)
    {
        ArgumentNullException.ThrowIfNull(direct);
        ArgumentNullException.ThrowIfNull(set);
        var on = set(direct, true);
        var off = set(direct, false);
        var flags = direct.ExplicitlyOff;
        void SetFlag(bool onValue, bool offValue, RunToggleOverrides flag)
        {
            if (onValue == offValue) return;
            flags = value ? flags & ~flag : flags | flag;
        }
        SetFlag(on.Bold, off.Bold, RunToggleOverrides.Bold);
        SetFlag(on.Italic, off.Italic, RunToggleOverrides.Italic);
        SetFlag(on.Underline, off.Underline, RunToggleOverrides.Underline);
        SetFlag(on.Strikethrough, off.Strikethrough, RunToggleOverrides.Strikethrough);
        SetFlag(on.AllCaps, off.AllCaps, RunToggleOverrides.AllCaps);
        SetFlag(on.SmallCaps, off.SmallCaps, RunToggleOverrides.SmallCaps);
        return (value ? on : off) with { ExplicitlyOff = flags };
    }
}
