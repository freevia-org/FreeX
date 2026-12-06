using FreeX.App.Avalonia.Tests.Parity;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Guards that "View Side by Side" and "Synchronous Scrolling" are correctly wired in the Avalonia
/// shipping shell registry. Registration is distinct from enabled-state and behavior coverage.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class SideBySideCommandCatalogTests
{
    [Fact]
    public async Task ViewSideBySide_IsCanonicalAndBound()
    {
        FreeXRibbonCommandCatalog.TryGet("View Side by Side", out _).Should().BeTrue();
        (await ShippingRibbonBindingInventory.ReadRegisteredIdsAsync()).Should().Contain("View Side by Side");
    }

    [Fact]
    public async Task SynchronousScrolling_IsCanonicalAndBound()
    {
        FreeXRibbonCommandCatalog.TryGet("Synchronous Scrolling", out _).Should().BeTrue();
        (await ShippingRibbonBindingInventory.ReadRegisteredIdsAsync()).Should().Contain("Synchronous Scrolling");
    }




    [Theory]
    [InlineData(FreeXRibbonCommandIds.PageLayoutPaperSizeB4Jis)]
    [InlineData(FreeXRibbonCommandIds.PageLayoutPaperSizeB5Jis)]
    public async Task JisPaperSize_IsCanonicalAndBound(string commandId)
    {
        FreeXRibbonCommandCatalog.TryGet(commandId, out _).Should().BeTrue();
        (await ShippingRibbonBindingInventory.ReadRegisteredIdsAsync()).Should().Contain(commandId);
    }




}
