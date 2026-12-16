using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed partial class RemainingDialogTests
{
    [Fact]
    public void ForecastSheetDialog_TryCreateResult_RequiresPositivePeriods()
    {
        ForecastSheetDialog.TryCreateResult("0", out _, out var error).Should().BeFalse();

        error.Should().Contain("positive");
    }

    [Fact]
    public void ForecastSheetDialog_TryCreateResult_AcceptsPositivePeriods()
    {
        ForecastSheetDialog.TryCreateResult("12", out var result, out var error).Should().BeTrue(error);

        result.Should().Be(new ForecastSheetDialogResult(12));
    }

    [Fact]
    public void ForecastSheetDialog_TryCreateResult_PreservesSelectedChartType()
    {
        ForecastSheetDialog.TryCreateResult("12", out var result, out var error, ChartType.Column)
            .Should().BeTrue(error);

        result.Should().Be(new ForecastSheetDialogResult(12, ChartType.Column));
    }

    [Fact]
    public void ForecastSheetDialog_TryCreateResult_PreservesConfidenceSelection()
    {
        ForecastSheetDialog.TryCreateResult(
                "12",
                out var result,
                out var error,
                ChartType.Line,
                includeConfidenceInterval: false,
                confidenceLevelPercent: 90)
            .Should().BeTrue(error);

        result.Should().Be(new ForecastSheetDialogResult(12, ChartType.Line, false, 0.9));
    }

    [Fact]
    public void ForecastSheetDialog_ConfidenceSliderIsAccessibleAndBounded()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("_confidenceLevelSlider.Minimum = 1;");
        source.Should().Contain("_confidenceLevelSlider.Maximum = 99;");
        source.Should().Contain("AutomationProperties.SetAutomationId(_confidenceLevelSlider, \"ForecastConfidenceLevelSlider\");");
        source.Should().Contain("AutomationProperties.SetHelpText(_confidenceLevelSlider, UiText.Get(\"ForecastSheet_ConfidenceLevelHelpText\"));");
    }

    [Fact]
    public void ForecastSheetDialog_TryCreateResult_PreservesSeasonalityOption()
    {
        ForecastSheetDialog.TryCreateResult(
                "12",
                out var result,
                out var error,
                seasonalityOption: 12)
            .Should().BeTrue(error);

        result.SeasonalityOption.Should().Be(12);
    }

    [Fact]
    public void ForecastSheetDialog_SeasonalityControlsAreAccessible()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("AutomationProperties.SetAutomationId(_seasonalityBox, \"ForecastSeasonalityModeBox\");");
        source.Should().Contain("AutomationProperties.SetAutomationId(_manualSeasonalityBox, \"ForecastManualSeasonalityBox\");");
        source.Should().Contain("ForecastSheetPlanner.TryParseSeasonalityPeriod(_manualSeasonalityBox.Text, out seasonalityOption)");
    }

    [Fact]
    public void ForecastSheetDialogOpenedFromKeyboard_FocusesPeriodsBox()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("Loaded += (_, _) => FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("DialogFocus.FocusAndSelect(_periodsBox);");
    }

    [Fact]
    public void ForecastSheetDialog_PeriodsBoxExposesAutomationMetadata()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("AutomationProperties.SetName(_periodsBox, UiText.Get(\"ForecastSheet_PeriodsAutomationName\"));");
        source.Should().Contain("AutomationProperties.SetAutomationId(_periodsBox, \"ForecastPeriodsBox\");");
        source.Should().Contain("AutomationProperties.SetHelpText(_periodsBox, UiText.Get(\"ForecastSheet_PeriodsHelpText\"));");
    }

    [Fact]
    public void ForecastSheetDialog_ChartTypeBoxExposesLineAndColumnChoices()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("AutomationProperties.SetAutomationId(_chartTypeBox, \"ForecastChartTypeBox\");");
        source.Should().Contain("UiText.Get(\"ChartType_Line\")");
        source.Should().Contain("UiText.Get(\"ChartType_ClusteredColumn\")");
        source.Should().Contain("_chartTypeBox.SelectedIndex == 1 ? ChartType.Column : ChartType.Line");
    }

    [Fact]
    public void ForecastSheetDialog_UsesExcelLikeCreateDefaultAction()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");
        var helperSource = ReadClassSource("ObjectSizingDialogs.cs", "public sealed class ObjectSizeDialog", "public sealed class ObjectRotationDialog");

        source.Should().Contain("new StackPanel { Margin = new Thickness(16) }");
        source.Should().Contain("UiText.Get(\"ForecastSheet_PeriodsLabel\")");
        source.Should().Contain("UiText.Get(\"ChartTypePicker_ChooseChartTypeHeading\")");
        source.Should().Contain("DialogButtonRowFactory.Create(");
        source.Should().Contain("acceptContent: UiText.Get(\"ForecastSheet_CreateButton\")");
        helperSource.Should().Contain("DialogButtonRowFactory.Create(accept, 72, acceptContent: acceptContent ?? UiText.Ok)");
    }

    [Fact]
    public void ForecastSheetDialogInvalidPeriods_ShowsOwnedWarningAndRefocusesInput()
    {
        var source = ReadClassSource("ForecastSheetDialog.cs", "public sealed class ForecastSheetDialog", "public sealed record __NoNextForecastSheetDialog");

        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this,");
        source.Should().Contain("error ?? UiText.Get(\"ForecastSheet_InvalidPeriodsMessage\")");
        source.Should().Contain("Title, _periodsBox");
    }
}
