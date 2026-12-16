using System.Text.Json.Serialization;
using Free.Shared.AppServices;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum AppOptionsEnterDirection
{
    Down,
    Right,
    Up,
    Left
}

public enum AppOptionsObjectDisplay
{
    All,
    Placeholders,
    Nothing
}

public sealed class AppOptions : INormalizableApplicationOptions, IStatusBarOptionVisibilityStore
{
    public const string DefaultFontNameFallback = WorkbookCreationDefaults.FontName;
    public const int DefaultFontSizeFallback = WorkbookCreationDefaults.FontSize;
    public const int MaxDefaultFontSize = WorkbookCreationDefaults.MaxFontSize;
    public const int MinDefaultSheetCount = WorkbookCreationDefaults.MinSheetCount;
    public const int MaxDefaultSheetCount = WorkbookCreationDefaults.MaxSheetCount;
    public const string XlsxDefaultFormat = ".xlsx";
    public const string FreeXWorkbookDefaultFormat = ".fxl";
    public const string LegacyJsonDefaultFormat = ".json";
    public const string SystemDefaultCultureName = "";
    public const string DefaultPdfExportLanguage = "en-US";

    public static IReadOnlyList<string> DefaultQuickAccessToolbarCommands { get; } =
    [
        "Save",
        "Undo",
        "Redo"
    ];

    public string DefaultFontName { get; set; } = DefaultFontNameFallback;
    public int DefaultFontSize { get; set; } = DefaultFontSizeFallback;
    public int DefaultSheetCount { get; set; } = 1;
    public string UserName { get; set; } = Environment.UserName;
    public bool CollapseRibbonAutomatically { get; set; }
    public bool ShowWorksheetContextMiniToolbar { get; set; } = true;
    public bool ShowScreenTips { get; set; } = true;

    public string AppLanguage { get; set; } = SystemDefaultCultureName;

    public List<string> SpellCheckCustomDictionaryWords { get; set; } = [];

    // Advanced — Excel's "Edit Custom Lists": user-defined sequences the fill handle continues
    // (for example Small, Medium, Large) and Sort can order by.
    public List<List<string>> CustomLists { get; set; } = [];

    public bool AutoCalculate { get; set; } = true;
    public bool UseR1C1ReferenceStyle { get; set; }

    // Formulas — Excel's "Formula AutoComplete" option controls the function/name suggestion list
    // while entering a formula. This is separate from Advanced's cell-value autocomplete setting.
    public bool EnableFormulaAutoComplete { get; set; } = true;

    // Ease of Access — Excel's "Show Quick Analysis options on selection" controls the
    // selection-edge affordance. Keep the existing behavior enabled for new profiles.
    public bool ShowQuickAnalysisOptionsOnSelection { get; set; } = true;

    // Formulas — parity with Excel's "Use GetPivotData functions for PivotTable references"
    // (File > Options > Formulas). When off, clicking a pivot cell while building a formula
    // inserts a plain A1-style reference instead of a GETPIVOTDATA(...) call.
    public bool GenerateGetPivotData { get; set; } = true;

    // Data — defaults applied only when a new PivotTable is created. Existing PivotTables keep
    // their own ReportLayout and AutofitColumnsOnUpdate settings.
    public PivotReportLayout NewPivotTableReportLayout { get; set; } = PivotReportLayout.Compact;
    public bool NewPivotTableAutofitColumnsOnUpdate { get; set; } = true;

    // Formulas — error checking. When off, the green error-checking triangles and the
    // background error scan are suppressed (parity with Excel's "Enable background error checking").
    public bool ErrorCheckingEnabled { get; set; } = true;

    // Proofing — spell-check ignore rules (parity with Excel's AutoCorrect / proofing options).
    public bool ProofingIgnoreUppercase { get; set; } = true;
    public bool ProofingIgnoreNumbers { get; set; } = true;
    public bool ProofingFlagRepeatedWords { get; set; } = true;

    public bool ShowFormulaBar { get; set; } = true;
    public bool FormulaBarExpanded { get; set; }
    public bool MoveSelectionAfterEnter { get; set; } = true;
    public AppOptionsEnterDirection AfterEnterDirection { get; set; } = AppOptionsEnterDirection.Down;
    public bool EnableFillHandleAndCellDragAndDrop { get; set; } = true;

    // Advanced — editing options. Parity with Excel's "Enable AutoComplete for cell values": while
    // typing a plain text entry, offers to complete it from a matching entry already in the same
    // column (see FreeX.Core.Commands.CellValueAutoCompleteSuggester).
    public bool EnableAutoCompleteForCellValues { get; set; } = true;

