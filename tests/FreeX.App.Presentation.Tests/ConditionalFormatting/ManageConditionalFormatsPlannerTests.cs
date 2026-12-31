using System.Diagnostics;
using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using Free.Shared.Localization;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.ConditionalFormatting;

public sealed class ManageConditionalFormatsPlannerTests
{
    [Fact]
    public void SourceOwnership_UsesSharedStructuredTableOverlapPolicy()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryFileLocator.FindDirectory(
                "src",
                "FreeX.App.Presentation",
                "ConditionalFormatting"),
            "ManageConditionalFormatsPlanner.cs"));

        source.Should().Contain("StructuredTableSelectionPlanner.FindOverlappingTableRange(sheet, selectionRange)");
        source.Should().NotContain("foreach (var table in sheet.StructuredTables)");
    }

    [Fact]
    public void CreateDialogPlan_DefaultsToSelectionAndIncludesIntersectingTableScope()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet1");
        var tableRange = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 6, 4));
        var selection = new GridRange(new CellAddress(sheet.Id, 3, 3), new CellAddress(sheet.Id, 3, 3));
        sheet.StructuredTables.Add(new StructuredTableModel { Id = 1, Name = "Sales", DisplayName = "Sales", Range = tableRange });

        var plan = ManageConditionalFormatsPlanner.CreateDialogPlan(sheet, selection);

        plan.DefaultScope.Should().Be(ManageConditionalFormatScope.Selection);
        plan.ScopeOptions.Select(option => option.Scope).Should().Equal(
            ManageConditionalFormatScope.Sheet,
            ManageConditionalFormatScope.Table,
            ManageConditionalFormatScope.Selection);
        plan.ScopeOptions.Single(option => option.Scope == ManageConditionalFormatScope.Table).Range.Should().Be(tableRange);
        plan.DefaultScopeOption.LabelKey.Should().Be(ManageConditionalFormatsPlanner.ScopeCurrentSelectionKey);
        plan.DefaultNewRuleRange.Should().Be(selection);
    }

    [Fact]
    public void DefaultNewRuleRange_UsesFirstRuleThenA1WhenNoSelectionExists()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet1");
        var firstRule = CreateRule(sheet.Id, 4, 3, 1);
        sheet.ConditionalFormats.Add(firstRule);

        ManageConditionalFormatsPlanner.DefaultNewRuleRange(sheet, selection: null)
            .Should().Be(firstRule.AppliesTo);

        var emptySheet = new Workbook("Book").AddSheet("Sheet1");
        ManageConditionalFormatsPlanner.DefaultNewRuleRange(emptySheet, selection: null)
            .Should().Be(new GridRange(new CellAddress(emptySheet.Id, 1, 1), new CellAddress(emptySheet.Id, 1, 1)));
    }

    [Fact]
    public void AppliesToRangeText_RoundTripsExcelAbsoluteReferencesAndRequestText()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 2, 2), new CellAddress(sheetId, 5, 4));
        var ruleId = Guid.NewGuid();

        ManageConditionalFormatsPlanner.FormatAppliesToRange(range).Should().Be("$B$2:$D$5");
        ManageConditionalFormatsPlanner.TryParseAppliesToText(" $B$2:$D$5 ", sheetId, out var parsed)
            .Should().BeTrue();
        parsed.Should().Be(range);
        ManageConditionalFormatsPlanner.CreateAppliesToRangeSelectionRequest(ruleId, " $B$2:$D$5 ")
            .Should().Be(new ConditionalFormatAppliesToRangeSelectionRequest(ruleId, "$B$2:$D$5", CollapseDialog: true));
    }

    [Fact]
    public void AppliesToRanges_RoundTripDisjointAreasAndQuotedCurrentSheet()
    {
        var sheetId = SheetId.New();
        var rule = new ConditionalFormat
        {
            AppliesTo = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 3, 1)),
            AdditionalRanges = [new GridRange(new CellAddress(sheetId, 1, 3), new CellAddress(sheetId, 3, 3))]
        };

        ManageConditionalFormatsPlanner.FormatAppliesToRanges(rule).Should().Be("$A$1:$A$3,$C$1:$C$3");
        ManageConditionalFormatsPlanner.TryParseAppliesToRanges(
            "='O''Brien, Data'!$A$1:$A$3,'O''Brien, Data'!$C$1:$C$3",
            sheetId, "O'Brien, Data", out var ranges).Should().BeTrue();
        ranges.Should().Equal(rule.AllRanges);
    }

    [Theory]
    [InlineData("$A$1:$A$3,")]
    [InlineData("$A$1,,C2")]
    [InlineData("$A$1,not a range")]
    [InlineData("'Other, Sheet'!A1,B2")]
    [InlineData("'Unclosed,Sheet!A1")]
    [InlineData("A1::B2")]
    public void AppliesToRanges_RejectsEntireInvalidEdit(string text)
    {
        ManageConditionalFormatsPlanner.TryParseAppliesToRanges(text, SheetId.New(), "Sheet1", out var ranges)
            .Should().BeFalse();
        ranges.Should().BeEmpty();
    }

    [Fact]
    public void DescribeRule_ReturnsResourcePlanForIconSetFlags()
    {
        var rule = new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "5Arrows",
            IconSetShowValue = false,
            IconSetReverse = true
        };
        rule.IconOverrides.Add(new CfIconOverride("3TrafficLights1", 0));

        var description = ManageConditionalFormatsPlanner.DescribeRule(rule);

        description.ResourceKey.Should().Be("ManageConditionalFormats_RuleIconSetWithFlags");
        description.Arguments[0].Should().Be(new LiteralDescriptionArgument("5Arrows"));
        description.Arguments[1]
            .Should().BeOfType<ResourceListDescriptionArgument>()
            .Which.ResourceKeys.Should().Equal(
                "ManageConditionalFormats_IconFlagReverse",
                "ManageConditionalFormats_IconFlagIconsOnly",
                "ManageConditionalFormats_IconFlagCustomIcons");
    }

    [Fact]
    public void DescribeRule_UsesResourceArgumentForLocalizedDatePeriod()
    {
        var description = ManageConditionalFormatsPlanner.DescribeRule(new ConditionalFormat
        {
            RuleType = CfRuleType.DateOccurring,
            DateOccurringPeriod = "last7Days"
        });

        description.ResourceKey.Should().Be("ManageConditionalFormats_RuleDateOccurring");
        description.Arguments.Should().ContainSingle()
            .Which.Should().Be(new ResourceDescriptionArgument("ManageConditionalFormats_DateLast7Days"));
    }

    [Fact]
    public void ResolveDescription_LocalizesResourceArgumentsAndListsThroughSharedResolver()
    {
        var resources = new Dictionary<string, string>
        {
            ["Rule"] = "{0}: {1} ({2})",
            ["Period"] = "today",
            ["Separator"] = " / ",
            ["Reverse"] = "reverse",
            ["IconsOnly"] = "icons only"
        };
        var text = new ResourceKeyTextResolver(
            key => resources[key],
            (key, arguments) => string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                resources[key],
                arguments));
        var description = ManageConditionalFormatRuleDescription.Resource(
            "Rule",
            ManageConditionalFormatDescriptionArgument.Literal("5Arrows"),
            ManageConditionalFormatDescriptionArgument.Resource("Period"),
            new ResourceListDescriptionArgument(["Reverse", "IconsOnly"], "Separator"));

        ManageConditionalFormatsPlanner.ResolveDescription(description, text)
            .Should().Be("5Arrows: today (reverse / icons only)");
        ManageConditionalFormatsPlanner.ResolveDescription(
                ManageConditionalFormatRuleDescription.Literal("fallback"),
                text)
            .Should().Be("fallback");
    }

    [Fact]
    public void CreatePreviewPlan_UsesPortableFillAndTextStyle()
    {
        var rule = new ConditionalFormat
        {
            RuleType = CfRuleType.ColorScale,
            UseThreeColorScale = true,
            MinColor = new RgbColor(99, 190, 123),
            MidColor = new RgbColor(255, 235, 132),
            MaxColor = new RgbColor(248, 105, 107),
            FormatIfTrue = new CellStyle
            {
                FontColor = new CellColor(12, 34, 56),
                Bold = true,
                Underline = true
            }
        };

        var preview = ManageConditionalFormatsPlanner.CreatePreviewPlan(rule);

        preview.SampleTextKey.Should().Be(ManageConditionalFormatsPlanner.FormatPreviewSampleKey);
        preview.Fill.IsGradient.Should().BeTrue();
        preview.Fill.Stops.Should().Equal(
            new PresentationRgb(99, 190, 123),
            new PresentationRgb(255, 235, 132),
            new PresentationRgb(248, 105, 107));
        preview.Foreground.Should().Be(new PresentationRgb(12, 34, 56));
        preview.Bold.Should().BeTrue();
        preview.Underline.Should().BeTrue();
        preview.Italic.Should().BeFalse();
        preview.Strikethrough.Should().BeFalse();
    }

    [Fact]
    public void StopIfTrueTextKey_ReturnsResourceKeyOnlyForEnabledRules()
    {
        ManageConditionalFormatsPlanner.StopIfTrueTextKey(new ConditionalFormat { StopIfTrue = true })
            .Should().Be(ManageConditionalFormatsPlanner.StopIfTrueEnabledKey);
        ManageConditionalFormatsPlanner.StopIfTrueTextKey(new ConditionalFormat())
            .Should().BeNull();
    }

    [Fact]
    public void DuplicateRule_InsertsDeepCopyBelowSelectedRuleWithNewIdentity()
    {
        var sheetId = SheetId.New();
        var first = CreateRule(sheetId, 1, 1, 1);
        var selected = CreateRule(sheetId, 2, 1, 2);
        selected.RuleType = CfRuleType.IconSet;
        selected.IconSetStyle = "5Arrows";
        selected.IconSetThresholds.Add(new CfThresholdModel(CfThresholdType.Percent, "25"));
        selected.IconOverrides.Add(new CfIconOverride("3TrafficLights1", 0));
        selected.FormatIfTrue = new CellStyle { Bold = true, FillColor = new CellColor(1, 2, 3) };
        selected.NativeChildXmls =
        [
            """<extLst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><ext uri="{B025F937-6E4E-48BE-B07C-B91C50BE2FA4}"><x14:id xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main">{11111111-2222-3333-4444-555555555555}</x14:id></ext><ext uri="{FUTURE}" /></extLst>"""
        ];
        var duplicateId = Guid.NewGuid();

        var result = ManageConditionalFormatsPlanner.DuplicateRule([first, selected], selected.Id, duplicateId);

        result.Select(rule => rule.Id).Should().Equal(first.Id, selected.Id, duplicateId);
        result.Select(rule => rule.Priority).Should().Equal(1, 2, 3);

        var duplicate = result[2];
        duplicate.AppliesTo.Should().Be(selected.AppliesTo);
        duplicate.RuleType.Should().Be(CfRuleType.IconSet);
        duplicate.IconSetThresholds.Should().Equal(selected.IconSetThresholds);
        duplicate.IconOverrides.Should().Equal(selected.IconOverrides);
        duplicate.FormatIfTrue.Should().NotBeSameAs(selected.FormatIfTrue);
        duplicate.FormatIfTrue.Should().Be(selected.FormatIfTrue);
        duplicate.NativeChildXmls.Should().ContainSingle(xml => xml.Contains("{FUTURE}", StringComparison.Ordinal));
        duplicate.NativeChildXmls.Should().NotContain(xml => xml.Contains("11111111-2222-3333-4444-555555555555", StringComparison.Ordinal));
    }

    [Fact]
    public void ReplaceRule_PreservesRuleSlotAndReprioritizesEditedRule()
    {
        var sheetId = SheetId.New();
        var first = CreateRule(sheetId, 1, 1, 1);
        var second = CreateRule(sheetId, 2, 1, 2);
        var edited = CreateRule(sheetId, 5, 3, 99, second.Id);
        edited.StopIfTrue = true;

        var result = ManageConditionalFormatsPlanner.ReplaceRule([first, second], edited);

        result.Select(rule => rule.Id).Should().Equal(first.Id, second.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2);
        result[1].AppliesTo.Should().Be(edited.AppliesTo);
        result[1].StopIfTrue.Should().BeTrue();
    }

    [Fact]
    public void DeleteRule_RemovesOnlyMatchingRuleAndReassignsPriorities()
    {
        var sheetId = SheetId.New();
        var first = CreateRule(sheetId, 1, 1, 5);
        var second = CreateRule(sheetId, 2, 1, 8);
        var third = CreateRule(sheetId, 3, 1, 13);

        var result = ManageConditionalFormatsPlanner.DeleteRule([first, second, third], second.Id);

        result.Select(rule => rule.Id).Should().Equal(first.Id, third.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2);
    }

    [Fact]
    public void MoveRule_ReordersOneStepAndReassignsPriorities()
    {
        var sheetId = SheetId.New();
        var first = CreateRule(sheetId, 1, 1, 1);
        var second = CreateRule(sheetId, 2, 1, 2);
        var third = CreateRule(sheetId, 3, 1, 3);

        var movedDown = ManageConditionalFormatsPlanner.MoveRule(
            [first, second, third],
            first.Id,
            ConditionalFormatRuleMoveDirection.Down);
        var movedBackUp = ManageConditionalFormatsPlanner.MoveRule(
            movedDown,
            first.Id,
            ConditionalFormatRuleMoveDirection.Up);

        movedDown.Select(rule => rule.Id).Should().Equal(second.Id, first.Id, third.Id);
        movedDown.Select(rule => rule.Priority).Should().Equal(1, 2, 3);
        movedBackUp.Select(rule => rule.Id).Should().Equal(first.Id, second.Id, third.Id);
    }

    [Fact]
    public void ApplyRuleRange_UpdatesOnlyTargetRuleRange()
    {
        var sheetId = SheetId.New();
        var first = CreateRule(sheetId, 1, 1, 1);
        var second = CreateRule(sheetId, 2, 1, 2);
        var newRange = new GridRange(new CellAddress(sheetId, 4, 4), new CellAddress(sheetId, 8, 6));

        var result = ManageConditionalFormatsPlanner.ApplyRuleRange([first, second], second.Id, newRange);

        result.Select(rule => rule.Id).Should().Equal(first.Id, second.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2);
        result[0].AppliesTo.Should().Be(first.AppliesTo);
        result[1].AppliesTo.Should().Be(newRange);
    }

    [Fact]
    public void MoveRule_FilteredScopeSwapsVisibleNeighboursAndClonesFinalGraphOnce()
    {
        var sheetId = SheetId.New();
        var visibleFirst = CreatePopulatedRule(sheetId, 1, 1, 9);
        var hidden = CreatePopulatedRule(sheetId, 10, 1, 8);
        var visibleSecond = CreatePopulatedRule(sheetId, 2, 1, 7);
        var source = new[] { visibleFirst, hidden, visibleSecond };
        var scope = new GridRange(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, 3, 1));

        var result = ManageConditionalFormatsPlanner.MoveRule(
            source,
            scope,
            visibleSecond.Id,
            ConditionalFormatRuleMoveDirection.Up);

        result.Select(rule => rule.Id).Should().Equal(visibleSecond.Id, hidden.Id, visibleFirst.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2, 3);
        for (var index = 0; index < result.Count; index++)
        {
            var original = source.Single(rule => rule.Id == result[index].Id);
            result[index].Should().NotBeSameAs(original);
            result[index].FormatIfTrue.Should().NotBeSameAs(original.FormatIfTrue);
            result[index].IconSetThresholds.Should().NotBeSameAs(original.IconSetThresholds);
            result[index].IconOverrides.Should().NotBeSameAs(original.IconOverrides);
        }
    }

    [Fact]
    public void MoveRule_MissingIdentityStillReturnsIndependentNormalizedRules()
    {
        var sheetId = SheetId.New();
        var first = CreatePopulatedRule(sheetId, 1, 1, 8);
        var second = CreatePopulatedRule(sheetId, 2, 1, 4);

        var result = ManageConditionalFormatsPlanner.MoveRule(
            [first, second],
            Guid.NewGuid(),
            ConditionalFormatRuleMoveDirection.Down);

        result.Select(rule => rule.Id).Should().Equal(first.Id, second.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2);
        result[0].Should().NotBeSameAs(first);
        result[1].Should().NotBeSameAs(second);
        result[0].FormatIfTrue.Should().NotBeSameAs(first.FormatIfTrue);
        result[1].FormatIfTrue.Should().NotBeSameAs(second.FormatIfTrue);
    }

    [Fact]
    public void MutationSource_ClonesEachFinalRuleWithoutReprioritizeRoundTrips()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryFileLocator.FindDirectory(
                "src",
                "FreeX.App.Presentation",
                "ConditionalFormatting"),
            "ManageConditionalFormatsPlanner.cs"));

        source.Should().NotContain("Reprioritize(rules).ToList()");
        source.Should().NotContain("rules.Where(rule => rule.Id != ruleId).ToList()");
        source.Should().Contain("new List<ConditionalFormat>(rules.Count");
    }

    [BenchmarkFact]
    public void Benchmark_MoveRuleLargePopulatedSet_ReportsTimingAndAllocation()
    {
        const int ruleCount = 1_000;
        const int iterations = 5;
        var sheetId = SheetId.New();
        var rules = new List<ConditionalFormat>(ruleCount);
        for (var index = 0; index < ruleCount; index++)
            rules.Add(CreatePopulatedRule(sheetId, (uint)index + 1, 1, ruleCount - index));

        var targetId = rules[ruleCount / 2].Id;
        ManageConditionalFormatsPlanner.MoveRule(
            rules, targetId, ConditionalFormatRuleMoveDirection.Down).Should().HaveCount(ruleCount);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var timings = new List<double>(iterations);
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var observedRuleCount = 0;
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var stopwatch = Stopwatch.StartNew();
            var moved = ManageConditionalFormatsPlanner.MoveRule(
                rules, targetId, ConditionalFormatRuleMoveDirection.Down);
            stopwatch.Stop();
            timings.Add(stopwatch.Elapsed.TotalMilliseconds);
            observedRuleCount += moved.Count;
        }

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        var ordered = timings.OrderBy(value => value).ToArray();
        var p95 = ordered[Math.Clamp((int)Math.Ceiling(ordered.Length * 0.95) - 1, 0, ordered.Length - 1)];

        observedRuleCount.Should().Be(ruleCount * iterations);
        Console.WriteLine(
            "PERF MANAGE_CF_MOVE " +
            $"rules={ruleCount} steps={iterations} mean_ms={timings.Average():F2} " +
            $"p95_ms={p95:F2} max_ms={ordered[^1]:F2} allocated_bytes={allocatedBytes:N0}");
        timings.Average().Should().BeGreaterThan(0);
    }

    [Fact]
    public void BuildResultRules_FilteredScopeKeepsEditedRulesInOriginalVisibleSlots()
    {
        var sheetId = SheetId.New();
        var firstVisible = CreateRule(sheetId, 2, 1, 1);
        var hidden = CreateRule(sheetId, 8, 1, 2);
        var secondVisible = CreateRule(sheetId, 3, 1, 3);
        var editedSecond = CreateRule(sheetId, 20, 4, 7, secondVisible.Id);
        var selection = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 1));

        var result = ManageConditionalFormatsPlanner.BuildResultRules(
            [firstVisible, hidden, secondVisible],
            selection,
            filterToSelection: true,
            [editedSecond, firstVisible]);

        result.Select(rule => rule.Id).Should().Equal(secondVisible.Id, hidden.Id, firstVisible.Id);
        result.Select(rule => rule.Priority).Should().Equal(1, 2, 3);
        result[0].AppliesTo.Should().Be(editedSecond.AppliesTo);
    }

    private static ConditionalFormat CreateRule(
        SheetId sheetId,
        uint row,
        uint col,
        int priority,
        Guid? id = null) =>
        new()
        {
            Id = id ?? Guid.NewGuid(),
            AppliesTo = new GridRange(new CellAddress(sheetId, row, col), new CellAddress(sheetId, row, col)),
            Priority = priority,
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "1",
            FormatIfTrue = new CellStyle { Italic = true }
        };

    private static ConditionalFormat CreatePopulatedRule(
        SheetId sheetId,
        uint row,
        uint col,
        int priority)
    {
        var rule = CreateRule(sheetId, row, col, priority);
        rule.IconSetThresholds.AddRange(
        [
            new CfThresholdModel(CfThresholdType.Number, "0"),
            new CfThresholdModel(CfThresholdType.Percent, "50")
        ]);
        rule.IconOverrides.AddRange(
        [
            new CfIconOverride("3Arrows", 0),
            new CfIconOverride("3Arrows", 2)
        ]);
        return rule;
    }
}
