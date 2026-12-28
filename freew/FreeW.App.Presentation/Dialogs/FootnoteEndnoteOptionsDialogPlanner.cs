using System.Globalization;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

public enum FootnoteEndnoteOptionsDialogField
{
    FootnoteStartAt,
    EndnoteStartAt
}

public enum FootnoteEndnoteNoteKind
{
    Footnote,
    Endnote,
}

public enum FootnoteEndnoteFieldKind
{
    NumberFormat,
    StartAt,
    Numbering,
}

public sealed record FootnoteEndnoteFieldSpec(
    FootnoteEndnoteFieldKind Kind,
    string Label,
    string AutomationId,
    double MinWidth = 0);

public sealed record FootnoteEndnoteSectionSpec(
    FootnoteEndnoteNoteKind Kind,
    string Label,
    string AutomationId,
    FootnoteEndnoteOptionsDialogField StartAtValidationField,
    IReadOnlyList<FootnoteEndnoteFieldSpec> Fields)
{
    public FootnoteEndnoteFieldSpec Field(FootnoteEndnoteFieldKind kind) =>
        Fields.First(field => field.Kind == kind);
}

public sealed record FootnoteEndnoteSurfaceSpec(
    string Title,
    double DialogWidth,
    double OuterMargin,
    double SectionHeaderBottomMargin,
    double FieldVerticalMargin,
    double LabelFieldGap,
    double SeparatorTopMargin,
    double SeparatorBottomMargin,
    double ActionTopMargin,
    double ButtonWidth,
    IReadOnlyList<FootnoteEndnoteSectionSpec> Sections)
{
    public FootnoteEndnoteSectionSpec Section(FootnoteEndnoteNoteKind kind) =>
        Sections.First(section => section.Kind == kind);
}

public sealed record FootnoteEndnoteOptionsChoice<TValue>(string Label, TValue Value);

