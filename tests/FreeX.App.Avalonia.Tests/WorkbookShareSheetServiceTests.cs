using Avalonia.Controls;
using Avalonia.Headless;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorkbookShareSheetServiceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task MissingLinuxEmailCommandReturnsUnavailable() => Session.Dispatch(async () =>
    {
        var owner = new Window();
        var service = new LinuxEmailWorkbookShareService(
            Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"),
            (_, _) => Task.FromResult(false));
        var result = await service.ShowShareSheetAsync(owner, typeof(WorkbookShareSheetServiceTests).Assembly.Location);
        result.WasShown.Should().BeFalse();
        result.Message.Should().Be("The default email application could not be opened.");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task MissingLinuxEmailCommandOpensWorkbookFolder() => Session.Dispatch(async () =>
    {
        var owner = new Window();
        var file = typeof(WorkbookShareSheetServiceTests).Assembly.Location;
        string? openedDirectory = null;
        var service = new LinuxEmailWorkbookShareService(
            Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"),
            (_, directory) =>
            {
                openedDirectory = directory;
                return Task.FromResult(true);
            });

        var result = await service.ShowShareSheetAsync(owner, file);
        result.WasShown.Should().BeTrue();
        openedDirectory.Should().Be(Path.GetDirectoryName(Path.GetFullPath(file)));
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task MissingWorkbookDoesNotOpenFolder() => Session.Dispatch(async () =>
    {
        var called = false;
        var service = new LinuxEmailWorkbookShareService(openFolder: (_, _) =>
        {
            called = true;
            return Task.FromResult(true);
        });
        var result = await service.ShowShareSheetAsync(new Window(), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.fxl"));
        result.WasShown.Should().BeFalse();
        called.Should().BeFalse();
        return true;
    }, CancellationToken.None);

    [Fact]
    public void FactoryEnablesPlatformSharingAdapter()
    {
        var service = WorkbookShareSheetServiceFactory.Create("macOS Share Sheet");

        service.Capability.CanShowShareSheet.Should().Be(OperatingSystem.IsMacOS() || OperatingSystem.IsLinux());
        if (OperatingSystem.IsLinux())
            service.Capability.ShareSheetLabel.Should().Be("Email as Attachment");
    }

    [Fact]
    public Task SharingFromAHeadlessWindowReturnsUnavailable()
    {
        return Session.Dispatch(async () =>
        {
            var owner = new Window();
            owner.Show();
            try
            {
                var service = WorkbookShareSheetServiceFactory.Create("macOS Share Sheet");
                var testPath = OperatingSystem.IsLinux()
                    ? Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.fxl")
                    : typeof(WorkbookShareSheetServiceTests).Assembly.Location;
                var outcome = await service.ShowShareSheetAsync(owner, testPath);

                outcome.WasShown.Should().BeFalse();
                if (OperatingSystem.IsLinux())
                    outcome.Message.Should().Be("The workbook file no longer exists.");
                if (OperatingSystem.IsMacOS())
                    outcome.Message.Should().Be(UiText.Format("MacShare_NoActiveWindow", service.Capability.ShareSheetLabel));
            }
            finally
            {
                owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
