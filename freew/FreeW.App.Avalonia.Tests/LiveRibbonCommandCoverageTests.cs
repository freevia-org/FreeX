using System.Threading;
using Avalonia.Headless;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO.RecipientSources;
using FreeW.Ribbon.Definitions;

namespace FreeW.App.Avalonia.Tests;

public sealed class LiveRibbonCommandCoverageTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task Editing_recipients_can_restore_excluded_records_without_losing_source_identity() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var engine = window.MailMergeForTests;
            engine.LoadRecipientsCsv("Name\nAda\nGrace\nLin");
            var selection = engine.CreateRecipientSelection()!;
            selection.SetIncluded(1, false);
            engine.ApplyRecipientSelection(selection.BuildSelection());
            engine.Session.Data!.Count.Should().Be(2);
            var reopened = engine.CreateRecipientSelection()!;
            reopened.VisibleRows.Single(row => row.SourceIndex == 1).IsIncluded.Should().BeFalse();
            reopened.SetIncluded(1, true);
            engine.ApplyRecipientSelection(reopened.BuildSelection());
            engine.Session.Data.Count.Should().Be(3);
            engine.CreateRecipientSelection()!.VisibleRows.Single(row => row.SourceIndex == 1).IsIncluded.Should().BeTrue();
            engine.Session.Data.Rows.Should().Contain(row => row["Name"] == "Grace");
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task Visible_ribbon_menu_commands_have_host_implementations() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var registry = window.RibbonRegistryForTests!;
            var missing = FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia).Tabs
                .Where(tab => tab.Id != "file")
                .SelectMany(tab => tab.Groups.SelectMany(group => group.Controls)
                    .SelectMany(control => MenuItems(control).Select(item => (tab.Id, Item: item))))
                .Where(entry => entry.Item.CommandId is { } id &&
                    (!registry.TryGet(id, out var command) ||
                     ReferenceEquals(command, FreeWRibbonExecutionProfile.UnavailableCommand)))
                .Select(entry => $"{entry.Id}: {entry.Item.CommandId!.Value.Value}")
                .Distinct()
                .ToArray();
            missing.Should().BeEmpty();
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    private static IEnumerable<RibbonMenuItem> MenuItems(RibbonControl control) => control switch
    {
        RibbonDropdown dropdown => Descendants(dropdown.Menu.Items),
        RibbonSplitButton split => Descendants(split.Menu.Items),
        _ => [],
    };

    private static IEnumerable<RibbonMenuItem> Descendants(IEnumerable<RibbonMenuItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Descendants(item.Children)));

    [Fact]
    public Task Selected_recipient_source_table_loads_into_the_live_merge_session() => Session.Dispatch(() =>
    {
        var source = new RecipientSourceImportSession("addresses.xlsx",
            new RecipientSourceInfo(RecipientSourceKind.Workbook,
                [new("first", "First", RecipientSourceTableKind.Worksheet),
                 new("second", "Second", RecipientSourceTableKind.Worksheet)], ',', ""),
            options => options.TableKey == "second"
                ? [["Name"], ["Grace"]] : [["Name"], ["Ada"]]);
        source.SelectTable(1);
        var data = source.Accept();
        data.Should().NotBeNull();
        data!.Rows[0]["Name"].Should().Be("Grace");
        var window = new MainWindow([]);
        try
        {
            window.MailMergeForTests.LoadRecipientsWithTransition(data!);
            window.MailMergeForTests.Session.Data!.Count.Should().Be(1);
            window.MailMergeForTests.Session.Data.Should().BeSameAs(data);
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task Visible_ribbon_commands_have_host_implementations() => Session.Dispatch(() =>
    {
        var window = new MainWindow([]);
        try
        {
            var registry = window.RibbonRegistryForTests!;
            var unavailable = FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia).Tabs
                .Where(tab => tab.Id != "file")
                .SelectMany(tab => tab.Groups.SelectMany(group => group.Controls)
                    .Select(control => (tab.Id, Control: control)))
                .Where(entry => entry.Control is not RibbonRowBreak and not RibbonSeparator)
                .Where(entry => !registry.TryGet(entry.Control.CommandId, out var command)
                    || ReferenceEquals(command, FreeWRibbonExecutionProfile.UnavailableCommand))
                .Select(entry => $"{entry.Id}: {entry.Control.CommandId.Value}")
                .Distinct()
                .ToArray();
            unavailable.Should().BeEmpty();
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);
}
