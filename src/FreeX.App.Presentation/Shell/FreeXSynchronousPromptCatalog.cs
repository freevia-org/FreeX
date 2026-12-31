using Free.Shared.AppServices;
using Free.Shared.Localization;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Shell;

public enum FreeXSynchronousPromptKind
{
    DataValidation,
    ReadOnlyRecommended,
    ExternallyModifiedFile,
    LossyFormatFeatureLoss,
    LegacyFormatSaveLoss,
    UpdateReady,
    UpdateDiscardsOtherWindowChanges,
    UpdateApplyFailed,
    SortAdjacentData,
    RemoveDuplicatesAdjacentData,
    ConvertTableToRange,
    DeleteSheet,
    DeleteSheetBlocked,
    FillJustifyOverflow,
}

/// <summary>Renderer-neutral text, buttons, severity, and dismissal policy for a synchronous prompt.</summary>
public sealed record FreeXSynchronousPromptDescriptor(
    FreeXSynchronousPromptKind Kind,
    LocalizedTextDescriptor Title,
    LocalizedTextDescriptor Message,
    UserMessageButtons Buttons,
    UserMessageIcon Icon,
    UserMessageResult DismissedResult)
{
    public UserMessageRequest Resolve(
        Func<string, string> getText,
        Func<string, object?[], string> formatText) =>
        new(
            Message.Resolve(getText, formatText),
            Title.Resolve(getText, formatText),
            Buttons,
            Icon);
}

public sealed record UpdateReadyConfirmationPlan(
    string? Version,
    FreeXSynchronousPromptDescriptor Confirmation,
    LocalizedTextDescriptor ApplyingStatus,
    FreeXSynchronousPromptDescriptor OtherWindowsWarning,
    FreeXSynchronousPromptDescriptor ApplyFailed)
{
    public bool ShouldApply(UserMessageResult result) => result == UserMessageResult.Ok;

    // r188: Confirmation speaks for the window the user clicked in. Applying restarts the whole
    // PROCESS, so it also destroys unsaved work in every other open workbook -- none of which was
    // asked. Both shells must raise OtherWindowsWarning when any other window is dirty. It lives
    // here rather than in either shell because r187 fixed only the WPF handler and the Avalonia
    // twin kept the bug; a shared plan is what stops that happening a third time.
    public bool ShouldApplyDespiteOtherWindows(UserMessageResult result) => result == UserMessageResult.Ok;
}

/// <summary>Canonical prompt policy shared by the WPF and Avalonia FreeX renderers.</summary>
public static class FreeXSynchronousPromptCatalog
{
    public const string ReadOnlyRecommendedTitleResourceKey = "MainWindowMessage_ReadOnlyRecommendedTitle";
    public const string ReadOnlyRecommendedBodyResourceKey = "MainWindowMessage_ReadOnlyRecommendedBodyFormat";
    public const string ExternallyModifiedFileTitleResourceKey = "MainWindowMessage_ExternallyModifiedFileTitle";
    public const string ExternallyModifiedFileBodyResourceKey = "MainWindowMessage_ExternallyModifiedFileBody";
    public const string LossyFormatFeatureLossTitleResourceKey = "MainWindowMessage_LossyFormatFeatureLossTitle";
    public const string LossyFormatFeatureLossBodyResourceKey = "MainWindowMessage_LossyFormatFeatureLossBodyFormat";
    public const string LegacyFormatSaveLossTitleResourceKey = "MainWindowMessage_LegacyFormatSaveLossTitle";
    public const string LegacyFormatSaveLossBodyResourceKey = "MainWindowMessage_LegacyFormatSaveLossBodyFormat";
    public const string UpdateReadyTitleResourceKey = "MainWindowMessage_UpdateFreeXTitle";
    public const string UpdateReadyBodyResourceKey = "MainWindowMessage_UpdateReadyToInstallFormat";
    public const string UpdateApplyingStatusResourceKey = "MainLoc_RestartingToInstall";
    public const string UpdateDiscardsOtherWindowChangesBodyResourceKey = "MainWindowMessage_UpdateDiscardsOtherWindowChanges";
    public const string UpdateApplyFailedBodyResourceKey = "MainWindowMessage_UpdateApplyFailed";
    public const string SortAdjacentDataTitleResourceKey = "MainWindowMessage_SortAdjacentDataTitle";
    public const string SortAdjacentDataBodyResourceKey = "MainWindowMessage_SortAdjacentDataBody";

