using Avalonia.Controls;
using Avalonia.Headless;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MacOsApplicationMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ApplicationConstruction_InstallsAboutFreeXBeforeNativeExport() => Session.Dispatch(() =>
    {
        var application = new App();

        application.Name.Should().Be("FreeX");
        var menu = NativeMenu.GetMenu(application);
        menu.Should().NotBeNull("without an application menu the macOS exporter shows Avalonia's own About item");
        var about = menu!.Items.Should().ContainSingle().Which.Should().BeOfType<NativeMenuItem>().Subject;
        about.Header.Should().Be("About FreeX");
        about.Menu.Should().BeNull();
    }, CancellationToken.None);

    [Fact]
    public Task AboutWithoutAnOpenWorkbookWindow_DoesNothing() => Session.Dispatch(() =>
    {
        var application = new App();
        var about = NativeMenu.GetMenu(application)!.Items.OfType<NativeMenuItem>().Single();

        var click = () => ((INativeMenuItemExporterEventsImplBridge)about).RaiseClicked();

        click.Should().NotThrow();
    }, CancellationToken.None);
}
