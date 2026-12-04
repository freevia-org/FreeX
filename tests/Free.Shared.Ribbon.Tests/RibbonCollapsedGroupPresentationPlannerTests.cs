namespace Free.Shared.Ribbon.Tests;

public sealed class RibbonCollapsedGroupPresentationPlannerTests
{
    [Fact]
    public void DeriveGroupKeyTip_UsesHeaderLettersBeforeGenericFallbacks()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        RibbonCollapsedGroupPresentationPlanner.DeriveGroupKeyTip("Page Setup", used)
            .Should().Be("PA");
        RibbonCollapsedGroupPresentationPlanner.DeriveGroupKeyTip("PivotTable Analyze", used)
            .Should().Be("PI");
        RibbonCollapsedGroupPresentationPlanner.DeriveGroupKeyTip("Pivots", used)
            .Should().Be("PV");
        RibbonCollapsedGroupPresentationPlanner.DeriveGroupKeyTip("###", used)
            .Should().Be("G");
    }

    [Fact]
    public void CreatePresentation_CombinesKeyTipRepresentativeIconAndOverflowProjection()
    {
        var menu = new RibbonMenu(new[]
        {
            new RibbonMenuItem("Keep", "keep"),
        });
        var group = CreateGroup(
            "Clipboard",
            new RibbonRowBreak(),
            new RibbonSeparator(),
            new RibbonButton("paste", "Paste") with
            {
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.Paste, RibbonCommandIconAccent.Green),
                KeyTip = "V",
            },
            new RibbonDropdown("paste-options", "Paste Options", menu) with
            {
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.Paste),
            });

        var presentation = RibbonCollapsedGroupPresentationPlanner.CreatePresentation(
            group,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            includeOverflowSeparators: true);

        presentation.GroupId.Should().Be("clipboard");
        presentation.Header.Should().Be("Clipboard");
        presentation.KeyTip.Should().Be("CL");
        presentation.RepresentativeIcon.Icon.Should().Be(new RibbonCommandIcon(
            RibbonCommandIconKind.Paste,
            RibbonCommandIconAccent.Green));
        presentation.RepresentativeIcon.CommandName.Should().Be("paste");
        presentation.OverflowControls
            .Select(control => control.GetType())
            .Should()
            .Equal(typeof(RibbonSeparator), typeof(RibbonButton), typeof(RibbonDropdown));
    }

    [Fact]
    public void GetOverflowControls_SkipsStructuralRowsAndCanOmitSeparators()
    {
        var group = CreateGroup(
            "Font",
            new RibbonButton("bold", "Bold"),
            new RibbonRowBreak(),
            new RibbonSeparator(),
            new RibbonButton("italic", "Italic"),
            new RibbonLabel("empty", ""));

        RibbonCollapsedGroupPresentationPlanner.GetOverflowControls(group)
            .Select(control => control.Label)
            .Should()
            .Equal("Bold", "Italic");

        RibbonCollapsedGroupPresentationPlanner.GetOverflowControls(group, includeSeparators: true)
            .Select(control => control.GetType())
            .Should()
            .Equal(typeof(RibbonButton), typeof(RibbonSeparator), typeof(RibbonButton));
    }

    [Fact]
    public void GetOverflowControls_AppendsLauncherWithItsExistingLabelAndMetadata()
    {
        var primary = new RibbonButton("paste", "Paste")
        {
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Paste),
        };
        var launcher = new RibbonGroupLauncher("paragraph-dialog", "Настройки на абзац",
            "Разстояния и отстъпи", "PG");
        var group = CreateGroup("Paragraph", primary, new RibbonRowBreak()) with
        {
            Launcher = launcher,
        };

        var presentation = RibbonCollapsedGroupPresentationPlanner.CreatePresentation(group);

        presentation.OverflowControls.Select(control => control.CommandId.Value)
            .Should().Equal("paste", "paragraph-dialog");
        presentation.OverflowControls[0].Should().BeSameAs(primary);
        var projected = Assert.IsType<RibbonButton>(presentation.OverflowControls[1]);
        projected.Label.Should().Be(launcher.TooltipTitle);
        projected.TooltipTitle.Should().Be(launcher.TooltipTitle);
        projected.TooltipDescription.Should().Be(launcher.TooltipDescription);
        projected.KeyTip.Should().Be(launcher.KeyTip);
        group.Controls.Should().Equal(primary, new RibbonRowBreak());
        presentation.RepresentativeIcon.Should().Be(new RibbonCollapsedGroupRepresentativeIcon(
            new RibbonCommandIcon(RibbonCommandIconKind.Paste), primary.CommandId.Value));
    }

    [Fact]
    public void GetOverflowControls_DoesNotDuplicateAnAlreadyProjectedLauncherCommand()
    {
        var existing = new RibbonButton("paragraph-dialog", "Existing entry")
        {
            TooltipTitle = "Existing tooltip",
            KeyTip = "E",
        };
        var group = CreateGroup("Paragraph", existing) with
        {
            Launcher = new RibbonGroupLauncher(existing.CommandId, "Launcher title", "Launcher description", "L"),
        };

        var projected = RibbonCollapsedGroupPresentationPlanner.GetOverflowControls(group);

        projected.Should().ContainSingle().Which.Should().BeSameAs(existing);
        projected[0].TooltipTitle.Should().Be("Existing tooltip");
        projected[0].KeyTip.Should().Be("E");
    }

    [Fact]
    public void CreatePresentation_ExposesLauncherOnlyGroupWithoutChangingRepresentativeIcon()
    {
        var launcher = new RibbonGroupLauncher("paragraph-dialog", "Paragraph settings", KeyTip: "PG");
        var group = CreateGroup("Paragraph") with
        {
            Launcher = launcher,
        };

        var presentation = RibbonCollapsedGroupPresentationPlanner.CreatePresentation(group);

        var projected = Assert.IsType<RibbonButton>(presentation.OverflowControls.Should().ContainSingle().Which);
        projected.CommandId.Should().Be(launcher.CommandId);
        projected.Label.Should().Be(launcher.TooltipTitle);
        projected.TooltipDescription.Should().BeNull();
        projected.KeyTip.Should().Be("PG");
        group.Controls.Should().BeEmpty();
        presentation.RepresentativeIcon.Should().Be(new RibbonCollapsedGroupRepresentativeIcon(
            new RibbonCommandIcon(RibbonCommandIconKind.Generic), CommandName: null));
    }

    [Fact]
    public void GetRepresentativeIcon_FallsBackToGenericWhenGroupHasNoCommandIcon()
    {
        var group = CreateGroup(
            "Empty",
            new RibbonSeparator(),
            new RibbonButton("plain", "Plain"));

        RibbonCollapsedGroupPresentationPlanner.GetRepresentativeIcon(group)
            .Should()
            .Be(new RibbonCollapsedGroupRepresentativeIcon(
                new RibbonCommandIcon(RibbonCommandIconKind.Generic),
                CommandName: null));
    }

    [Fact]
    public void PopupInteractionPlanner_SkipsDisabledAndNonFocusableItemsWithWraparound()
    {
        var items = new[]
        {
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: false),
            new RibbonPopupFocusItem(IsFocusable: false, IsEnabled: true),
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: true),
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: true),
        };

        RibbonPopupInteractionContract.CollapsedGroup.Placement.Should().Be(RibbonPopupPlacement.BelowAnchor);
        RibbonPopupInteractionContract.CollapsedGroup.DismissOnEscape.Should().BeTrue();
        RibbonPopupInteractionPlanner.FindFirstFocusableItem(items).Should().Be(2);
        RibbonPopupInteractionPlanner.FindLastFocusableItem(items).Should().Be(3);
        RibbonPopupInteractionPlanner.FindAdjacentFocusableItem(items, 3, 1).Should().Be(2);
        RibbonPopupInteractionPlanner.FindAdjacentFocusableItem(items, 2, -1).Should().Be(3);
    }

    [Fact]
    public void PopupInteractionPlanner_UsesNestedDismissalAndSubmenuChromeContract()
    {
        var contract = RibbonPopupInteractionContract.CollapsedGroup;

        contract.DismissOnLeft.Should().BeTrue();
        contract.Submenu.DismissOnEscape.Should().BeTrue();
        contract.Submenu.DismissOnLeft.Should().BeTrue();
        contract.Submenu.OpenOnRight.Should().BeTrue();
        contract.Submenu.Placement.Should().Be(RibbonPopupSubmenuPlacement.RightOfAnchor);
        RibbonPopupInteractionPlanner.PlanNavigation(
                RibbonPopupNavigationKey.Right,
                hasChildren: true,
                contract)
            .Should().Be(RibbonPopupNavigation.OpenSubmenu);
        RibbonPopupInteractionPlanner.PlanNavigation(
                RibbonPopupNavigationKey.Right,
                hasChildren: false,
                contract)
            .Should().Be(RibbonPopupNavigation.None);
        RibbonPopupInteractionPlanner.PlanDismissal(
                RibbonPopupDismissKey.Escape,
                isNestedSubmenu: true,
                contract)
            .Should().Be(RibbonPopupDismissal.CloseSubmenu);
        RibbonPopupInteractionPlanner.PlanDismissal(
                RibbonPopupDismissKey.Left,
                isNestedSubmenu: false,
                contract)
            .Should().Be(RibbonPopupDismissal.ClosePopup);
        RibbonVisualMetrics.PopupChrome.Submenu.ItemMinHeight.Should()
            .Be(RibbonVisualMetrics.PopupChrome.ItemMinHeight);
        RibbonVisualMetrics.PopupChrome.Submenu.AnchorGap.Should().Be(2);
    }

    [Fact]
    public void PopupInteractionPlanner_CentralizesNestedKeyDecisionsAndSkipsDisabledItems()
    {
        var items = new[]
        {
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: false),
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: true),
            new RibbonPopupFocusItem(IsFocusable: true, IsEnabled: true),
        };
        var contract = RibbonPopupInteractionContract.CollapsedGroup;

        RibbonPopupInteractionPlanner.PlanKey(
                RibbonPopupKeyboardKey.Down,
                items,
                currentIndex: 1,
                hasChildren: false,
                isNestedSubmenu: false,
                contract)
            .Should().Be(new RibbonPopupKeyboardDecision(RibbonPopupKeyboardAction.FocusItem, 2));
        RibbonPopupInteractionPlanner.PlanKey(
                RibbonPopupKeyboardKey.Right,
                items,
                currentIndex: 1,
                hasChildren: true,
                isNestedSubmenu: false,
                contract)
            .Should().Be(new RibbonPopupKeyboardDecision(RibbonPopupKeyboardAction.OpenSubmenu));
        RibbonPopupInteractionPlanner.PlanKey(
                RibbonPopupKeyboardKey.Left,
                items,
                currentIndex: 0,
                hasChildren: false,
                isNestedSubmenu: true,
                contract)
            .Should().Be(new RibbonPopupKeyboardDecision(RibbonPopupKeyboardAction.CloseSubmenu));
    }

    [Fact]
    public void PopupChrome_UsesOneSharedRendererNeutralMetricSet()
    {
        var chrome = RibbonVisualMetrics.PopupChrome;

        chrome.MinWidth.Should().Be(220);
        chrome.MaxWidth.Should().Be(360);
        chrome.ItemMinHeight.Should().Be(28);
        chrome.PopupPadding.Should().Be(new RibbonPopupInsets(4, 4, 4, 4));
        chrome.ItemPadding.Should().Be(new RibbonPopupInsets(10, 5, 10, 5));
        chrome.BorderThickness.Should().Be(1);
        chrome.ShadowDepth.Should().Be(2);
        chrome.ShadowBlurRadius.Should().Be(8);
        chrome.ShadowOpacity.Should().Be(0.22);
    }

    [Fact]
    public void PopupPlacementPlanner_FlipsAboveAndClampsHorizontallyAtScreenEdges()
    {
        var result = RibbonPopupPlacementPlanner.Plan(
            new RibbonPopupRect(790, 570, 24, 24),
            new RibbonPopupRect(0, 0, 220, 120),
            new RibbonPopupRect(0, 0, 800, 600));

        result.Placement.Should().Be(RibbonPopupPlacement.AboveAnchor);
        result.X.Should().Be(580);
        result.Y.Should().Be(449);
    }

    [Fact]
    public void SubmenuPlacementPlanner_FlipsLeftWhenRightEdgeCannotFitAndClampsVertically()
    {
        var result = RibbonPopupPlacementPlanner.PlanSubmenu(
            new RibbonPopupRect(780, -20, 20, 28),
            new RibbonPopupRect(0, 0, 220, 120),
            new RibbonPopupRect(0, 0, 800, 600));

        result.Placement.Should().Be(RibbonPopupSubmenuPlacement.LeftOfAnchor);
        result.X.Should().Be(558);
        result.Y.Should().Be(0);
    }

    [Fact]
    public void PopupMonitorPlanner_SelectsContainingMonitorAndNormalizesDeviceWorkArea()
    {
        var selected = RibbonPopupMonitorPlanner.SelectWorkArea(
            new RibbonPopupRect(1920, 400, 80, 40),
            new[]
            {
                new RibbonPopupMonitorWorkArea(
                    new RibbonPopupRect(0, 0, 1920, 1080),
                    new RibbonPopupRect(0, 0, 1920, 1040)),
                new RibbonPopupMonitorWorkArea(
                    new RibbonPopupRect(1920, 0, 2560, 1440),
                    new RibbonPopupRect(1280, 0, 1706.6667, 1400)),
            },
            new RibbonPopupRect(0, 0, 1, 1));

        selected.Should().Be(new RibbonPopupRect(1280, 0, 1706.6667, 1400));
        RibbonPopupMonitorPlanner.NormalizeFromDevicePixels(
                new RibbonPopupRect(1920, 120, 300, 600),
                new RibbonPopupPoint(1920, 0),
                new RibbonPopupPoint(1280, 0),
                scaleX: 1.5,
                scaleY: 1.5)
            .Should().Be(new RibbonPopupRect(1280, 80, 200, 400));
    }

    private static RibbonGroup CreateGroup(string header, params RibbonControl[] controls) =>
        new(
            header.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant(),
            header,
            KeyTip: null,
            Priority: 0,
            controls,
            RibbonGroupSizing.Default);
}
