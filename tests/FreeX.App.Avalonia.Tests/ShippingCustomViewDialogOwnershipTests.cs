using Avalonia.Controls;
using static FreeX.App.Avalonia.Tests.ShippingCustomViewDialogFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Managed shipping ownership contract; not a native focus/activation assertion.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingCustomViewDialogOwnershipTests
{
    [Fact]
    public Task Add_IsOwnedByTheActualManager_AndCancelReturnsToThatManagerWithoutMutation() => Run(async f =>
    {
        var before = f.Capture();
        var manager = await f.OpenManagerAsync();
        var add = await f.OpenAddAsync();
        add.Owner.Should().BeSameAs(manager,
            "WPF CustomViewsDialog creates CustomViewNameDialog with Owner set to the manager");
        add.WindowStartupLocation.Should().Be(WindowStartupLocation.CenterOwner);
        f.AssertUnchanged(before);

        Click(add, "CustomViewAddCancelButton");
        await f.AwaitAddClosedAsync();
        manager.IsVisible.Should().BeTrue();
        manager.IsEnabled.Should().BeTrue();
        manager.OwnedWindows.Should().BeEmpty();
        f.AssertRows(manager);
        f.AssertUnchanged(before);
        await f.CloseManagerAsync();
        f.AssertUnchanged(before);
    });
}