    // Advanced — editing options. Parity with Excel's "Automatically Flash Fill": while typing next
    // to data, a detected pattern is previewed as grey ghost cells (Enter/Tab accepts, Esc dismisses;
    // see FreeX.App.Presentation.Editing.FlashFillSuggestionPlanner).
    public bool AutomaticallyFlashFill { get; set; } = true;
    public bool ShowGridlines { get; set; } = true;
    public bool ShowHeadings { get; set; } = true;
    public AppOptionsObjectDisplay ObjectsDisplay { get; set; } = AppOptionsObjectDisplay.All;

    public bool StatusBarShowCellMode { get; set; } = true;
    public bool StatusBarShowEndMode { get; set; }
    public bool StatusBarShowSelectionMode { get; set; }
    public bool StatusBarShowPageNumber { get; set; }
    public bool StatusBarShowAverage { get; set; } = true;
    public bool StatusBarShowCount { get; set; } = true;
    public bool StatusBarShowNumericalCount { get; set; }
    public bool StatusBarShowMinimum { get; set; }
    public bool StatusBarShowMaximum { get; set; }
    public bool StatusBarShowSum { get; set; } = true;
    public bool StatusBarShowViewShortcuts { get; set; } = true;
    public bool StatusBarShowZoom { get; set; } = true;
    public bool StatusBarShowZoomSlider { get; set; } = true;

    public string DefaultFormat { get; set; } = XlsxDefaultFormat;

    public bool ShowQuickAccessToolbar { get; set; } = true;
    public bool ShowQuickAccessToolbarCommandLabels { get; set; }
    public bool QuickAccessToolbarBelowRibbon { get; set; }
    public List<string> QuickAccessToolbarCommands { get; set; } =
        DefaultQuickAccessToolbarCommands.ToList();

    public bool CrashAnalyticsEnabled { get; set; }
    public bool CrashAnalyticsPrompted { get; set; }

    public string PdfExportLanguage { get; set; } = DefaultPdfExportLanguage;

    [JsonIgnore]
    public string? LastPersistenceError { get; private set; }

    /// <inheritdoc cref="INormalizableApplicationOptions.Normalize"/>
    public void Normalize() => NormalizePersistedCollections();

    /// <summary>
    /// Replaces this runtime snapshot with another normalized snapshot while preserving object identity.
    /// Shells and sibling windows can retain one live reference as the options session adopts reloads.
    /// </summary>
    public void CopyFrom(AppOptions source)
    {
        ArgumentNullException.ThrowIfNull(source);

        DefaultFontName = source.DefaultFontName;
        DefaultFontSize = source.DefaultFontSize;
        DefaultSheetCount = source.DefaultSheetCount;
        UserName = source.UserName;
        CollapseRibbonAutomatically = source.CollapseRibbonAutomatically;
        ShowWorksheetContextMiniToolbar = source.ShowWorksheetContextMiniToolbar;
        ShowScreenTips = source.ShowScreenTips;
        AppLanguage = source.AppLanguage;
        SpellCheckCustomDictionaryWords = source.SpellCheckCustomDictionaryWords.ToList();
        CustomLists = source.CustomLists.Select(list => list.ToList()).ToList();
        AutoCalculate = source.AutoCalculate;
        UseR1C1ReferenceStyle = source.UseR1C1ReferenceStyle;
        EnableFormulaAutoComplete = source.EnableFormulaAutoComplete;
        ShowQuickAnalysisOptionsOnSelection = source.ShowQuickAnalysisOptionsOnSelection;
        GenerateGetPivotData = source.GenerateGetPivotData;
        NewPivotTableReportLayout = source.NewPivotTableReportLayout;
        NewPivotTableAutofitColumnsOnUpdate = source.NewPivotTableAutofitColumnsOnUpdate;
        ErrorCheckingEnabled = source.ErrorCheckingEnabled;
        ProofingIgnoreUppercase = source.ProofingIgnoreUppercase;
        ProofingIgnoreNumbers = source.ProofingIgnoreNumbers;
        ProofingFlagRepeatedWords = source.ProofingFlagRepeatedWords;
        ShowFormulaBar = source.ShowFormulaBar;
        FormulaBarExpanded = source.FormulaBarExpanded;
        MoveSelectionAfterEnter = source.MoveSelectionAfterEnter;
        AfterEnterDirection = source.AfterEnterDirection;
        EnableFillHandleAndCellDragAndDrop = source.EnableFillHandleAndCellDragAndDrop;
        EnableAutoCompleteForCellValues = source.EnableAutoCompleteForCellValues;
        AutomaticallyFlashFill = source.AutomaticallyFlashFill;
        ShowGridlines = source.ShowGridlines;
        ShowHeadings = source.ShowHeadings;
        ObjectsDisplay = source.ObjectsDisplay;
        StatusBarShowCellMode = source.StatusBarShowCellMode;
        StatusBarShowEndMode = source.StatusBarShowEndMode;
        StatusBarShowSelectionMode = source.StatusBarShowSelectionMode;
        StatusBarShowPageNumber = source.StatusBarShowPageNumber;
        StatusBarShowAverage = source.StatusBarShowAverage;
        StatusBarShowCount = source.StatusBarShowCount;
        StatusBarShowNumericalCount = source.StatusBarShowNumericalCount;
        StatusBarShowMinimum = source.StatusBarShowMinimum;
        StatusBarShowMaximum = source.StatusBarShowMaximum;
        StatusBarShowSum = source.StatusBarShowSum;
        StatusBarShowViewShortcuts = source.StatusBarShowViewShortcuts;
        StatusBarShowZoom = source.StatusBarShowZoom;
        StatusBarShowZoomSlider = source.StatusBarShowZoomSlider;
        DefaultFormat = source.DefaultFormat;
        ShowQuickAccessToolbar = source.ShowQuickAccessToolbar;
        ShowQuickAccessToolbarCommandLabels = source.ShowQuickAccessToolbarCommandLabels;
        QuickAccessToolbarBelowRibbon = source.QuickAccessToolbarBelowRibbon;
        QuickAccessToolbarCommands = source.QuickAccessToolbarCommands.ToList();
        CrashAnalyticsEnabled = source.CrashAnalyticsEnabled;
        CrashAnalyticsPrompted = source.CrashAnalyticsPrompted;
        PdfExportLanguage = source.PdfExportLanguage;
        LastPersistenceError = source.LastPersistenceError;
        Normalize();
    }