public sealed record FootnoteEndnoteOptionsInitialState(
    int FootnoteFormatIndex,
    string FootnoteStartAtText,
    int FootnoteRestartIndex,
    int EndnoteFormatIndex,
    string EndnoteStartAtText,
    int EndnoteRestartIndex)
{
    public int FormatIndex(FootnoteEndnoteNoteKind kind) => kind switch
    {
        FootnoteEndnoteNoteKind.Footnote => FootnoteFormatIndex,
        FootnoteEndnoteNoteKind.Endnote => EndnoteFormatIndex,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public string StartAtText(FootnoteEndnoteNoteKind kind) => kind switch
    {
        FootnoteEndnoteNoteKind.Footnote => FootnoteStartAtText,
        FootnoteEndnoteNoteKind.Endnote => EndnoteStartAtText,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public int RestartIndex(FootnoteEndnoteNoteKind kind) => kind switch
    {
        FootnoteEndnoteNoteKind.Footnote => FootnoteRestartIndex,
        FootnoteEndnoteNoteKind.Endnote => EndnoteRestartIndex,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

public sealed record FootnoteEndnoteOptionsDialogInput(
    int FootnoteFormatIndex,
    string? FootnoteStartAtText,
    int FootnoteRestartIndex,
    int EndnoteFormatIndex,
    string? EndnoteStartAtText,
    int EndnoteRestartIndex);

public sealed record FootnoteEndnoteOptionsValidation(
    FootnoteEndnoteOptionsDialogField Field,
    string Message);

public sealed record FootnoteEndnoteOptionsDialogResult(
    NoteNumberFormat FootnoteFormat,
    int FootnoteStartAt,
    NoteNumberRestart FootnoteRestart,
    NoteNumberFormat EndnoteFormat,
    int EndnoteStartAt,
    NoteNumberRestart EndnoteRestart);

public static class FootnoteEndnoteOptionsDialogPlanner
{
    public const string Title = "Footnote and Endnote";
    // Keep the host layouts on one compact, WPF-authority metric set. These values are presentation
    // policy, so the WPF and Avalonia adapters can consume them without referencing either UI toolkit.
    public const int DialogWidth = 380;
    public const int OuterMargin = 14;
    public const int SectionHeaderBottomMargin = 4;
    public const int FieldVerticalMargin = 4;
    public const int LabelFieldGap = 8;
    public const int SeparatorTopMargin = 10;
    public const int SeparatorBottomMargin = 8;
    public const int ActionTopMargin = 14;
    public const int ButtonWidth = 72;
    public const int StartAtMinWidth = 60;
    public const string FootnotesSectionLabel = "Footnotes";
    public const string EndnotesSectionLabel = "Endnotes";
    public const string NumberFormatLabel = "Number format:";
    public const string StartAtLabel = "Start at:";
    public const string NumberingLabel = "Numbering:";
    public const string PositiveStartAtMessage = "Enter a positive integer for the start-at values.";

    public static FootnoteEndnoteSurfaceSpec Surface { get; } = new(
        Title,
        DialogWidth,
        OuterMargin,
        SectionHeaderBottomMargin,
        FieldVerticalMargin,
        LabelFieldGap,
        SeparatorTopMargin,
        SeparatorBottomMargin,
        ActionTopMargin,
        ButtonWidth,
        [
            new(
                FootnoteEndnoteNoteKind.Footnote,
                FootnotesSectionLabel,
                "FootnoteOptionsSection",
                FootnoteEndnoteOptionsDialogField.FootnoteStartAt,
                [
                    new(FootnoteEndnoteFieldKind.NumberFormat, NumberFormatLabel, "FootnoteNumberFormatComboBox"),
                    new(FootnoteEndnoteFieldKind.StartAt, StartAtLabel, "FootnoteStartAtTextBox", StartAtMinWidth),
                    new(FootnoteEndnoteFieldKind.Numbering, NumberingLabel, "FootnoteNumberingComboBox"),
                ]),
            new(
                FootnoteEndnoteNoteKind.Endnote,
                EndnotesSectionLabel,
                "EndnoteOptionsSection",
                FootnoteEndnoteOptionsDialogField.EndnoteStartAt,
                [
                    new(FootnoteEndnoteFieldKind.NumberFormat, NumberFormatLabel, "EndnoteNumberFormatComboBox"),
                    new(FootnoteEndnoteFieldKind.StartAt, StartAtLabel, "EndnoteStartAtTextBox", StartAtMinWidth),
                    new(FootnoteEndnoteFieldKind.Numbering, NumberingLabel, "EndnoteNumberingComboBox"),
                ]),
        ]);

    public static readonly IReadOnlyList<FootnoteEndnoteOptionsChoice<NoteNumberFormat>> FormatItems =
    [
        new("1, 2, 3, \u2026", NoteNumberFormat.Decimal),
        new("i, ii, iii, \u2026", NoteNumberFormat.LowerRoman),
        new("I, II, III, \u2026", NoteNumberFormat.UpperRoman),
        new("a, b, c, \u2026", NoteNumberFormat.LowerLetter),
        new("A, B, C, \u2026", NoteNumberFormat.UpperLetter),
        new("*, \u2020, \u2021, \u2026", NoteNumberFormat.Chicago),
        new("01, 02, 03, ...", NoteNumberFormat.DecimalZero),
        new("1, 2, 3, ... (hexadecimal)", NoteNumberFormat.Hex),
        new("1st, 2nd, 3rd, ...", NoteNumberFormat.Ordinal),
        new("-1-, -2-, -3-, ...", NoteNumberFormat.NumberInDash),
        new("None", NoteNumberFormat.None),
        new("Full-width digits", NoteNumberFormat.DecimalFullWidth),
        new("Devanagari digits", NoteNumberFormat.HindiNumbers),
        new("Thai digits", NoteNumberFormat.ThaiNumbers),
        new("Imported format", NoteNumberFormat.Unrecognized),
    ];

    public static readonly IReadOnlyList<FootnoteEndnoteOptionsChoice<NoteNumberRestart>> FootnoteRestartItems =
    [
        new("Continuous", NoteNumberRestart.Continuous),
        new("Restart each section", NoteNumberRestart.EachSection),
        new("Restart each page", NoteNumberRestart.EachPage),
    ];

    public static readonly IReadOnlyList<FootnoteEndnoteOptionsChoice<NoteNumberRestart>> EndnoteRestartItems =
    [
        new("Continuous", NoteNumberRestart.Continuous),
        new("Restart each section", NoteNumberRestart.EachSection),
    ];

    public static FootnoteEndnoteOptionsDialogSession CreateSession(
        NoteNumberingOptions footnote,
        NoteNumberingOptions endnote,
        CultureInfo culture) =>
        new(footnote, endnote, culture);

    public static FootnoteEndnoteOptionsCommitPlan PlanCommit(
        FootnoteEndnoteOptionsDialogResult? result) =>
        new(result);

    public static FootnoteEndnoteOptionsInitialState BuildInitialState(
        NoteNumberingOptions footnote,
        NoteNumberingOptions endnote,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(footnote);
        ArgumentNullException.ThrowIfNull(endnote);
        ArgumentNullException.ThrowIfNull(culture);

        return new FootnoteEndnoteOptionsInitialState(
            FootnoteFormatIndex: IndexOf(FormatItems, footnote.NumberFormat),
            FootnoteStartAtText: FormatInteger(footnote.StartAt, culture),
            FootnoteRestartIndex: IndexOf(FootnoteRestartItems, footnote.NumberRestart),
            EndnoteFormatIndex: IndexOf(FormatItems, endnote.NumberFormat),
            EndnoteStartAtText: FormatInteger(endnote.StartAt, culture),
            EndnoteRestartIndex: IndexOf(EndnoteRestartItems, endnote.NumberRestart));
    }

    public static bool TryBuildResult(
        FootnoteEndnoteOptionsDialogInput input,
        CultureInfo culture,
        out FootnoteEndnoteOptionsDialogResult? result,
        out FootnoteEndnoteOptionsValidation? validation)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(culture);

        result = null;
        validation = null;

        if (!TryParsePositiveInteger(input.FootnoteStartAtText, culture, out var footnoteStartAt))
        {
            validation = new FootnoteEndnoteOptionsValidation(
                FootnoteEndnoteOptionsDialogField.FootnoteStartAt,
                PositiveStartAtMessage);
            return false;
        }

        if (!TryParsePositiveInteger(input.EndnoteStartAtText, culture, out var endnoteStartAt))
        {
            validation = new FootnoteEndnoteOptionsValidation(
                FootnoteEndnoteOptionsDialogField.EndnoteStartAt,
                PositiveStartAtMessage);
            return false;
        }

        result = new FootnoteEndnoteOptionsDialogResult(
            ChoiceAt(FormatItems, input.FootnoteFormatIndex).Value,
            footnoteStartAt,
            ChoiceAt(FootnoteRestartItems, input.FootnoteRestartIndex).Value,
            ChoiceAt(FormatItems, input.EndnoteFormatIndex).Value,
            endnoteStartAt,
            ChoiceAt(EndnoteRestartItems, input.EndnoteRestartIndex).Value);
        return true;
    }

    public static string FormatInteger(int value, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return value.ToString(culture);
    }

    private static bool TryParsePositiveInteger(string? text, CultureInfo culture, out int value)
    {
        var trimmed = (text ?? string.Empty).Trim();
        return int.TryParse(trimmed, NumberStyles.Integer, culture, out value) && value >= 1;
    }

    private static FootnoteEndnoteOptionsChoice<TValue> ChoiceAt<TValue>(
        IReadOnlyList<FootnoteEndnoteOptionsChoice<TValue>> choices,
        int index) =>
        choices[Math.Clamp(index, 0, choices.Count - 1)];

    private static int IndexOf<TValue>(
        IReadOnlyList<FootnoteEndnoteOptionsChoice<TValue>> choices,
        TValue value)
    {
        for (var i = 0; i < choices.Count; i++)
        {
            if (EqualityComparer<TValue>.Default.Equals(choices[i].Value, value))
                return i;
        }

        return 0;
    }
}
