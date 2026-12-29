using System.Diagnostics;

using Avalonia.Controls;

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

    internal LinuxEmailWorkbookShareService(string? emailCommand = null) => _emailCommand = emailCommand;

    public WorkbookShareSheetCapability Capability { get; } = new(
        "Email as Attachment",
        CanShowShareSheet: true);

    public async Task<WorkbookShareSheetResult> ShowShareSheetAsync(Window owner, string filePath, string? workbookName = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            return WorkbookShareSheetResult.Unavailable("The workbook file no longer exists.");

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
            return WorkbookShareSheetResult.Unavailable("The default email application could not be opened.");
        }

        using var process = started;
        if (process is null)
            return WorkbookShareSheetResult.Unavailable("The default email application could not be opened.");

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
            : WorkbookShareSheetResult.Unavailable("The default email application could not be opened.");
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