    public AppOptions Clone()
    {
        var clone = new AppOptions();
        clone.CopyFrom(this);
        return clone;
    }

    public void NormalizePersistedCollections()
    {
        DefaultFontName = NormalizeDefaultFontName(DefaultFontName);
        DefaultFontSize = NormalizeDefaultFontSize(DefaultFontSize);
        DefaultFormat = NormalizeDefaultFormat(DefaultFormat);
        DefaultSheetCount = NormalizeDefaultSheetCount(DefaultSheetCount);
        UserName = NormalizeUserName(UserName);
        SpellCheckCustomDictionaryWords = NormalizeSpellCheckCustomDictionaryWords(SpellCheckCustomDictionaryWords);
        CustomLists = NormalizeCustomLists(CustomLists);
        QuickAccessToolbarCommands = NormalizeQuickAccessToolbarCommands(QuickAccessToolbarCommands);
        if (!Enum.IsDefined(NewPivotTableReportLayout))
            NewPivotTableReportLayout = PivotReportLayout.Compact;
    }

    public static string NormalizeDefaultFontName(string? fontName) =>
        WorkbookCreationDefaults.NormalizeFontName(fontName);

    public static int NormalizeDefaultFontSize(int fontSize) =>
        WorkbookCreationDefaults.NormalizeFontSize(fontSize);

    public static int NormalizeDefaultSheetCount(int sheetCount) =>
        WorkbookCreationDefaults.NormalizeSheetCount(sheetCount);

    public static string NormalizeUserName(string? userName) =>
        WorkbookCreationDefaults.NormalizeUserName(userName);

    public static string NormalizeDefaultFormat(string? extension)
    {
        var normalized = string.IsNullOrWhiteSpace(extension)
            ? XlsxDefaultFormat
            : FileFormatResolver.NormalizeExtension(extension);

        if (string.Equals(normalized, LegacyJsonDefaultFormat, StringComparison.OrdinalIgnoreCase))
            return FreeXWorkbookDefaultFormat;

        return string.Equals(normalized, FreeXWorkbookDefaultFormat, StringComparison.OrdinalIgnoreCase)
            ? FreeXWorkbookDefaultFormat
            : XlsxDefaultFormat;
    }

    public static List<string> NormalizeSpellCheckCustomDictionaryWords(IEnumerable<string>? words)
    {
        if (words is null)
            return [];

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in words)
        {
            var value = NormalizeSpellCheckCustomDictionaryWord(word);
            if (value is null || !seen.Add(value))
                continue;

            normalized.Add(value);
        }

        normalized.Sort(StringComparer.OrdinalIgnoreCase);
        return normalized;
    }

    /// <summary>Trims entries, drops blanks, and drops lists with fewer than two entries or that repeat an earlier list.</summary>
    public static List<List<string>> NormalizeCustomLists(IEnumerable<IEnumerable<string>?>? lists)
    {
        var result = new List<List<string>>();
        if (lists is null)
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in lists)
        {
            var entries = (list ?? []).Select(e => e?.Trim() ?? "").Where(e => e.Length > 0).ToList();
            if (entries.Count < 2 || !seen.Add(string.Join("", entries)))
                continue;

            result.Add(entries);
        }

        return result;
    }

    public static string? NormalizeSpellCheckCustomDictionaryWord(string? word)
    {
        var value = word?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static List<string> NormalizeQuickAccessToolbarCommands(IEnumerable<string>? commandIds) =>
        commandIds?.ToList() ?? DefaultQuickAccessToolbarCommands.ToList();

    internal void SetPersistenceError(string? error)
    {
        LastPersistenceError = error;
    }
}
