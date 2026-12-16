using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed record ForecastSheetDialogResult(
    uint Periods,
    ChartType ChartType = ChartType.Line,
    bool IncludeConfidenceInterval = true,
    double ConfidenceLevel = 0.95,
    int SeasonalityOption = 1,
    bool IncludeForecastStatistics = false,
    int DataCompletionOption = 1,
    int AggregationOption = 0,
    string ForecastStartText = "");

public sealed class ForecastSheetDialog : Window
{
    private readonly TextBox _periodsBox = new();
    private readonly TextBox _forecastStartBox = new();
    private readonly ComboBox _chartTypeBox = new();
    private readonly CheckBox _confidenceIntervalCheckBox = new();
    private readonly Slider _confidenceLevelSlider = new();
    private readonly TextBlock _confidenceLevelValue = new();
    private readonly ComboBox _seasonalityBox = new();
    private readonly TextBox _manualSeasonalityBox = new();
    private readonly CheckBox _forecastStatisticsCheckBox = new();
    private readonly ComboBox _missingPointsBox = new();
    private readonly ComboBox _duplicateAggregationBox = new();

    public ForecastSheetDialogResult Result { get; private set; } = new(3);

    public ForecastSheetDialog(uint periods = 3, ChartType chartType = ChartType.Line)
    {
        Result = new ForecastSheetDialogResult(periods, NormalizeChartType(chartType));
        Title = UiText.Get("ForecastSheet_Title");
        Width = 320;
        Height = 630;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        _periodsBox.Text = periods.ToString(CultureInfo.InvariantCulture);
        AutomationProperties.SetName(_periodsBox, UiText.Get("ForecastSheet_PeriodsAutomationName"));
        AutomationProperties.SetAutomationId(_periodsBox, "ForecastPeriodsBox");
        AutomationProperties.SetHelpText(_periodsBox, UiText.Get("ForecastSheet_PeriodsHelpText"));
        _chartTypeBox.Items.Add(new ComboBoxItem { Content = UiText.Get("ChartType_Line") });
        _chartTypeBox.Items.Add(new ComboBoxItem { Content = UiText.Get("ChartType_ClusteredColumn") });
        _chartTypeBox.SelectedIndex = Result.ChartType == ChartType.Column ? 1 : 0;
        AutomationProperties.SetName(_chartTypeBox, UiText.Get("ChartTypePicker_ChooseChartTypeHeading"));
        AutomationProperties.SetAutomationId(_chartTypeBox, "ForecastChartTypeBox");
        AutomationProperties.SetHelpText(_chartTypeBox, UiText.Get("ChartTypePicker_ChooseChartTypeHeading"));
        _confidenceIntervalCheckBox.Content = UiText.Get("ForecastSheet_ConfidenceIntervalLabel");
        _confidenceIntervalCheckBox.IsChecked = true;
        AutomationProperties.SetName(_confidenceIntervalCheckBox, UiText.Get("ForecastSheet_ConfidenceIntervalLabel"));
        AutomationProperties.SetAutomationId(_confidenceIntervalCheckBox, "ForecastConfidenceIntervalCheckBox");
        AutomationProperties.SetHelpText(
            _confidenceIntervalCheckBox,
            UiText.Get("ForecastSheet_ConfidenceIntervalHelpText"));
        _confidenceLevelSlider.Minimum = 1;
        _confidenceLevelSlider.Maximum = 99;
        _confidenceLevelSlider.Value = 95;
        _confidenceLevelSlider.TickFrequency = 1;
        _confidenceLevelSlider.IsSnapToTickEnabled = true;
        AutomationProperties.SetName(_confidenceLevelSlider, UiText.Get("ForecastSheet_ConfidenceLevelLabel"));
        AutomationProperties.SetAutomationId(_confidenceLevelSlider, "ForecastConfidenceLevelSlider");
        AutomationProperties.SetHelpText(_confidenceLevelSlider, UiText.Get("ForecastSheet_ConfidenceLevelHelpText"));
        _confidenceLevelValue.Text = "95%";
        _confidenceLevelValue.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        _confidenceLevelSlider.ValueChanged += (_, args) =>
            _confidenceLevelValue.Text = $"{(int)Math.Round(args.NewValue, MidpointRounding.AwayFromZero)}%";
        _confidenceIntervalCheckBox.Checked += (_, _) => _confidenceLevelSlider.IsEnabled = true;
        _confidenceIntervalCheckBox.Unchecked += (_, _) => _confidenceLevelSlider.IsEnabled = false;
        _seasonalityBox.Items.Add(new ComboBoxItem { Content = UiText.Get("ForecastSheet_SeasonalityAutomatic") });
        _seasonalityBox.Items.Add(new ComboBoxItem { Content = UiText.Get("ForecastSheet_SeasonalityNone") });
        _seasonalityBox.Items.Add(new ComboBoxItem { Content = UiText.Get("ForecastSheet_SeasonalityManual") });
        _seasonalityBox.SelectedIndex = 0;
        AutomationProperties.SetName(_seasonalityBox, UiText.Get("ForecastSheet_SeasonalityLabel"));
        AutomationProperties.SetAutomationId(_seasonalityBox, "ForecastSeasonalityModeBox");
        AutomationProperties.SetHelpText(_seasonalityBox, UiText.Get("ForecastSheet_SeasonalityHelpText"));
        _manualSeasonalityBox.Text = "12";
        _manualSeasonalityBox.IsEnabled = false;
        AutomationProperties.SetName(_manualSeasonalityBox, UiText.Get("ForecastSheet_SeasonalityManual"));
        AutomationProperties.SetAutomationId(_manualSeasonalityBox, "ForecastManualSeasonalityBox");
        AutomationProperties.SetHelpText(_manualSeasonalityBox, UiText.Get("ForecastSheet_SeasonalityManualHelpText"));
        _seasonalityBox.SelectionChanged += (_, _) => _manualSeasonalityBox.IsEnabled = _seasonalityBox.SelectedIndex == 2;
        _forecastStatisticsCheckBox.Content = UiText.Get("ForecastSheet_IncludeStatisticsLabel");
        AutomationProperties.SetName(_forecastStatisticsCheckBox, UiText.Get("ForecastSheet_IncludeStatisticsLabel"));
        AutomationProperties.SetAutomationId(_forecastStatisticsCheckBox, "ForecastIncludeStatisticsCheckBox");
        AutomationProperties.SetHelpText(_forecastStatisticsCheckBox, UiText.Get("ForecastSheet_IncludeStatisticsHelpText"));
        AddOption(_missingPointsBox, "ForecastSheet_FillMissing_Interpolate", "ForecastSheet_FillMissing_Zero", 1, 0);
        AutomationProperties.SetName(_missingPointsBox, UiText.Get("ForecastSheet_FillMissingLabel"));
        AutomationProperties.SetAutomationId(_missingPointsBox, "ForecastFillMissingPointsBox");
        AutomationProperties.SetHelpText(_missingPointsBox, UiText.Get("ForecastSheet_FillMissingHelpText"));
        AddOption(
            _duplicateAggregationBox,
            ("ForecastSheet_Aggregation_Average", 0),
            ("ForecastSheet_Aggregation_Sum", 7),
            ("ForecastSheet_Aggregation_Count", 2),
            ("ForecastSheet_Aggregation_CountA", 3),
            ("ForecastSheet_Aggregation_Min", 6),
            ("ForecastSheet_Aggregation_Max", 4),
            ("ForecastSheet_Aggregation_Median", 5));
        AutomationProperties.SetName(_duplicateAggregationBox, UiText.Get("ForecastSheet_AggregationLabel"));
        AutomationProperties.SetAutomationId(_duplicateAggregationBox, "ForecastDuplicateAggregationBox");
        AutomationProperties.SetHelpText(_duplicateAggregationBox, UiText.Get("ForecastSheet_AggregationHelpText"));

        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(new Label
        {
            Content = UiText.Get("ForecastSheet_PeriodsLabel"),
            Target = _periodsBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _periodsBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_periodsBox);
        content.Children.Add(new Label
        {
            Content = UiText.Get("ForecastSheet_ForecastStartLabel"),
            Target = _forecastStartBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _forecastStartBox.Margin = new Thickness(0, 0, 0, 12);
        AutomationProperties.SetName(_forecastStartBox, UiText.Get("ForecastSheet_ForecastStartLabel"));
        AutomationProperties.SetAutomationId(_forecastStartBox, "ForecastStartBox");
        AutomationProperties.SetHelpText(_forecastStartBox, UiText.Get("ForecastSheet_ForecastStartHelpText"));
        content.Children.Add(_forecastStartBox);
        content.Children.Add(new Label
        {
            Content = UiText.Get("ChartTypePicker_ChooseChartTypeHeading"),
            Target = _chartTypeBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _chartTypeBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_chartTypeBox);
        _confidenceIntervalCheckBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_confidenceIntervalCheckBox);
        content.Children.Add(new Label
        {
            Content = UiText.Get("ForecastSheet_ConfidenceLevelLabel"),
            Target = _confidenceLevelSlider,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        content.Children.Add(_confidenceLevelSlider);
        content.Children.Add(_confidenceLevelValue);
        content.Children.Add(new Label
        {
            Content = UiText.Get("ForecastSheet_SeasonalityLabel"),
            Target = _seasonalityBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _seasonalityBox.Margin = new Thickness(0, 0, 0, 8);
        content.Children.Add(_seasonalityBox);
        content.Children.Add(new Label
        {
            Content = UiText.Get("ForecastSheet_SeasonalityPeriodLabel"),
            Target = _manualSeasonalityBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _manualSeasonalityBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_manualSeasonalityBox);
        _forecastStatisticsCheckBox.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(_forecastStatisticsCheckBox);
        AddLabeledControl(content, "ForecastSheet_FillMissingLabel", _missingPointsBox);
        AddLabeledControl(content, "ForecastSheet_AggregationLabel", _duplicateAggregationBox);
        content.Children.Add(DialogButtonRowFactory.Create(
            Accept,
            72,
            acceptContent: UiText.Get("ForecastSheet_CreateButton")));
        Content = content;
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    private void FocusInitialKeyboardTarget()
    {
        FocusInvalidPeriodsInput();
    }

    private void FocusInvalidPeriodsInput()
    {
        DialogFocus.FocusAndSelect(_periodsBox);
    }

    public static bool TryCreateResult(
        string input,
        out ForecastSheetDialogResult result,
        out string? error,
        ChartType chartType = ChartType.Line,
        bool includeConfidenceInterval = true,
        int confidenceLevelPercent = 95,
        int seasonalityOption = 1,
        bool includeForecastStatistics = false,
        int dataCompletionOption = 1,
        int aggregationOption = 0,
        string? forecastStartText = null)
    {
        chartType = NormalizeChartType(chartType);
        result = new ForecastSheetDialogResult(3, chartType);
        error = null;
        if (confidenceLevelPercent is < 1 or > 99)
        {
            error = UiText.Get("ForecastSheet_InvalidConfidenceLevelMessage");
            return false;
        }
        if (seasonalityOption is < 0 or > 8760)
        {
            error = UiText.Get("ForecastSheet_InvalidSeasonalityMessage");
            return false;
        }
        if (dataCompletionOption is not (0 or 1))
        {
            error = UiText.Get("ForecastSheet_InvalidDataCompletionMessage");
            return false;
        }
        if (aggregationOption is < 0 or > 7)
        {
            error = UiText.Get("ForecastSheet_InvalidAggregationMessage");
            return false;
        }
        if (!ForecastSheetPlanner.TryParseForecastPeriods(input, out var periods))
        {
            error = UiText.Get("ForecastSheet_InvalidPeriodsMessage");
            return false;
        }

        result = new ForecastSheetDialogResult(
            periods,
            chartType,
            includeConfidenceInterval,
            confidenceLevelPercent / 100d,
            seasonalityOption,
            includeForecastStatistics,
            dataCompletionOption,
            aggregationOption,
            forecastStartText?.Trim() ?? "");
        return true;
    }

    private void Accept()
    {
        var chartType = _chartTypeBox.SelectedIndex == 1 ? ChartType.Column : ChartType.Line;
        int seasonalityOption;
        if (_seasonalityBox.SelectedIndex == 1)
            seasonalityOption = 0;
        else if (_seasonalityBox.SelectedIndex == 2)
        {
            if (!ForecastSheetPlanner.TryParseSeasonalityPeriod(_manualSeasonalityBox.Text, out seasonalityOption))
            {
                DialogFocus.ShowWarningAndFocus(
                    this,
                    UiText.Get("ForecastSheet_InvalidSeasonalityMessage"),
                    Title,
                    _manualSeasonalityBox);
                return;
            }
        }
        else
            seasonalityOption = 1;

        if (!TryCreateResult(
                _periodsBox.Text,
                out var result,
                out var error,
                chartType,
                _confidenceIntervalCheckBox.IsChecked == true,
                (int)Math.Round(_confidenceLevelSlider.Value, MidpointRounding.AwayFromZero),
                seasonalityOption,
                _forecastStatisticsCheckBox.IsChecked == true,
                GetSelectedOption(_missingPointsBox, 1),
                GetSelectedOption(_duplicateAggregationBox, 0),
                _forecastStartBox.Text))
        {
            DialogFocus.ShowWarningAndFocus(this, error ?? UiText.Get("ForecastSheet_InvalidPeriodsMessage"), Title, _periodsBox);
            return;
        }

        Result = result;
        DialogResult = true;
    }

    private static ChartType NormalizeChartType(ChartType chartType) =>
        chartType is ChartType.Line or ChartType.Column ? chartType : ChartType.Line;

    private static void AddLabeledControl(Panel panel, string labelKey, Control control)
    {
        panel.Children.Add(new Label
        {
            Content = UiText.Get(labelKey),
            Target = control,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        control.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(control);
    }

    private static void AddOption(ComboBox comboBox, string firstKey, string secondKey, int firstValue, int secondValue)
    {
        comboBox.Items.Add(new ComboBoxItem { Content = UiText.Get(firstKey), Tag = firstValue });
        comboBox.Items.Add(new ComboBoxItem { Content = UiText.Get(secondKey), Tag = secondValue });
        comboBox.SelectedIndex = 0;
    }

    private static void AddOption(ComboBox comboBox, params (string Key, int Value)[] options)
    {
        foreach (var (key, value) in options)
            comboBox.Items.Add(new ComboBoxItem { Content = UiText.Get(key), Tag = value });
        comboBox.SelectedIndex = 0;
    }

    private static int GetSelectedOption(ComboBox comboBox, int fallback) =>
        (comboBox.SelectedItem as ComboBoxItem)?.Tag is int option ? option : fallback;
}
