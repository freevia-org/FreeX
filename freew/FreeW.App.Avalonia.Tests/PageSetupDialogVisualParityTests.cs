using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PageSetupDialogVisualParityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public void Harness_routes_use_the_same_explicit_page_setup_section_seed()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var avaloniaFactory = File.ReadAllText(Path.Combine(
            root, "freew", "tools", "FreeW.DialogVisualHarness.Avalonia", "AvaloniaDialogRouteFactory.cs"));
        var wpfFactory = File.ReadAllText(Path.Combine(
            root, "freew", "tools", "FreeW.DialogVisualHarness.Wpf", "WpfDialogRouteFactory.cs"));
        var wpfHarness = File.ReadAllText(Path.Combine(
            root, "freew", "tools", "FreeW.DialogVisualHarness.Wpf", "Program.cs"));
        var avaloniaHarness = File.ReadAllText(Path.Combine(
            root, "freew", "tools", "FreeW.DialogVisualHarness.Avalonia", "Program.cs"));

        avaloniaFactory.Should().Contain("sectionStart: PageSetupDialogPlanner.VisualHarnessSectionStart");
        wpfFactory.Should().Contain("type == typeof(SectionBreakKind)");
        wpfFactory.Should().Contain("PageSetupDialogPlanner.VisualHarnessSectionStart");
        wpfHarness.Should().Contain("WpfThemeApplier.Apply(application, BrandThemes.FreeW, \"FreeW\")");
        avaloniaHarness.Should().Contain("AvaloniaThemeApplier.Apply(this, BrandThemes.FreeW, \"FreeW\")");
    }

    [Theory]
    [InlineData(PageSetupDialogTabKind.Margins, 0)]
    [InlineData(PageSetupDialogTabKind.Paper, 1)]
    [InlineData(PageSetupDialogTabKind.Layout, 2)]
    public async Task Uses_Wpf_page_setup_metrics_and_preserves_initial_tab(
        PageSetupDialogTabKind initialTab,
        int expectedTab)
    {
        await Session.Dispatch(() =>
        {
            var dialog = new PageSetupDialog(new PageSettings(), initialTab);
            try
            {
                var metrics = PageSetupDialogPlanner.PresentationMetrics;
                dialog.Width.Should().Be(metrics.WindowWidth);
                dialog.FontFamily.Should().Be(AvaloniaCompactDialogChrome.WindowsUiFontFamily);
                dialog.FontSize.Should().Be(12);

                var tabs = dialog.GetLogicalDescendants().OfType<TabControl>().Single();
                tabs.SelectedIndex.Should().Be(expectedTab);
                var tabItems = tabs.Items.OfType<TabItem>().ToArray();
                tabItems.Select(item => item.Header?.ToString())
                    .Should().Equal("Margins", "Paper", "Layout");
                tabItems.Select(item => item.Width).Should().Equal(59, 40, 48);

                var grids = dialog.GetLogicalDescendants().OfType<Grid>().ToArray();
                grids.Should().NotBeEmpty();
                grids.Where(grid => grid.ColumnDefinitions.Count == 2)
                    .Should().OnlyContain(grid =>
                        grid.ColumnDefinitions[0].Width == new GridLength(metrics.LabelColumnWidth)
                        && grid.ColumnDefinitions[1].Width == new GridLength(1, GridUnitType.Star));

                dialog.GetLogicalDescendants().OfType<TextBox>()
                    .Should().OnlyContain(box => box.MinWidth == metrics.NumberBoxMinWidth);
                dialog.GetLogicalDescendants().OfType<TextBox>()
                    .Should().OnlyContain(box =>
                        box.Height == metrics.FieldHeight
                        && box.MinHeight == metrics.FieldHeight
                        && box.MaxHeight == metrics.FieldHeight);
                dialog.GetLogicalDescendants().OfType<TextBox>()
                    .Should().OnlyContain(box => box.Margin == new Thickness(0, metrics.RowInset, 0, metrics.RowInset));
                dialog.GetLogicalDescendants().OfType<ComboBox>()
                    .Should().OnlyContain(combo => combo.MinWidth == metrics.ComboBoxMinWidth);
                dialog.GetLogicalDescendants().OfType<ComboBox>()
                    .Should().OnlyContain(combo =>
                        combo.Height == metrics.FieldHeight
                        && combo.MinHeight == metrics.FieldHeight
                        && combo.MaxHeight == metrics.FieldHeight);

                var margins = (StackPanel)tabs.Items.OfType<TabItem>().First().Content!;
                margins.Margin.Should().Be(new Thickness(
                    metrics.TabContentMargin.Left + metrics.AvaloniaTabContentInset,
                    metrics.TabContentMargin.Top,
                    metrics.TabContentMargin.Right + metrics.AvaloniaTabContentInset,
                    metrics.TabContentMargin.Bottom));

                var actionButtons = dialog.GetLogicalDescendants()
                    .OfType<Button>()
                    .Where(button => button is not ToggleButton)
                    .ToArray();
                actionButtons.Where(button => button.Content?.ToString() is "OK" or "Cancel")
                    .Should().OnlyContain(button => button.MinWidth == metrics.ActionButtonWidth);
                var okButton = actionButtons.Single(button => button.IsDefault);
                okButton.IsDefault.Should().BeTrue();
                ((ISolidColorBrush)okButton.BorderBrush!).Color.Should().Be(Color.FromRgb(15, 109, 140));
                var actions = dialog.GetLogicalDescendants().OfType<StackPanel>()
                    .Single(panel => panel.Children.OfType<Button>().Count() == 2
                        && panel.Children.OfType<Button>()
                            .All(button => button.MinWidth == metrics.ActionButtonWidth));
                actions.Spacing.Should().Be(14);
                actions.Margin.Right.Should().Be(15);
                actionButtons.Where(button => button.Content?.ToString() is "Line Numbers…" or "Borders…")
                    .Should().OnlyContain(button => button.MinWidth == metrics.LauncherButtonWidth);
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Uses_grayscale_like_antialiasing_for_the_Wpf_page_setup_text_surface()
    {
        await Session.Dispatch(() =>
        {
            var dialog = new PageSetupDialog(new PageSettings());
            try
            {
                TextOptions.GetTextRenderingMode(dialog).Should().Be(TextRenderingMode.Antialias);
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Layout_tab_matches_Wpf_field_order_and_checkbox_grouping()
    {
        await Session.Dispatch(() =>
        {
            var dialog = new PageSetupDialog(new PageSettings(), PageSetupDialogTabKind.Layout);
            try
            {
                var tabs = dialog.GetLogicalDescendants().OfType<TabControl>().Single();
                var layout = (StackPanel)tabs.Items.OfType<TabItem>().Single(item => item.Header?.ToString() == "Layout").Content!;

                layout.Children.OfType<Grid>()
                    .Select(grid => grid.Children.OfType<TextBlock>().Single().Text)
                    .Should().Equal(
                        "Section start:",
                        "Vertical alignment:",
                        "Header from edge (pt):",
                        "Footer from edge (pt):");

                var checks = layout.Children.OfType<StackPanel>().Single(panel =>
                    panel.Children.OfType<CheckBox>().Any());
                checks.Margin.Should().Be(new Thickness(0, 8, 0, 0));
                checks.Children.OfType<CheckBox>().Select(check => check.Content?.ToString())
                    .Should().Equal("Different first page", "Different odd and even", "Suppress endnotes");
                checks.Children.OfType<CheckBox>().Select(check => check.Margin)
                    .Should().Equal(new Thickness(0), new Thickness(0, 4, 0, 0), new Thickness(0, 4, 0, 0));
                checks.Children.OfType<CheckBox>()
                    .Should().OnlyContain(check => check.Height == 18 && check.MinHeight == 18);
                var launchers = layout.Children.OfType<StackPanel>()
                    .Single(panel => panel.Children.OfType<Button>().Count() == 2
                        && panel.Children.OfType<Button>()
                            .All(button => button.MinWidth == PageSetupDialogPlanner.PresentationMetrics.LauncherButtonWidth));
                launchers.Spacing.Should().Be(14);
                launchers.Margin.Left.Should().Be(-1);
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void Default_action_uses_shared_accent_border_after_chrome_normalization()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freew", "FreeW.App.Avalonia", "PageSetupDialog.cs"));

        source.Should().NotContain("DefaultButtonBorderBrush = AvaloniaCompactDialogChrome.NeutralButtonBorderBrush");
        source.Should().Contain("foreach (var button in ((Panel)actions).Children.OfType<Button>())");
        source.Should().Contain("AvaloniaCompactDialogChrome.ApplyButton(button, actionStyle, metrics.ActionButtonWidth);");
    }

    [Fact]
    public async Task Page_setup_inputs_use_the_Wpf_native_keyboard_focus_border()
    {
        await Session.Dispatch(() =>
        {
            var focusedBorder = PageLayoutDialogChrome.Style.FocusedInputBorderBrush
                .Should().BeOfType<SolidColorBrush>().Subject;

            focusedBorder.Color.Should().Be(Color.FromRgb(0x56, 0x9D, 0xE5));
        }, CancellationToken.None);
    }
}
