using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO.RecipientSources;

namespace FreeW.App.Avalonia.Tests;

public sealed class RecipientSourceImportPreviewTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task Preview_renders_column_headers_and_rows_as_cells() => Session.Dispatch(() =>
    {
        var preview = new RecipientSourcePreview(
            ["Name", "City", "Email"],
            [["Ada", "London", "ada@example.test"], ["Grace", "Arlington", "grace@example.test"]],
            2,
            null);

        var grid = MailMergeDialogs.BuildRecipientSourcePreviewGrid(preview);

        grid.ColumnDefinitions.Should().HaveCount(3);
        grid.RowDefinitions.Should().HaveCount(3);
        grid.Children.OfType<Border>()
            .Select(border => (TextBlock)border.Child!)
            .Select(text => text.Text)
            .Should().Equal(
                "Name", "City", "Email",
                "Ada", "London", "ada@example.test",
                "Grace", "Arlington", "grace@example.test");
        grid.Children.OfType<Border>().Take(3)
            .Select(border => ((TextBlock)border.Child!).FontWeight)
            .Should().OnlyContain(weight => weight == FontWeight.SemiBold);
    }, CancellationToken.None);

    [Fact]
    public Task Invalid_preview_shows_the_source_error_in_a_single_readable_cell() => Session.Dispatch(() =>
    {
        var grid = MailMergeDialogs.BuildRecipientSourcePreviewGrid(
            new RecipientSourcePreview([], [], 0, "The source has no usable rows."));

        grid.RowDefinitions.Should().HaveCount(1);
        grid.ColumnDefinitions.Should().HaveCount(1);
        grid.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
            .Should().Equal("The source has no usable rows.");
    }, CancellationToken.None);

    [Fact]
    public Task Preview_grid_rebuilds_for_the_selected_workbook_table() => Session.Dispatch(() =>
    {
        var session = new RecipientSourceImportSession(
            "contacts.xlsx",
            new RecipientSourceInfo(
                RecipientSourceKind.Workbook,
                [
                    new("people", "People", RecipientSourceTableKind.Worksheet),
                    new("teams", "Teams", RecipientSourceTableKind.Worksheet),
                ],
                ',',
                string.Empty),
            options => options.TableKey == "teams"
                ? [["Team", "Owner"], ["Docs", "Ada"]]
                : [["Name", "City"], ["Grace", "Arlington"]]);

        var first = MailMergeDialogs.BuildRecipientSourcePreviewGrid(session.Preview);
        first.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
            .Should().Contain("Grace");

        session.SelectTable(1);
        var second = MailMergeDialogs.BuildRecipientSourcePreviewGrid(session.Preview);

        second.Children.OfType<Border>().Select(border => ((TextBlock)border.Child!).Text)
            .Should().Equal("Team", "Owner", "Docs", "Ada");
    }, CancellationToken.None);
}
