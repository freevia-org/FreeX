using Free.Shared.Ribbon;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FreeW.Ribbon.Definitions.Tests;

public sealed class FreeWRibbonCanonicalOwnershipTests
{
    [Theory]
    [MemberData(nameof(CanonicalTabProfiles))]
    public void Canonical_tab_profiles_preserve_existing_structure(
        string tabId,
        string expectedWpfHash,
        string expectedAvaloniaHash)
    {
        Hash(CanonicalTabSignature(FreeWRibbonCapabilities.Wpf, tabId)).Should().Be(expectedWpfHash);
        Hash(CanonicalTabSignature(FreeWRibbonCapabilities.Avalonia, tabId)).Should().Be(expectedAvaloniaHash);
    }


    public static IEnumerable<object[]> CanonicalTabProfiles()
    {
        using var document = ReadCanonicalEvidence();
        foreach (var tab in document.RootElement.GetProperty("tabs").EnumerateArray())
        {
            yield return
            [
                tab.GetProperty("tabId").GetString()!,
                tab.GetProperty("wpfSha256").GetString()!,
                tab.GetProperty("avaloniaSha256").GetString()!,
            ];
        }
    }

    [Fact]
    public void Contextual_tab_profile_order_is_preserved()
    {
        FreeWRibbon.Build(FreeWRibbonCapabilities.Wpf).Tabs
            .Where(tab => tab.IsContextual)
            .Select(tab => tab.Id)
            .Should().Equal(
                "drawing-format",
                "picture-format",
                "chart-design",
                "chart-format",
                "smartart-design",
                "table-design",
                "table-layout",
                "header-footer-design",
                "equation");

        FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia).Tabs
            .Where(tab => tab.IsContextual)
            .Select(tab => tab.Id)
            .Should().Equal(
                "table-design",
                "table-layout",
                "header-footer-design",
                "picture-format",
                "drawing-format",
                "chart-design",
                "chart-format",
                "smartart-design",
                "equation");
    }

    [Fact]
    public void Canonical_tabs_have_one_topology_source()
    {
        var canonical = ReadRepositoryFile(
                "freew", "FreeW.Ribbon.Definitions", "FreeWCanonicalRibbonTabs.cs")
            + ReadRepositoryFile(
                "freew", "FreeW.Ribbon.Definitions", "FreeWCanonicalRibbonTabs.Ordinary.cs")
            + ReadRepositoryFile(
                "freew", "FreeW.Ribbon.Definitions", "FreeWCanonicalRibbonTabs.Contextual.cs");
        var factory = ReadRepositoryFile(
            "freew", "FreeW.Ribbon.Definitions", "FreeWRibbon.cs");
        var capabilities = ReadRepositoryFile(
            "freew", "FreeW.Ribbon.Definitions", "FreeWRibbonCapabilities.cs");
        var topology = ReadRepositoryFile(
            "freew", "FreeW.Ribbon.Definitions", "FreeWRibbonTabTopology.cs");

        foreach (var tabId in new[]
                 {
                     "home", "insert", "references", "review",
                     "layout", "design", "view", "mailings", "help", "developer",
                 })
        {
            canonical.Should().Contain($".Tab(\"{tabId}\"");
            factory.Should().NotContain($".Tab(\"{tabId}\"");
        }

        canonical.Should().Contain("builder.ContextualTab(\"header-footer-design\"");
        factory.Should().NotContain(".ContextualTab(\"header-footer-design\"");

        foreach (var tabId in new[]
                 {
                     "picture-format", "drawing-format", "chart-design", "chart-format",
                     "smartart-design", "table-design", "table-layout",
                 })
        {
            canonical.Should().Contain($".ContextualTab(\"{tabId}\"");
            factory.Should().NotContain($".ContextualTab(\"{tabId}\"");
        }

        foreach (var method in new[]
                 {
                     "AddFileTab(capabilities)",
                     "AddHomeTab(capabilities)",
                     "AddInsertTab(capabilities)",
                     "AddReferencesTab(capabilities)",
                     "AddReviewTab(capabilities)",
                     "AddLayoutTab(capabilities)",
                     "AddDesignTab(capabilities)",
                     "AddViewTab(capabilities)",
                     "AddMailingsTab(capabilities)",
                     "AddHelpTab(capabilities)",
                     "AddDeveloperTab(capabilities)",
                     "AddHeaderFooterDesignTab(capabilities)",
                     "AddPictureContextualTab(capabilities)",
                     "AddDrawingContextualTab(capabilities)",
                     "AddChartContextualTabs(capabilities)",
                     "AddSmartArtContextualTab(capabilities)",
                     "AddTableContextualTabs(capabilities)",
                 })
        {
            factory.Should().Contain(method);
        }

        canonical.Should().NotContain("AddWpf");
        canonical.Should().NotContain("AddAvalonia");
        canonical.Should().NotContain("UseAvaloniaBackedSurface");
        topology.Should().Contain("portableOverride");
        capabilities.Should().Contain("OmittedSections");
        capabilities.Should().Contain("HomeFormatting");
        capabilities.Should().Contain("DrawingInsert");
        capabilities.Should().Contain("SmartArtSize");
        File.Exists(TestWorkspaceFileLocator.FindFromWorkspaceRoot(
                "freew", "FreeW.Ribbon.Definitions", "FreeWAvaloniaRibbonDefinition.cs"))
            .Should().BeFalse();
    }

    [Fact]
    public void Capability_profiles_apply_only_named_subtractive_sections()
    {
        var wpf = FreeWRibbon.Build(FreeWRibbonCapabilities.Wpf);
        var avalonia = FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia);

        wpf.FindTab("file").Should().BeNull();
        avalonia.FindTab("file").Should().NotBeNull();

        wpf.FindTab("home")!.FindGroup("formatting").Should().NotBeNull();
        avalonia.FindTab("home")!.FindGroup("formatting").Should().NotBeNull();

        var wpfDrawing = wpf.FindTab("drawing-format")!;
        var avaloniaDrawing = avalonia.FindTab("drawing-format")!;
        foreach (var groupId in new[] { "drawing-insert", "drawing-text" })
        {
            wpfDrawing.FindGroup(groupId).Should().NotBeNull();
            avaloniaDrawing.FindGroup(groupId).Should().BeNull();
        }
        wpfDrawing.FindGroup("drawing-wordart").Should().NotBeNull();
        avaloniaDrawing.FindGroup("drawing-wordart").Should().NotBeNull();

        wpf.FindTab("smartart-design")!.FindGroup("smartart-size").Should().BeNull();
        avalonia.FindTab("smartart-design")!.FindGroup("smartart-size").Should().NotBeNull();
    }

    [Fact]
    public void Structural_icon_fingerprint_preserves_legacy_fields_without_record_display_format()
    {
        var icon = new RibbonCommandIcon(RibbonCommandIconKind.Bold);
        var control = new RibbonButton("fingerprint-probe", "Probe") { Icon = icon };
        var baseline = ControlSignature(control);

        IconSignature(null).Should().BeEmpty();
        IconSignature(icon).Should().Be("RibbonCommandIcon { Kind = Bold, Accent = None }");
        IconSignature(icon with { AssetKey = "explicit-artwork" }).Should().Be(IconSignature(icon),
            "artwork keys have a separate exact profile ownership guard");
        ControlSignature(control with { Icon = icon with { Kind = RibbonCommandIconKind.Italic } })
            .Should().NotBe(baseline);
        ControlSignature(control with { Icon = icon with { Accent = RibbonCommandIconAccent.Green } })
            .Should().NotBe(baseline);
        ControlSignature(control with { Icon = null }).Should().NotBe(baseline);
        ControlSignature(control with { Label = "Changed label" }).Should().NotBe(baseline);
        ControlSignature(control with { PreferredLayout = RibbonCommandLayoutKind.Small })
            .Should().NotBe(baseline);
    }

    [Fact]
    public void Canonical_fingerprints_are_independent_of_caller_culture_and_restore_both_cultures()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var capabilities in new[] { FreeWRibbonCapabilities.Wpf, FreeWRibbonCapabilities.Avalonia })
            {
                var expected = CanonicalTabSignature(capabilities, "home");
                var callerCulture = CultureInfo.GetCultureInfo("bg-BG");
                CultureInfo.CurrentCulture = callerCulture;
                CultureInfo.CurrentUICulture = callerCulture;

                TabSignature(FreeWRibbon.Build(capabilities).FindTab("home")!)
                    .Should().Contain("Weight: 0,25 pt", "the caller really uses decimal-comma menu labels");
                CanonicalTabSignature(capabilities, "home").Should().Be(expected);
                CultureInfo.CurrentCulture.Should().BeSameAs(callerCulture);
                CultureInfo.CurrentUICulture.Should().BeSameAs(callerCulture);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    private static string CanonicalTabSignature(FreeWRibbonCapabilities capabilities, string tabId) =>
        WithCanonicalCulture(() => TabSignature(FreeWRibbon.Build(capabilities).FindTab(tabId)!));

    private static T WithCanonicalCulture<T>(Func<T> build)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            return build();
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string TabSignature(RibbonTab tab) =>
        $"{tab.Id}|{tab.Header}|{tab.KeyTip}|{tab.Context}|" +
        string.Join(";;", tab.Groups.Select(GroupSignature));

    private static string GroupSignature(RibbonGroup group) =>
        $"{group.Id}|{group.Header}|{group.KeyTip}|{group.Priority}|" +
        $"{string.Join(',', group.Sizing.SupportedVariants)}|{group.Sizing.Hints}|{group.Sizing.MaximumRowsPerColumn}|" +
        $"{group.Launcher?.CommandId.Value}|{group.Launcher?.TooltipTitle}|{group.Launcher?.TooltipDescription}|{group.Launcher?.KeyTip}|" +
        string.Join(';', group.Controls.Select(ControlSignature));

    private static string ControlSignature(RibbonControl control) =>
        $"{control.GetType().Name}|{control.CommandId.Value}|{control.Label}|{control.KeyTip}|" +
        $"{IconSignature(control.Icon)}|{control.PreferredLayout}|{control.TooltipTitle}|{control.TooltipDescription}|{ControlExtra(control)}";

    // Keep the established structural contract independent of a record's diagnostic ToString.
    // AssetKey ownership is checked separately against the exact portable command set.
    private static string IconSignature(RibbonCommandIcon? icon) => icon is null
        ? string.Empty
        : $"RibbonCommandIcon {{ Kind = {icon.Kind}, Accent = {icon.Accent} }}";

    private static string ControlExtra(RibbonControl control) => control switch
    {
        RibbonComboBox combo => $"{combo.Width}|{string.Join(',', combo.Items)}",
        RibbonDropdown dropdown => MenuSignature(dropdown.Menu),
        RibbonSplitButton splitButton => MenuSignature(splitButton.Menu),
        _ => string.Empty,
    };

    private static string MenuSignature(RibbonMenu menu) =>
        string.Join(',', menu.Items.Select(MenuItemSignature));

    private static string MenuItemSignature(RibbonMenuItem item) =>
        $"{item.Header}|{item.CommandId?.Value}|{item.KeyTip}|{item.InputGesture}|{item.Kind}|{item.IsEnabled}|{item.IsChecked}|" +
        string.Join(';', item.Children.Select(MenuItemSignature));

    private static string ReadRepositoryFile(params string[] relativeParts) =>
        TestWorkspaceFileLocator.ReadAllText(relativeParts);

    private static JsonDocument ReadCanonicalEvidence() =>
        JsonDocument.Parse(ReadRepositoryFile(
            "freew", "FreeW.Ribbon.Definitions.Tests", "freew-canonical-ribbon-evidence.json"));
}
