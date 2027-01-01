using System.Diagnostics;

using Avalonia.Controls;
using Free.Shared.AppServices;

namespace FreeX.App.Avalonia;

internal sealed record WorkbookShareSheetCapability(
    string ShareSheetLabel,
    bool CanShowShareSheet)
{
    public string ShareSheetLabel { get; init; } = NormalizeLabel(ShareSheetLabel);

    private static string NormalizeLabel(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return label.Trim();
    }
}

internal sealed record WorkbookShareSheetResult(
    bool WasShown,
    string? Message = null)
{
    public static WorkbookShareSheetResult Shown() => new(true);

    public static WorkbookShareSheetResult Unavailable(string message) => new(false, message);
}

internal interface IWorkbookShareSheetService
{
    WorkbookShareSheetCapability Capability { get; }

    Task<WorkbookShareSheetResult> ShowShareSheetAsync(Window owner, string filePath, string? workbookName = null);
}

internal static class WorkbookShareSheetServiceFactory
{
    public static IWorkbookShareSheetService Create(string shareSheetLabel) =>
        OperatingSystem.IsMacOS()
            ? new MacOsWorkbookShareSheetService(shareSheetLabel)
            : OperatingSystem.IsLinux()
                ? new LinuxEmailWorkbookShareService()
                : new UnavailableWorkbookShareSheetService(shareSheetLabel);
}

/// <summary>Shares a workbook through the user's default Linux mail application.</summary>
internal sealed class LinuxEmailWorkbookShareService : IWorkbookShareSheetService
{
    private readonly string? _emailCommand;
    private readonly Func<Window, string, Task<bool>> _openFolder;

    internal LinuxEmailWorkbookShareService(
        string? emailCommand = null,
        Func<Window, string, Task<bool>>? openFolder = null)
    {
        _emailCommand = emailCommand;
        _openFolder = openFolder ?? OpenFolderAsync;
    }

    private static async Task<bool> OpenFolderAsync(Window owner, string directory)
    {
        var launcher = owner.Launcher;
        var result = await DesktopPathLauncher.OpenDirectoryAsync(
            directory, target => launcher.LaunchUriAsync(target.LaunchUri));
        return result.Outcome == DesktopPathLaunchOutcome.Launched;
    }

    private async Task<WorkbookShareSheetResult> TryOpenFolderAsync(Window owner, string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (directory is not null)
        {
            try
            {
                if (await _openFolder(owner, directory))
                    return WorkbookShareSheetResult.Shown();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The caller reports the original sharing failure if the desktop handoff also fails.
            }
        }
        return WorkbookShareSheetResult.Unavailable(UiText.Get("LinuxShare_EmailUnavailable"));
    }

    public WorkbookShareSheetCapability Capability { get; } = new(
        UiText.Get("LinuxShare_EmailAttachment"),
        CanShowShareSheet: true);

    public async Task<WorkbookShareSheetResult> ShowShareSheetAsync(Window owner, string filePath, string? workbookName = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            return WorkbookShareSheetResult.Unavailable(UiText.Get("LinuxShare_FileMissing"));

        var startInfo = new ProcessStartInfo
        {
            FileName = "xdg-email",
            UseShellExecute = false,
        };
        if (_emailCommand is not null)
            startInfo.FileName = _emailCommand;
        startInfo.ArgumentList.Add("--subject");
        startInfo.ArgumentList.Add(string.IsNullOrWhiteSpace(workbookName)
            ? Path.GetFileNameWithoutExtension(filePath)
            : workbookName);
        startInfo.ArgumentList.Add("--attach");
        startInfo.ArgumentList.Add(Path.GetFullPath(filePath));

        Process? started;
        try
        {
            started = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return await TryOpenFolderAsync(owner, filePath);
        }

        using var process = started;
        if (process is null)
            return await TryOpenFolderAsync(owner, filePath);

        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        }
        catch (TimeoutException)
        {
            // Some desktop handlers stay alive after accepting the request. The compose window
            // has had time to open, so leave that process running and report the handoff as shown.
            return WorkbookShareSheetResult.Shown();
        }

        return process.ExitCode == 0
            ? WorkbookShareSheetResult.Shown()
            : await TryOpenFolderAsync(owner, filePath);
    }
}

internal sealed class UnavailableWorkbookShareSheetService : IWorkbookShareSheetService
{
    private readonly string _unavailableMessage;

    public UnavailableWorkbookShareSheetService(string shareSheetLabel)
    {
        Capability = new WorkbookShareSheetCapability(shareSheetLabel, CanShowShareSheet: false);
        _unavailableMessage = $"{Capability.ShareSheetLabel} is unavailable in this build.";
    }

    public WorkbookShareSheetCapability Capability { get; }

    public Task<WorkbookShareSheetResult> ShowShareSheetAsync(Window owner, string filePath, string? workbookName = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        return Task.FromResult(WorkbookShareSheetResult.Unavailable(_unavailableMessage));
    }
}
