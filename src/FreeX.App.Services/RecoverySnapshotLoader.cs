using FreeX.Core.IO;
using Free.Shared.AppServices;

namespace FreeX.App.Services;

public static class RecoverySnapshotLoader
{
    public static StartupWorkbookLoadResult Load(string snapshotPath, string? originalFilePath) =>
        LoadCore(snapshotPath, originalFilePath, originalFileAccessIdentity: null);

    public static StartupWorkbookLoadResult LoadCandidate(AutosaveRecoveryCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var originalPath = candidate.Sidecar.OriginalFilePath;
        if (LocalFilePath.TryNormalize(originalPath, out var localPath))
            originalPath = localPath;
        return LoadCore(candidate.SnapshotPath, originalPath, candidate.Sidecar.OriginalFileAccessIdentity);
    }

    private static StartupWorkbookLoadResult LoadCore(
        string snapshotPath,
        string? originalFilePath,
        WorkbookFileAccessIdentity? originalFileAccessIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotPath);

        using var stream = File.OpenRead(snapshotPath);
        var workbook = new NativeJsonAdapter().Load(stream);
        var displayName = string.IsNullOrWhiteSpace(originalFilePath)
            ? workbook.Name
            : Path.GetFileName(originalFilePath);
        workbook.Name = displayName;

        return new StartupWorkbookLoadResult(
            workbook,
            displayName,
            "Recovered from a previous session.",
            IsFallback: false,
            SourcePath: originalFilePath,
            SourceFileAccessIdentity: originalFileAccessIdentity);
    }
}