    public static FreeXSynchronousPromptDescriptor ForDataValidation(
        string title,
        string message,
        DvAlertStyle alertStyle) =>
        new(
            FreeXSynchronousPromptKind.DataValidation,
            LocalizedTextDescriptor.Literal(title),
            LocalizedTextDescriptor.Literal(message),
            alertStyle == DvAlertStyle.Information
                ? UserMessageButtons.OkCancel
                : UserMessageButtons.YesNoCancel,
            alertStyle switch
            {
                DvAlertStyle.Information => UserMessageIcon.Information,
                DvAlertStyle.Warning => UserMessageIcon.Warning,
                _ => UserMessageIcon.Error,
            },
            UserMessageResult.Cancel);

    public static FreeXSynchronousPromptDescriptor ForReadOnlyRecommended(string workbookName) =>
        new(
            FreeXSynchronousPromptKind.ReadOnlyRecommended,
            LocalizedTextDescriptor.Resource(ReadOnlyRecommendedTitleResourceKey),
            LocalizedTextDescriptor.Resource(ReadOnlyRecommendedBodyResourceKey, workbookName),
            UserMessageButtons.YesNo,
            UserMessageIcon.Question,
            UserMessageResult.No);

    public static FreeXSynchronousPromptDescriptor ForExternallyModifiedFile(string path) =>
        new(
            FreeXSynchronousPromptKind.ExternallyModifiedFile,
            LocalizedTextDescriptor.Resource(ExternallyModifiedFileTitleResourceKey),
            LocalizedTextDescriptor.Resource(ExternallyModifiedFileBodyResourceKey, Path.GetFileName(path)),
            UserMessageButtons.YesNo,
            UserMessageIcon.Warning,
            UserMessageResult.No);

    public static FreeXSynchronousPromptDescriptor ForLossyFormatFeatureLoss(string extension) =>
        new(
            FreeXSynchronousPromptKind.LossyFormatFeatureLoss,
            LocalizedTextDescriptor.Resource(LossyFormatFeatureLossTitleResourceKey),
            LocalizedTextDescriptor.Resource(
                LossyFormatFeatureLossBodyResourceKey,
                FileFormatResolver.SafeFileTypeFromExtension(extension).ToUpperInvariant()),
            UserMessageButtons.YesNo,
            UserMessageIcon.Warning,
            UserMessageResult.No);

    /// <summary>
    /// Excel's Compatibility Checker before an Excel 97-2003 save: what this save would lose, as the
    /// writer reported it. OK saves anyway; Cancel (and closing the prompt) leaves the file as it was.
    /// </summary>
    public static FreeXSynchronousPromptDescriptor ForLegacyFormatSaveLoss(IReadOnlyList<string> losses) =>
        new(
            FreeXSynchronousPromptKind.LegacyFormatSaveLoss,
            LocalizedTextDescriptor.Resource(LegacyFormatSaveLossTitleResourceKey),
            LocalizedTextDescriptor.Resource(
                LegacyFormatSaveLossBodyResourceKey,
                string.Join("\n", losses.Select(loss => "\u2022 " + loss))),
            UserMessageButtons.OkCancel,
            UserMessageIcon.Warning,
            UserMessageResult.Cancel);

    public static FreeXSynchronousPromptDescriptor ForFillJustifyOverflow(bool overwrites = false) =>
        new(
            FreeXSynchronousPromptKind.FillJustifyOverflow,
            LocalizedTextDescriptor.Resource("FillJustify_Title"),
            LocalizedTextDescriptor.Resource(overwrites ? "FillJustify_OverwritePrompt" : "FillJustify_Overflow"),
            UserMessageButtons.YesNo,
            UserMessageIcon.Warning,
            UserMessageResult.No);

    /// <summary>Prompts whether to include adjacent data when sorting.</summary>
    public static FreeXSynchronousPromptDescriptor ForSortAdjacentData() =>
        new(
            FreeXSynchronousPromptKind.SortAdjacentData,
            LocalizedTextDescriptor.Resource(SortAdjacentDataTitleResourceKey),
            LocalizedTextDescriptor.Resource(SortAdjacentDataBodyResourceKey),
            UserMessageButtons.YesNo,
            UserMessageIcon.Warning,
            UserMessageResult.No);

