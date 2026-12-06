using FreeX.App.Avalonia.Tests.Parity;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DataFilterCommandKeyTipCatalogTests
{
    [Fact]
    public async Task SharedDataFilterCommand_StaysOnDataTabAndAvaloniaBound()
    {
        var command = SurfaceCatalog.RibbonCommands
            .Single(entry => entry.CommandId == FreeXRibbonCommandIds.DataFilter && !entry.IsMenuItem);

        command.TabHeader.Should().Be("Data");
        command.GroupHeader.Should().Be("Sort Filter");
        command.Display.Should().Be("Filter");
        command.KeyTip.Should().Be("T");
        (await ShippingRibbonBindingInventory.ReadRegisteredIdsAsync()).Should().Contain(FreeXRibbonCommandIds.DataFilter);
    }
}
