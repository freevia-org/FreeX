using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using FreeW.Ribbon.Definitions;
using AvaloniaLine = Avalonia.Controls.Shapes.Line;
using System.Reflection;
using System.Xml.Linq;
using Free.Shared.Ribbon.Avalonia;
using Free.Shared.Ribbon.Icons;

namespace FreeW.App.Avalonia.Tests;

public sealed class RibbonCommandIconPackagingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    private static readonly string[] RemovedExactDuplicateSlugs =
    [
        "custom-paragraph-spacing", "customize-colors", "customize-fonts", "draftview",
        "image-brightness-minus40", "image-brightness-plus40", "image-saturation-0", "image-saturation-200",
        "image-transparency-25", "image-transparency-75", "shape-flip-horizontal", "shape-flip-vertical",
        "shape-position", "shape-rotate-left90", "shape-rotate-right90", "shape-rotate",
        "shape-wrap", "shape-wrap-behind", "shape-wrap-front", "shape-wrap-inline", "shape-wrap-square",
        "shape-wrap-tight", "shape-wrap-top-bottom", "index-insert", "index-mark", "insert-quickpart",
        "merge-rule-ask", "field", "merge-rule-fill-in", "merge-rule-ref", "merge-rule-set", "merge-rule-skip-record-if",
        "merge-rule-next-record-if", "merge-rules",
        "multilevel-list", "multilevel-preset-0", "multilevel-preset-1", "multilevel-preset-2", "printlayout",
        "reset-style-set", "reviewingpane", "toc", "tof", "weblayout",
    ];

    [Fact]
    public void Canonical_command_icons_are_linked_for_Avalonia_output_and_publish()
    {
        var projectPath = FindRepositoryFile("freew", "FreeW.App.Avalonia", "FreeW.App.Avalonia.csproj");
        var project = XDocument.Load(projectPath);
        var assetsImport = project
            .Descendants("Import")
            .Single(item => (string?)item.Attribute("Project") ==
                @"../FreeW.Ribbon.Definitions/FreeW.Ribbon.Assets.props");
        var assetsPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(projectPath)!,
            (string)assetsImport.Attribute("Project")!));
        var assets = XDocument.Load(assetsPath);

        foreach (var include in new[]
        {
            @"$(MSBuildThisFileDirectory)../../src/FreeX.Ribbon.Definitions/Resources/CommandIconsSvg/**/*.svg",
            @"$(MSBuildThisFileDirectory)Resources/CommandIconsSvg/**/*.svg",
        })
        {
            var canonicalIcons = assets
                .Descendants("Content")
                .Single(item => (string?)item.Attribute("Include") == include);

            ((string?)canonicalIcons.Attribute("Link")).Should().Be(
                @"Resources/CommandIconsSvg/%(RecursiveDir)%(Filename)%(Extension)");
            ((string?)canonicalIcons.Attribute("CopyToOutputDirectory")).Should().Be("PreserveNewest");
            ((string?)canonicalIcons.Attribute("CopyToPublishDirectory")).Should().Be("PreserveNewest");
        }
    }

    [Fact]
    public void Deleted_command_aliases_have_canonical_targets_in_Avalonia_output()
    {
        var iconDirectory = Path.Combine(AppContext.BaseDirectory, "Resources", "CommandIconsSvg");
        Directory.Exists(iconDirectory).Should().BeTrue("canonical command SVGs should be copied to Avalonia test output");

        var missing = new[]
        {
            (Alias: "add-watch", Target: "watch-add"),
            (Alias: "delete-watch", Target: "watch-delete"),
            (Alias: "reject-all", Target: "reject-change"),
            (Alias: "style-heading1", Target: "heading-1"),
            (Alias: "style-heading2", Target: "heading-2"),
            (Alias: "style-title", Target: "title"),
        }
        .Where(pair => !File.Exists(Path.Combine(iconDirectory, pair.Target + ".svg")))
        .Select(pair => $"{pair.Alias} -> {pair.Target}.svg")
        .ToArray();

        missing.Should().BeEmpty("Avalonia must package the canonical SVG target for each deleted alias");
    }

    [Fact]
    public void Exact_duplicate_aliases_resolve_through_Avalonia_loader_and_packaging()
    {
        var iconDirectory = Path.Combine(AppContext.BaseDirectory, "Resources", "CommandIconsSvg");
        Directory.Exists(iconDirectory).Should().BeTrue();

        foreach (var alias in RemovedExactDuplicateSlugs)
        {
            var canonical = RibbonCommandIconSlugAliases.GetCandidates(alias).First();
            var candidates = RibbonCommandIconPolicy.GetCommandIconSlugCandidates(alias).ToArray();

            candidates.First().Should().Be(canonical, alias);
            File.Exists(Path.Combine(iconDirectory, canonical + ".svg")).Should().BeTrue(alias);
            File.Exists(Path.Combine(iconDirectory, alias + ".svg")).Should().BeFalse(alias);
        }
    }

    [Fact]
    public void Chart_quick_layout_labels_resolve_to_packaged_Wpf_assets()
    {
        var iconDirectory = Path.Combine(AppContext.BaseDirectory, "Resources", "CommandIconsSvg");

        for (var id = 1; id <= 9; id++)
        {
            var labelSlug = $"layout-{id}";
            var canonical = $"chart-quick-layout-{id}";
            RibbonCommandIconPolicy.GetCommandIconSlugCandidates(labelSlug)
                .First().Should().Be(canonical);
            File.Exists(Path.Combine(iconDirectory, canonical + ".svg"))
                .Should().BeTrue($"Layout {id} must reuse WPF's chart quick-layout asset");
        }
    }

    [Theory]
    [Trait("Category", "RibbonUiLane")]
    [InlineData("freew.superscript", "superscript", "Exposant")]
    [InlineData("freew.subscript", "subscript", "X₂")]
    [InlineData("freew.smallcaps", "smallcaps", "Petites majuscules")]
    [InlineData("freew.allcaps", "allcaps", "Toutes majuscules")]
    [InlineData("freew.grow-font", "grow-font", "A↑")]
    [InlineData("freew.shrink-font", "shrink-font", "Réduire la police")]
    [InlineData("freew.change-case", "change-case", "Aa")]
    public Task Portable_font_asset_keys_load_real_SVGs_through_compact_or_localized_labels(
        string commandId, string assetKey, string label) => Session.Dispatch(() =>
    {
        var font = FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia).FindTab("home")!.FindGroup("font")!;
        var source = font.Controls.Single(control => control.CommandId.Value == commandId);
        var localized = source with { Label = label };
        KnownSvg(assetKey, RibbonVisualMetrics.SmallIconSize);
        RenderControls([localized], 900, content =>
        {
            var button = content.GetVisualDescendants().OfType<Button>()
                .Single(control => Equals(control.Tag, commandId));
            AssertSvgSource(button, assetKey);
        });
    }, CancellationToken.None);

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public Task Explicit_asset_key_wins_over_a_different_valid_label_asset() => Session.Dispatch(() =>
    {
        var control = AssetButton("Bold", "superscript");
        KnownSvg("superscript", RibbonVisualMetrics.SmallIconSize);
        KnownSvg("Bold", RibbonVisualMetrics.SmallIconSize);
        RenderControls([control], 900, content =>
        {
            var image = AssertSvgSource(content, "superscript");
            image.Source.Should().NotBeSameAs(KnownSvg("Bold", image.Width).Source);
        });
    }, CancellationToken.None);

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public Task Missing_asset_key_falls_through_to_existing_label_artwork() => Session.Dispatch(() =>
    {
        KnownSvg("Bold", RibbonVisualMetrics.SmallIconSize);
        RenderControls([AssetButton("Bold", "unavailable-fixture-artwork")], 900,
            content => AssertSvgSource(content, "Bold"));
    }, CancellationToken.None);

    [Theory]
    [Trait("Category", "RibbonUiLane")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public Task Absent_asset_key_retains_existing_label_artwork(string? key) => Session.Dispatch(() =>
    {
        KnownSvg("Bold", RibbonVisualMetrics.SmallIconSize);
        RenderControls([AssetButton("Bold", key)], 900,
            content => AssertSvgSource(content, "Bold"));
    }, CancellationToken.None);

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public Task Missing_asset_and_label_preserve_semantic_kind_and_accent() => Session.Dispatch(() =>
    {
        var control = AssetButton("unavailable-fixture-label", "unavailable-fixture-artwork") with
        {
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Save, RibbonCommandIconAccent.Warning)
                { AssetKey = "unavailable-fixture-artwork" },
        };
        RenderControls([control], 900, content =>
        {
            content.GetVisualDescendants().OfType<Image>().Should().BeEmpty();
            var lines = content.GetVisualDescendants().OfType<AvaloniaLine>().ToArray();
            lines.Should().NotBeEmpty("the semantic Save fallback contains lines, not the generic rectangle");
            var accent = RibbonIconAccents.Resolve(RibbonCommandIconAccent.Warning)!.Value;
            var expected = Color.FromArgb(accent.A, accent.R, accent.G, accent.B);
            foreach (var line in lines)
                line.Stroke.Should().BeOfType<SolidColorBrush>().Which.Color.Should().Be(expected);
        });
    }, CancellationToken.None);

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public Task Collapsed_representative_retains_explicit_artwork_metadata() => Session.Dispatch(() =>
    {
        KnownSvg("superscript", 34);
        var controls = Enumerable.Range(0, 8).Select(index => (RibbonControl)(AssetButton(
            "unavailable-fixture-label", index == 0 ? "superscript" : null) with
        {
            CommandId = new RibbonCommandId("asset-fixture-" + index),
            PreferredLayout = RibbonCommandLayoutKind.Large,
        })).ToArray();
        RenderControls(controls, 80, content =>
        {
            var collapsed = content.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Tag, "collapsed:asset-fixture"));
            AssertSvgSource(collapsed, "superscript");
        });
    }, CancellationToken.None);

    private static RibbonButton AssetButton(string label, string? key) =>
        new("asset-fixture-command", label)
        {
            PreferredLayout = RibbonCommandLayoutKind.Small,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.ChangeCase) { AssetKey = key },
        };

    private static Image KnownSvg(string assetKey, double size)
    {
        var image = AvaloniaRibbonIcons.Build(RibbonCommandIconKind.Generic, size, assetKey)
            .Should().BeOfType<Image>("the positive control must resolve the real packaged SVG").Which;
        image.Source.Should().BeOfType<DrawingImage>().Which.Drawing.Should()
            .BeOfType<DrawingGroup>().Which.Children.Should().NotBeEmpty();
        return image;
    }

    private static Image AssertSvgSource(Control content, string assetKey)
    {
        var image = content.GetVisualDescendants().OfType<Image>().Should().ContainSingle().Which;
        image.Source.Should().BeOfType<DrawingImage>();
        image.Source.Should().BeSameAs(KnownSvg(assetKey, image.Width).Source,
            "the renderer must use the exact cached packaged asset rather than kind geometry or label artwork");
        return image;
    }

    private static void RenderControls(IReadOnlyList<RibbonControl> controls, double width, Action<Control> inspect)
    {
        var group = new RibbonGroup("asset-fixture", "Police", "F", 90, controls, RibbonGroupSizing.Default);
        var tab = new RibbonTab("home", "Accueil", "H", null, [group]);
        var content = AvaloniaRibbonRenderer.BuildTabContent(tab, new RibbonCommandRegistry());
        var window = new Window { Width = width, Height = 220, Content = content };
        try
        {
            window.Show();
            window.Measure(new Size(width, 220));
            window.Arrange(new Rect(0, 0, width, 220));
            window.UpdateLayout();
            window.IsVisible.Should().BeTrue();
            content.IsEffectivelyVisible.Should().BeTrue();
            TopLevel.GetTopLevel(content).Should().BeSameAs(window);
            inspect(content);
        }
        finally { window.Close(); }
    }

    private static string FindRepositoryFile(params string[] parts) =>
        TestWorkspaceFileLocator.Find(parts);
}