    public static FreeXSynchronousPromptDescriptor ForRemoveDuplicatesAdjacentData() =>
        new(
            FreeXSynchronousPromptKind.RemoveDuplicatesAdjacentData,
            LocalizedTextDescriptor.Resource("MainWindowMessage_RemoveDuplicatesTitle"),
            LocalizedTextDescriptor.Resource("MainWindowMessage_RemoveDuplicatesAdjacentDataBody"),
            UserMessageButtons.YesNoCancel,
            UserMessageIcon.Warning,
            UserMessageResult.Cancel);

    public static FreeXSynchronousPromptDescriptor ForConvertTableToRange() =>
        new(
            FreeXSynchronousPromptKind.ConvertTableToRange,
            LocalizedTextDescriptor.Resource("MainWindow_TooltipTitle_ConvertToRange"),
            LocalizedTextDescriptor.Resource("TableDesign_ConvertToRangeConfirmation"),
            UserMessageButtons.YesNo,
            UserMessageIcon.Question,
            UserMessageResult.No);

    /// <summary>Excel-style confirmation shown before deleting the active sheet selection.</summary>
    public static FreeXSynchronousPromptDescriptor ForDeleteSheet(string sheetName, int selectedSheetCount) =>
        new(
            FreeXSynchronousPromptKind.DeleteSheet,
            LocalizedTextDescriptor.Resource("MainWindowMessage_DeleteSheetTitle"),
            selectedSheetCount > 1
                ? LocalizedTextDescriptor.Resource("MainWindowMessage_DeleteSheetsPrompt", selectedSheetCount)
                : LocalizedTextDescriptor.Resource("MainWindowMessage_DeleteSheetPrompt", sheetName),
            UserMessageButtons.YesNo,
            UserMessageIcon.Question,
            UserMessageResult.No);

    /// <summary>A blocking warning for a sheet deletion that cannot leave a visible worksheet.</summary>
    public static FreeXSynchronousPromptDescriptor ForDeleteSheetBlocked(string? message = null) =>
        new(
            FreeXSynchronousPromptKind.DeleteSheetBlocked,
            LocalizedTextDescriptor.Resource("MainWindowMessage_DeleteSheetTitle"),
            message is null
                ? LocalizedTextDescriptor.Resource("MainWindowMessage_DeleteOnlyVisibleSheet")
                : LocalizedTextDescriptor.Literal(message),
            UserMessageButtons.Ok,
            UserMessageIcon.Warning,
            UserMessageResult.Ok);

    public static UpdateReadyConfirmationPlan ForUpdateReady(string? version)
    {
        var normalizedVersion = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        var versionSuffix = normalizedVersion is null ? string.Empty : $" {normalizedVersion}";
        return new UpdateReadyConfirmationPlan(
            normalizedVersion,
            new FreeXSynchronousPromptDescriptor(
                FreeXSynchronousPromptKind.UpdateReady,
                LocalizedTextDescriptor.Resource(UpdateReadyTitleResourceKey),
                LocalizedTextDescriptor.Resource(UpdateReadyBodyResourceKey, versionSuffix),
                UserMessageButtons.OkCancel,
                UserMessageIcon.Information,
                UserMessageResult.Cancel),
            LocalizedTextDescriptor.Resource(UpdateApplyingStatusResourceKey, versionSuffix),
            new FreeXSynchronousPromptDescriptor(
                FreeXSynchronousPromptKind.UpdateDiscardsOtherWindowChanges,
                LocalizedTextDescriptor.Resource(UpdateReadyTitleResourceKey),
                LocalizedTextDescriptor.Resource(UpdateDiscardsOtherWindowChangesBodyResourceKey),
                UserMessageButtons.OkCancel,
                UserMessageIcon.Warning,
                UserMessageResult.Cancel),
            new FreeXSynchronousPromptDescriptor(
                FreeXSynchronousPromptKind.UpdateApplyFailed,
                LocalizedTextDescriptor.Resource(UpdateReadyTitleResourceKey),
                LocalizedTextDescriptor.Resource(UpdateApplyFailedBodyResourceKey),
                UserMessageButtons.Ok,
                UserMessageIcon.Warning,
                UserMessageResult.Ok));
    }
}
