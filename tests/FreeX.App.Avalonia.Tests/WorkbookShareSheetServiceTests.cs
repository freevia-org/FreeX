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
        var service = new LinuxEmailWorkbookShareService(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}"));
        var result = await service.ShowShareSheetAsync(owner, typeof(WorkbookShareSheetServiceTests).Assembly.Location);
        result.WasShown.Should().BeFalse();
        result.Message.Should().Be("The default email application could not be opened.");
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
