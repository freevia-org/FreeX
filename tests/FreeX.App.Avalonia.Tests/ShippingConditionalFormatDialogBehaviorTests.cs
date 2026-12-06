extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit.Abstractions;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Exercises shipping editors through their real rule consumers, without inspection auto-close.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingConditionalFormatDialogBehaviorTests
{
    private readonly ITestOutputHelper _output;

    public ShippingConditionalFormatDialogBehaviorTests(ITestOutputHelper output) => _output = output;

    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    public enum RuleFamily { Highlight, Between, NewFormula, DataBar, ColorScale, IconSet, TopItems, BottomPercent }

    [Theory]
    [InlineData(RuleFamily.Highlight)]
    [InlineData(RuleFamily.Between)]
    [InlineData(RuleFamily.NewFormula)]
    [InlineData(RuleFamily.DataBar)]
    [InlineData(RuleFamily.ColorScale)]
    [InlineData(RuleFamily.TopItems)]
    [InlineData(RuleFamily.BottomPercent)]
    public Task InvalidInput_ShowsOwnedWarningWithoutMutation_AndCanBeCorrectedInTheSameEditor(RuleFamily family) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(family);
        ConfigureValidInputs(dialog, family);
        var (inputId, invalidText, messageKey) = InvalidInput(family);
        var input = Find<TextBox>(dialog, inputId);
        input.Text = invalidText;

        Click(dialog, "ConditionalFormatOkButton");
        await DrainAsync();

        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
            .Should().Contain(UiText.Get(messageKey));
        dialog.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        input.Text.Should().Be(invalidText);
        fixture.AssertUnchanged(before);

        string? closedState = null;
        warning.Closed += (_, _) => closedState = FocusState(dialog, input, warning);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        _output.WriteLine("Warning Closed: " + closedState);
        _output.WriteLine("After dispatch: " + FocusState(dialog, input, warning));
        dialog.OwnedWindows.Should().BeEmpty();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input,
            "validation must restore {0}; Closed: {1}; after dispatch: {2}",
            inputId, closedState, FocusState(dialog, input, warning));
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        fixture.AssertUnchanged(before);

        ConfigureValidInputs(dialog, family);
        Click(dialog, "ConditionalFormatOkButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertAccepted(family);
        fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth + 1);
    });

    [Fact]
    public Task PendingInitialFocus_CannotOverrideValidationFocusAfterTheInitialControlBecomesFocusable() => Run(async fixture =>
    {
        ComboBox? pendingInitial = null;
        using var opened = Window.WindowOpenedEvent.AddClassHandler<Window>((candidate, _) =>
        {
            if (AutomationProperties.GetAutomationId(candidate) != "ConditionalFormatRuleDialog")
                return;
            pendingInitial = ((Control)candidate.Content!).GetLogicalDescendants().OfType<ComboBox>()
                .Single(control => AutomationProperties.GetAutomationId(control) == "ConditionalFormatRuleTypeBox");
            // Hold the real editor's initial target unavailable until after validation recovery.
            // This forces pending initialization independently of rendering speed or timer delays.
            pendingInitial.Focusable = false;
        });
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(RuleFamily.Highlight);
        pendingInitial.Should().NotBeNull();
        pendingInitial!.Focusable.Should().BeFalse();
        var input = Find<TextBox>(dialog, "ConditionalFormatValue1Box");
        input.Text = " ";
        input.Focus().Should().BeTrue();
        Click(dialog, "ConditionalFormatOkButton");
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input);

        var layouts = 0;
        dialog.LayoutUpdated += (_, _) => layouts++;
        pendingInitial.Focusable = true;
        dialog.InvalidateMeasure();
        dialog.UpdateLayout();
        await DrainAsync();

        layouts.Should().BeGreaterThan(0, "the regression must exercise pending initialization's layout trigger");
        _output.WriteLine(FocusState(dialog, input, warning));
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input,
            "the earlier initialization target must not steal authoritative validation focus; {0}", FocusState(dialog, input, warning));
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        fixture.AssertUnchanged(before);
        Click(dialog, "ConditionalFormatCancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged(before);
    });

    [Fact]
    public Task InlineModalCompletion_RestoresValidationFocusAfterTheWarningReleasesItsOwner() => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(RuleFamily.Highlight);
        var initial = Find<ComboBox>(dialog, "ConditionalFormatRuleTypeBox");
        initial.Focus().Should().BeTrue();
        dialog.InvalidateMeasure();
        dialog.UpdateLayout();
        await DrainAsync();
        var input = Find<TextBox>(dialog, "ConditionalFormatValue1Box");
        input.Text = " ";
        // Force the supported synchronous continuation path of ShowDialog's default TCS.
        // Both event dispatches still run on the real headless UI thread.
        WithoutSynchronizationContext(() => Click(dialog, "ConditionalFormatOkButton"));
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        string? closedState = null;
        warning.Closed += (_, _) => closedState = FocusState(dialog, input, warning);
        WithoutSynchronizationContext(() => warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        await DrainAsync();

        _output.WriteLine("Warning Closed: " + closedState);
        _output.WriteLine("After dispatch: " + FocusState(dialog, input, warning));
        warning.Owner.Should().BeNull();
        warning.IsDialog.Should().BeFalse();
        dialog.OwnedWindows.Should().BeEmpty();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input,
            "inline completion must restore the invalid field after warning close; Closed: {0}; after dispatch: {1}",
            closedState, FocusState(dialog, input, warning));
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        fixture.AssertUnchanged(before);
        Click(dialog, "ConditionalFormatCancelButton");
        await fixture.AwaitClosedAsync();
    });

    [Theory]
    [InlineData(RuleFamily.Highlight)]
    [InlineData(RuleFamily.Between)]
    [InlineData(RuleFamily.NewFormula)]
    [InlineData(RuleFamily.DataBar)]
    [InlineData(RuleFamily.ColorScale)]
    [InlineData(RuleFamily.IconSet)]
    [InlineData(RuleFamily.TopItems)]
    [InlineData(RuleFamily.BottomPercent)]
    public Task Cancel_WithValidEditedInputs_PreservesExistingRulesCellsSelectionAndHistory(RuleFamily family) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(family);
        ConfigureValidInputs(dialog, family);

        Click(dialog, "ConditionalFormatCancelButton");
        await fixture.AwaitClosedAsync();

        dialog.IsVisible.Should().BeFalse();
        fixture.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(RuleFamily.Highlight)]
    [InlineData(RuleFamily.Between)]
    [InlineData(RuleFamily.NewFormula)]
    [InlineData(RuleFamily.DataBar)]
    [InlineData(RuleFamily.ColorScale)]
    [InlineData(RuleFamily.IconSet)]
    [InlineData(RuleFamily.TopItems)]
    [InlineData(RuleFamily.BottomPercent)]
    public Task Accept_AppliesToTheSelectedSheet_UndoRedoRestoresRules_AndUiWorkbookRoundTrips(RuleFamily family) => Run(async fixture =>
    {
        var before = fixture.Capture();
        var dialog = await fixture.OpenAsync(family);
        ConfigureValidInputs(dialog, family);

        Click(dialog, "ConditionalFormatOkButton");
        await fixture.AwaitClosedAsync();

        dialog.IsVisible.Should().BeFalse();
        fixture.AssertAccepted(family);
        fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        var accepted = fixture.Sheet.ConditionalFormats.Select(rule => rule.Clone()).ToArray();
        fixture.AssertXlsxRoundTrip(family);

        fixture.WorkbookSession.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertRulesAndCells(before.Rules);
        fixture.WorkbookSession.UndoStackDepth.Should().Be(before.UndoDepth);

        fixture.WorkbookSession.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertRulesAndCells(accepted);
        fixture.AssertAccepted(family);
        fixture.AssertXlsxRoundTrip(family);
    });

    [Fact]
    public Task ClosedWarning_WithNoUsableOwnerTarget_RestoresTheShippingSheetGrid() => Run(async fixture =>
    {
        var owner = fixture.Window;
        var prior = owner.GetVisualDescendants().OfType<TextBox>()
            .First(control => control.Focusable && control.IsVisible && control.IsEffectivelyEnabled);
        var sheetGrid = (Control)typeof(ShippingMainWindow).GetField("_sheetGridHost", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(owner)!;
        sheetGrid.Focus().Should().BeTrue("the real fallback target must be usable before the dialog");
        var outsideBox = new TextBox { Name = "OutsideFocus" };
        var outside = new Window { Content = outsideBox, Width = 200, Height = 120 };
        var child = new Window { Title = "Owner focus grid fallback probe", Content = new Button { Content = "OK" }, Width = 200, Height = 120 };
        try
        {
            // Prepare the external focus target before the close interaction. Creating a new
            // window during Closed would leave unrelated startup activation queued afterward.
            outside.Show();
            outside.UpdateLayout();
            await DrainAsync();
            owner.Activate();
            prior.Focus().Should().BeTrue();
            var completion = child.ShowDialog(owner);
            child.UpdateLayout();
            await DrainAsync();
            prior.IsEnabled = false;
            child.Closed += (_, _) =>
            {
                outsideBox.Focus().Should().BeTrue();
            };
            child.Close();
            await completion;
            await DrainAsync();

            var current = owner.FocusManager!.GetFocusedElement() as Control;
            _output.WriteLine($"After close: focus={current?.GetType().Name}#{current?.Name}; gridFocusable={sheetGrid.Focusable}; gridVisible={sheetGrid.IsVisible}; gridEnabled={sheetGrid.IsEffectivelyEnabled}; gridRoot={ReferenceEquals(TopLevel.GetTopLevel(sheetGrid), owner)}; ownerActive={owner.IsActive}; children={owner.OwnedWindows.Count}");
            owner.FocusManager.GetFocusedElement().Should().BeSameAs(sheetGrid,
                "an invalid prior field and focus outside the owner must retain the real shipping grid fallback");
        }
        finally
        {
            child.Close();
            outside.Close();
            prior.IsEnabled = true;
        }
    });

    private static (string InputId, string Text, string MessageKey) InvalidInput(RuleFamily family) => family switch
    {
        RuleFamily.Highlight => ("ConditionalFormatValue1Box", " ", "ConditionalFormatDialog_InvalidValueMessage"),
        RuleFamily.Between => ("ConditionalFormatValue2Box", " ", "ConditionalFormatDialog_InvalidMaximumValueMessage"),
        RuleFamily.NewFormula => ("ConditionalFormatFormulaBox", "=", "ConditionalFormatDialog_InvalidFormulaMessage"),
        RuleFamily.DataBar => ("ConditionalFormatDataBarMinLengthBox", "101", "ConditionalFormatDialog_InvalidMinimumBarLengthMessage"),
        RuleFamily.ColorScale => ("ConditionalFormatMinColorBox", "invalid-color", "ConditionalFormatDialog_InvalidMinimumColorMessage"),
        RuleFamily.TopItems => ("ConditionalFormatRankBox", "0", "ConditionalFormatDialog_InvalidRankOrPercentMessage"),
        RuleFamily.BottomPercent => ("ConditionalFormatRankBox", "101", "ConditionalFormatDialog_InvalidRankOrPercentMessage"),
        _ => throw new ArgumentOutOfRangeException(nameof(family)),
    };

    private static void ConfigureValidInputs(Window dialog, RuleFamily family)
    {
        if (family == RuleFamily.NewFormula)
        {
            var shell = Find<ListBox>(dialog, "ConditionalFormatRuleShellList");
            shell.SelectedItem = shell.Items.Cast<string>().Single(label =>
                label.Replace("_", string.Empty, StringComparison.Ordinal) ==
                UiText.Get("ConditionalFormatDialog_RuleShell_UseFormula").Replace("_", string.Empty, StringComparison.Ordinal));
            Find<TextBox>(dialog, "ConditionalFormatFormulaBox").Text = "=A1>25";
        }
        else if (family is RuleFamily.Highlight or RuleFamily.Between)
        {
            Find<TextBox>(dialog, "ConditionalFormatValue1Box").Text = "10";
            if (family == RuleFamily.Between)
                Find<TextBox>(dialog, "ConditionalFormatValue2Box").Text = "90";
        }
        else if (family == RuleFamily.DataBar)
        {
            Find<ComboBox>(dialog, "ConditionalFormatDataBarMinTypeBox").SelectedItem = CfThresholdType.Number;
            Find<TextBox>(dialog, "ConditionalFormatDataBarMinValueBox").Text = "5";
            Find<ComboBox>(dialog, "ConditionalFormatDataBarMaxTypeBox").SelectedItem = CfThresholdType.Number;
            Find<TextBox>(dialog, "ConditionalFormatDataBarMaxValueBox").Text = "95";
            Find<TextBox>(dialog, "ConditionalFormatDataBarMinLengthBox").Text = "10";
            Find<TextBox>(dialog, "ConditionalFormatDataBarMaxLengthBox").Text = "80";
            Find<CheckBox>(dialog, "ConditionalFormatDataBarShowBarOnlyBox").IsChecked = true;
            Find<CheckBox>(dialog, "ConditionalFormatDataBarGradientBox").IsChecked = false;
            Find<CheckBox>(dialog, "ConditionalFormatDataBarBorderBox").IsChecked = true;
        }
        else if (family == RuleFamily.ColorScale)
        {
            Find<CheckBox>(dialog, "ConditionalFormatThreeColorBox").IsChecked = true;
            Find<ComboBox>(dialog, "ConditionalFormatColorScaleMinTypeBox").SelectedItem = CfThresholdType.Number;
            Find<TextBox>(dialog, "ConditionalFormatColorScaleMinValueBox").Text = "5";
            Find<ComboBox>(dialog, "ConditionalFormatColorScaleMidTypeBox").SelectedItem = CfThresholdType.Percent;
            Find<TextBox>(dialog, "ConditionalFormatColorScaleMidValueBox").Text = "60";
            Find<ComboBox>(dialog, "ConditionalFormatColorScaleMaxTypeBox").SelectedItem = CfThresholdType.Number;
            Find<TextBox>(dialog, "ConditionalFormatColorScaleMaxValueBox").Text = "95";
            Find<TextBox>(dialog, "ConditionalFormatMinColorBox").Text = "17,34,51";
            Find<TextBox>(dialog, "ConditionalFormatMidColorBox").Text = "68,85,102";
            Find<TextBox>(dialog, "ConditionalFormatMaxColorBox").Text = "119,136,153";
        }
        else if (family == RuleFamily.IconSet)
        {
            Find<ComboBox>(dialog, "ConditionalFormatIconSetBox").SelectedItem = "4Arrows";
            Find<CheckBox>(dialog, "ConditionalFormatIconSetShowValueBox").IsChecked = false;
            Find<CheckBox>(dialog, "ConditionalFormatIconSetReverseBox").IsChecked = true;
            for (var index = 1; index <= 4; index++)
            {
                Find<ComboBox>(dialog, $"ConditionalFormatIconThresholdTypeBox{index}").SelectedItem = CfThresholdType.Percent;
                Find<TextBox>(dialog, $"ConditionalFormatIconThresholdValueBox{index}").Text = ((index - 1) * 25).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        else
        {
            Find<TextBox>(dialog, "ConditionalFormatRankBox").Text = family == RuleFamily.TopItems ? "3" : "25";
        }

        if (family is RuleFamily.Highlight or RuleFamily.Between or RuleFamily.NewFormula or RuleFamily.TopItems or RuleFamily.BottomPercent)
            Find<ComboBox>(dialog, "ConditionalFormatHighlightBox").SelectedItem =
                UiText.Get("ConditionalFormatDialog_FormatPreset_YellowDarkYellowText");
    }

    private static void AssertRuleFields(ConditionalFormat rule, RuleFamily family)
    {
        switch (family)
        {
            case RuleFamily.Highlight:
            case RuleFamily.Between:
                rule.RuleType.Should().Be(CfRuleType.CellValue);
                rule.Operator.Should().Be(family == RuleFamily.Between ? CfOperator.Between : CfOperator.GreaterThan);
                rule.Value1.Should().Be("10");
                if (family == RuleFamily.Between)
                    rule.Value2.Should().Be("90");
                break;
            case RuleFamily.NewFormula:
                rule.RuleType.Should().Be(CfRuleType.Formula);
                rule.FormulaText.Should().Be("A1>25");
                break;
            case RuleFamily.DataBar:
                rule.RuleType.Should().Be(CfRuleType.DataBar);
                rule.DataBarMinThresholdType.Should().Be(CfThresholdType.Number);
                rule.DataBarMinThresholdValue.Should().Be("5");
                rule.DataBarMaxThresholdType.Should().Be(CfThresholdType.Number);
                rule.DataBarMaxThresholdValue.Should().Be("95");
                rule.DataBarMinLength.Should().Be(10);
                rule.DataBarMaxLength.Should().Be(80);
                rule.DataBarShowValue.Should().BeFalse();
                rule.DataBarGradient.Should().BeFalse();
                rule.DataBarBorder.Should().BeTrue();
                break;
            case RuleFamily.ColorScale:
                rule.RuleType.Should().Be(CfRuleType.ColorScale);
                rule.UseThreeColorScale.Should().BeTrue();
                rule.MinThresholdType.Should().Be(CfThresholdType.Number);
                rule.MinThresholdValue.Should().Be("5");
                rule.MidThresholdType.Should().Be(CfThresholdType.Percent);
                rule.MidThresholdValue.Should().Be("60");
                rule.MaxThresholdType.Should().Be(CfThresholdType.Number);
                rule.MaxThresholdValue.Should().Be("95");
                rule.MinColor.Should().Be(new RgbColor(0x11, 0x22, 0x33));
                rule.MidColor.Should().Be(new RgbColor(0x44, 0x55, 0x66));
                rule.MaxColor.Should().Be(new RgbColor(0x77, 0x88, 0x99));
                break;
            case RuleFamily.IconSet:
                rule.RuleType.Should().Be(CfRuleType.IconSet);
                rule.IconSetStyle.Should().Be("4Arrows");
                rule.IconSetShowValue.Should().BeFalse();
                rule.IconSetReverse.Should().BeTrue();
                rule.IconSetThresholds.Select(threshold => (threshold.Type, threshold.Value))
                    .Should().Equal((CfThresholdType.Percent, "0"), (CfThresholdType.Percent, "25"),
                        (CfThresholdType.Percent, "50"), (CfThresholdType.Percent, "75"));
                break;
            case RuleFamily.TopItems:
            case RuleFamily.BottomPercent:
                rule.RuleType.Should().Be(CfRuleType.Top10);
                rule.TopBottomRank.Should().Be(family == RuleFamily.TopItems ? 3 : 25);
                rule.TopBottomPercent.Should().Be(family == RuleFamily.BottomPercent);
                rule.AboveAverage.Should().Be(family == RuleFamily.TopItems);
                break;
        }
        if (family is RuleFamily.Highlight or RuleFamily.Between or RuleFamily.NewFormula or RuleFamily.TopItems or RuleFamily.BottomPercent)
        {
            rule.FormatIfTrue.Should().NotBeNull();
            rule.FormatIfTrue!.FillColor.Should().Be(new CellColor(255, 235, 132));
            rule.FormatIfTrue.FontColor.Should().Be(new CellColor(156, 101, 0));
        }
    }

    private static Task Run(Func<RuleFixture, Task> test) => Headless.Dispatch(async () =>
    {
        // App normally installs this once through DialogControlStyles. These tests construct
        // the shipping window directly, so install the same process-wide, idempotent behavior.
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", throwOnError: true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        using var directory = new TestTemporaryDirectory("freex-shipping-conditional-format-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        RuleFixture? fixture = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new RuleFixture(window);
            await test(fixture);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        CloseOwnedWindows(window);
                        await DrainAsync();
                        if (fixture?.PendingOpener is { } pending)
                            await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        ((IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
                            .Cast<ShippingMainWindow>().Should().NotContain(window);
                    }
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed class RuleFixture
    {
        private readonly ShippingMainWindow _window;
        private readonly Guid _existingRuleId;

        public RuleFixture(ShippingMainWindow window)
        {
            _window = window;
            WorkbookSession = (WorkbookSession)typeof(ShippingMainWindow)
                .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = WorkbookSession.Workbook.AddSheet("ConditionalFormats");
            Sheet.SetCell(CellAddress.Parse("A1", Sheet.Id), new NumberValue(10));
            Sheet.SetCell(CellAddress.Parse("A2", Sheet.Id), new NumberValue(40));
            Sheet.SetCell(CellAddress.Parse("B1", Sheet.Id), new NumberValue(60));
            Sheet.SetCell(CellAddress.Parse("B2", Sheet.Id), new NumberValue(90));
            Sheet.SetCell(CellAddress.Parse("D5", Sheet.Id), new TextValue("untouched"));
            var existing = new ConditionalFormat
            {
                AppliesTo = Range(Sheet, "F1", "F2"), RuleType = CfRuleType.CellValue,
                Operator = CfOperator.GreaterThan, Value1 = "1000", Priority = 1,
                FormatIfTrue = new CellStyle { FillColor = new CellColor(1, 2, 3) },
            };
            _existingRuleId = existing.Id;
            Sheet.ConditionalFormats.Add(existing);
            WorkbookSession.SelectSheet(Sheet.Id);
            WorkbookSession.SelectRange(SelectedRange);
        }

        public WorkbookSession WorkbookSession { get; }
        public Sheet Sheet { get; }
        public GridRange SelectedRange => Range(Sheet, "A1", "B3");
        public Task? PendingOpener { get; private set; }
        public ShippingMainWindow Window => _window;

        public async Task<Window> OpenAsync(RuleFamily family)
        {
            var isNew = family == RuleFamily.NewFormula;
            var method = typeof(ShippingMainWindow).GetMethod(
                isNew ? "ShowConditionalFormatNewRuleDialogAsync" : "ShowConditionalFormatRuleDialogAndApplyAsync",
                BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
                types: isNew ? Type.EmptyTypes : [typeof(string)], modifiers: null)!;
            var token = family switch
            {
                RuleFamily.Highlight => "Greater Than", RuleFamily.Between => "Between", RuleFamily.DataBar => "Data Bar",
                RuleFamily.ColorScale => "Color Scale", RuleFamily.IconSet => "Icon Set",
                RuleFamily.TopItems => "Top 10 Items", RuleFamily.BottomPercent => "Bottom 10%", _ => string.Empty,
            };
            PendingOpener = (Task)method.Invoke(_window, isNew ? null : [token])!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be("ConditionalFormatRuleDialog");
            dialog.Owner.Should().BeSameAs(_window);
            PendingOpener.IsCompleted.Should().BeFalse();
            return dialog;
        }

        public async Task AwaitClosedAsync()
        {
            await DrainAsync();
            var unexpectedWarningText = _window.OwnedWindows
                .SelectMany(dialog => dialog.OwnedWindows.Append(dialog))
                .OfType<AvaloniaUserMessageDialog>()
                .SelectMany(warning => warning.GetVisualDescendants().OfType<TextBlock>())
                .Select(block => block.Text)
                .Where(text => !string.IsNullOrWhiteSpace(text));
            unexpectedWarningText.Should().BeEmpty("valid input or Cancel must not leave a validation warning open");
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
        }

        public StateSnapshot Capture() => new(Sheet.ConditionalFormats.Select(rule => rule.Clone()).ToArray(),
            WorkbookSession.UndoStackDepth, WorkbookSession.UndoStackVersion, WorkbookSession.IsDirty,
            WorkbookSession.DirtyGeneration, WorkbookSession.SelectedRange);

        public void AssertUnchanged(StateSnapshot expected)
        {
            AssertRulesAndCells(expected.Rules);
            WorkbookSession.UndoStackDepth.Should().Be(expected.UndoDepth);
            WorkbookSession.UndoStackVersion.Should().Be(expected.UndoVersion);
            WorkbookSession.IsDirty.Should().Be(expected.IsDirty);
            WorkbookSession.DirtyGeneration.Should().Be(expected.DirtyGeneration);
            WorkbookSession.SelectedRange.Should().Be(expected.Selection);
        }

        public void AssertRulesAndCells(ConditionalFormat[] expected)
        {
            Sheet.ConditionalFormats.Should().BeEquivalentTo(expected, configuration => configuration.WithStrictOrdering());
            AssertCells(Sheet);
        }

        public void AssertAccepted(RuleFamily family)
        {
            Sheet.ConditionalFormats.Should().HaveCount(2);
            AssertExistingRule(Sheet.ConditionalFormats.Single(rule => rule.Id == _existingRuleId));
            Sheet.ConditionalFormats.Single(rule => rule.Id == _existingRuleId).AppliesTo.Should().Be(Range(Sheet, "F1", "F2"));
            var added = Sheet.ConditionalFormats.Single(rule => rule.Id != _existingRuleId);
            added.AppliesTo.Should().Be(SelectedRange);
            added.AdditionalRanges.Should().BeNullOrEmpty();
            AssertRuleFields(added, family);
            AssertCells(Sheet);
            WorkbookSession.Workbook.Sheets.Where(sheet => sheet.Id != Sheet.Id)
                .Should().OnlyContain(sheet => sheet.ConditionalFormats.Count == 0);
        }

        public void AssertXlsxRoundTrip(RuleFamily family)
        {
            // Serialize the actual UI-modified workbook; this is adapter proof, not a native picker claim.
            using var output = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(WorkbookSession.Workbook, output);
            output.Length.Should().BeGreaterThan(0);
            output.Position = 0;
            var loaded = adapter.Load(output);
            var sheet = loaded.Sheets.Single(item => item.Name == Sheet.Name);
            sheet.ConditionalFormats.Should().HaveCount(2);
            AssertExistingRule(sheet.ConditionalFormats.Single(rule => rule.AppliesTo == Range(sheet, "F1", "F2")));
            var added = sheet.ConditionalFormats.Single(rule => rule.AppliesTo == Range(sheet, "A1", "B3"));
            added.AdditionalRanges.Should().BeNullOrEmpty();
            AssertRuleFields(added, family);
            AssertCells(sheet);
            loaded.Sheets.Where(item => item.Id != sheet.Id).Should().OnlyContain(item => item.ConditionalFormats.Count == 0);
        }

        private static void AssertExistingRule(ConditionalFormat rule)
        {
            rule.RuleType.Should().Be(CfRuleType.CellValue);
            rule.Operator.Should().Be(CfOperator.GreaterThan);
            rule.Value1.Should().Be("1000");
            rule.FormatIfTrue.Should().NotBeNull();
            rule.FormatIfTrue!.FillColor.Should().Be(new CellColor(1, 2, 3));
        }

        private static void AssertCells(Sheet sheet)
        {
            sheet.GetValue(CellAddress.Parse("A1", sheet.Id)).Should().Be(new NumberValue(10));
            sheet.GetValue(CellAddress.Parse("A2", sheet.Id)).Should().Be(new NumberValue(40));
            sheet.GetValue(CellAddress.Parse("B1", sheet.Id)).Should().Be(new NumberValue(60));
            sheet.GetValue(CellAddress.Parse("B2", sheet.Id)).Should().Be(new NumberValue(90));
            sheet.GetValue(CellAddress.Parse("D5", sheet.Id)).Should().Be(new TextValue("untouched"));
        }
    }

    private sealed record StateSnapshot(ConditionalFormat[] Rules, int UndoDepth, long UndoVersion,
        bool IsDirty, int DirtyGeneration, GridRange Selection);

    private static GridRange Range(Sheet sheet, string start, string end) =>
        new(CellAddress.Parse(start, sheet.Id), CellAddress.Parse(end, sheet.Id));

    private static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Window dialog, string id) =>
        Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CloseOwnedWindows(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            CloseOwnedWindows(child);
            child.Close();
        }
    }

    private static void WithoutSynchronizationContext(Action action)
    {
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(null);
            action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static string FocusState(Window dialog, TextBox input, Window warning)
    {
        var focused = dialog.FocusManager?.GetFocusedElement() as Control;
        return $"focus={focused?.GetType().Name}#{(focused is null ? "<none>" : AutomationProperties.GetAutomationId(focused))}; " +
            $"ownerActive={dialog.IsActive}; ownerEnabled={dialog.IsEnabled}/{dialog.IsEffectivelyEnabled}; " +
            $"inputFocusable={input.Focusable}; inputEnabled={input.IsEffectivelyEnabled}; inputFocused={input.IsFocused}; " +
            $"childIsDialog={warning.IsDialog}; childOwnerSame={ReferenceEquals(warning.Owner, dialog)}; ownedChildren={dialog.OwnedWindows.Count}";
    }

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class ShippingConditionalFormatWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
