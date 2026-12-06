using Free.Shared.Ribbon;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests.Parity;

public sealed class FunctionalInventoryRegressionTests
{
    [Theory]
    [InlineData("Format Cells Font")]
    [InlineData("Format Cells Alignment")]
    [InlineData("Format Cells Number")]
    [InlineData("Page Setup")]
    public void SharedGroupLauncher_HasItsOwnSurfaceEntry(string commandId)
    {
        var definition = FreeXRibbon.Build();
        var owner = definition.Tabs.SelectMany(tab => tab.Groups.Select(group => (tab, group)))
            .Single(pair => pair.group.Launcher?.CommandId.Value == commandId);
        FreeXRibbonCommandCatalog.Enumerate(definition).Should().Contain(id => id.Value == commandId);

        var entry = SurfaceCatalog.RibbonCommands.Should().ContainSingle(entry =>
            entry.CommandId == commandId && entry.ControlKind == "DialogLauncher").Which;

        entry.TabId.Should().Be(owner.tab.Id);
        entry.GroupId.Should().Be(owner.group.Id);
        entry.Display.Should().Be(owner.group.Launcher!.TooltipTitle);
        entry.KeyTip.Should().Be(owner.group.Launcher!.KeyTip);
        entry.IsMenuItem.Should().BeFalse();
    }

    [Theory]
    [InlineData("var state = store.GetState(FreeXRibbonCommandIds.DataFilter);")]
    [InlineData("ExtraCommandStates = new() { [FreeXRibbonCommandIds.DataFilter] = () => RibbonCommandState.Default };")]
    public void StateOnlyTypedReference_DoesNotProveCallbackBinding(string source)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        FreeXRibbonCommandSourceScanner.AddTypedCommandReferences(source, ids);
        ids.Should().ContainSingle().Which.Should().Be(FreeXRibbonCommandIds.DataFilter,
            "source-reference metadata still records the typed symbol");
        var states = new RibbonStateStore();
        states.SetEnabled(FreeXRibbonCommandCatalog.GetRequired(FreeXRibbonCommandIds.DataFilter), true);
        var registry = new RibbonCommandRegistry();

        SurfaceCatalog.RegisteredCanonicalIds(registry).Should().BeEmpty(
            "neither a typed source reference nor published state registers an executable callback");
    }

    [Fact]
    public void TypedReference_NeedsAnActualRegistrationBeforeItCountsAsBound()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        FreeXRibbonCommandSourceScanner.AddTypedCommandReferences(
            "Bind(FreeXRibbonCommandIds.DataFilter, ToggleFilter);", ids);

        ids.Should().ContainSingle().Which.Should().Be(FreeXRibbonCommandIds.DataFilter);
        var registry = new RibbonCommandRegistry();
        SurfaceCatalog.RegisteredCanonicalIds(registry).Should().BeEmpty();
        registry.Register(FreeXRibbonCommandCatalog.GetRequired(FreeXRibbonCommandIds.DataFilter),
            new ActionRibbonCommand(() => { }));

        SurfaceCatalog.RegisteredCanonicalIds(registry).Should().ContainSingle().Which
            .Should().Be(FreeXRibbonCommandIds.DataFilter);
    }

    [Fact]
    public void CanonicalIds_MatchTheSharedEnumeratorIncludingLaunchers() =>
        SurfaceCatalog.CanonicalCommandIds.Should().BeEquivalentTo(
            FreeXRibbonCommandCatalog.Enumerate(FreeXRibbon.Build()).Select(id => id.Value).Distinct());

    [Fact]
    public void Matrix_RequiresTheSuppliedRuntimeRegistrationEvidence()
    {
        var wpf = new HashSet<string> { FreeXRibbonCommandIds.DataFilter };
        var registry = new RibbonCommandRegistry();
        var row = FunctionalParityMatrix.Compute(wpf, SurfaceCatalog.RegisteredCanonicalIds(registry))
            .Single(candidate => candidate.CommandId == FreeXRibbonCommandIds.DataFilter);
        row.HasAvaloniaHandler.Should().BeFalse();
        row.Status.Should().Be(FunctionalParityMatrix.ParityStatus.AvaloniaMissing);

        registry.Register(FreeXRibbonCommandCatalog.GetRequired(FreeXRibbonCommandIds.DataFilter),
            new ActionRibbonCommand(() => { }));
        row = FunctionalParityMatrix.Compute(wpf, SurfaceCatalog.RegisteredCanonicalIds(registry))
            .Single(candidate => candidate.CommandId == FreeXRibbonCommandIds.DataFilter);
        row.HasAvaloniaHandler.Should().BeTrue();
        row.Status.Should().Be(FunctionalParityMatrix.ParityStatus.Parity);
    }
}
