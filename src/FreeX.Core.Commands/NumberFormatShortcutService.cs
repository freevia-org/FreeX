namespace FreeX.Core.Commands;

public enum NumberFormatShortcut
{
    General,
    Number,
    Currency,
    Percentage,
    Date,
    Time,
    Scientific
}

public static class NumberFormatShortcutService
{
    public static string GetFormat(NumberFormatShortcut shortcut) => shortcut switch
    {
        NumberFormatShortcut.General => "General",
        NumberFormatShortcut.Number => "#,##0.00",
        // Excel's Ctrl+Shift+$ / Ctrl+Shift+# write built-in formats 8 and 15 (en-US), not the
        // Home-tab "Currency"/"Short Date" choices; confirmed by saving the result from desktop Excel.
        NumberFormatShortcut.Currency => "\"$\"#,##0.00_);[Red]\\(\"$\"#,##0.00\\)",
        NumberFormatShortcut.Percentage => "0%",
        NumberFormatShortcut.Date => "d-mmm-yy",
        NumberFormatShortcut.Time => "h:mm AM/PM",
        NumberFormatShortcut.Scientific => "0.00E+00",
        _ => "General"
    };
}
