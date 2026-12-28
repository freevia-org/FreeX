using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using static FreeX.App.Host.ChartDialogHelpers;

namespace FreeX.App.Host;

public sealed class ChartErrorBarsDialog : Window
{
    private readonly CheckBox _showBox = new() { Content = LabelText(ChartErrorBarsDialogFieldId.ShowErrorBars) };
    private readonly CheckBox _endCapsBox = new() { Content = LabelText(ChartErrorBarsDialogFieldId.EndCaps) };
    private readonly ComboBox _kindBox = new();
    private readonly ComboBox _directionBox = new();
    private readonly TextBox _valueBox = new();
    private readonly ComboBox _axisBox = new();
    private readonly bool _hasAxisChoice;
    private readonly ChartModel _chart;
    private readonly int? _seriesIndex;
    private ChartErrorBarAxisDirection _axis = ChartErrorBarAxisDirection.Y;
    private readonly Dictionary<ChartErrorBarAxisDirection, Draft> _drafts = [];
    private bool _loadingAxis;

    private sealed record Draft(bool Show, ChartErrorBarKind? Kind, ChartErrorBarDirection? Direction, string Value, bool Caps);

    public ChartErrorBarsInput Result { get; private set; }
    public IReadOnlyDictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput> AxisResults { get; private set; } =
        new Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>();
    public bool HasAxisChoice => _hasAxisChoice;

    /// <param name="seriesIndex">The series whose error bars the dialog edits (Excel error bars are per series); null edits the chart-wide error bars.</param>
    public ChartErrorBarsDialog(ChartModel chart, int? seriesIndex = null)
    {
        _chart = chart;
        _seriesIndex = seriesIndex;
        _hasAxisChoice = chart.Type is ChartType.Scatter or ChartType.Bubble;
        Result = _hasAxisChoice ? ChartErrorBarsPlanner.ReadAxis(chart, seriesIndex, _axis) : FromChart(chart, seriesIndex);
        Title = UiText.Get("ChartErrorBars_Title");
        Width = 360;
        Height = _hasAxisChoice ? 360 : 290;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ApplyAutomationIds();
        Content = CreateContent();
        Load(Result);
        if (_hasAxisChoice)
        {
            _axisBox.SelectedItem = _axis;
            _axisBox.SelectionChanged += (_, _) => SelectAxis();
        }
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    public static ChartErrorBarsInput FromChart(ChartModel chart, int? seriesIndex = null) => ChartErrorBarsPlanner.Read(chart, seriesIndex);

    public static ChartErrorBarsInput CreateResult(
        bool showErrorBars,
        ChartErrorBarKind kind,
        ChartErrorBarDirection direction,
        double value,
        bool endCaps,
        ChartErrorBarRanges? ranges = null)
    {
        return ChartErrorBarsPlanner.Normalize(new ChartErrorBarsInput(
            showErrorBars,
            kind,
            direction,
            value,
            endCaps) { Ranges = ranges });
    }

    private StackPanel CreateContent()
    {
        var root = ChartDialogHelpers.DialogStack();
        var section = ChartErrorBarsPlanner.GetErrorAmountSection();
        var stack = new StackPanel();
        ChartDialogHelpers.AddCheck(stack, _showBox);
        if (_hasAxisChoice)
        {
            ChartDialogHelpers.AddCombo(stack, UiText.Get("ChartErrorBars_AxisLabel"), _axisBox,
                new[] { ChartErrorBarAxisDirection.Y, ChartErrorBarAxisDirection.X });
            AutomationProperties.SetAutomationId(_axisBox, "ChartErrorBarsAxisCombo");
        }
        ChartDialogHelpers.AddCombo(stack, LabelText(ChartErrorBarsDialogFieldId.Kind), _kindBox, ChartErrorBarsPlanner.GetKindChoices().Select(choice => choice.Kind));
        ChartDialogHelpers.AddCombo(stack, LabelText(ChartErrorBarsDialogFieldId.Direction), _directionBox, ChartErrorBarsPlanner.GetDirectionChoices().Select(choice => choice.Direction));
        ChartDialogHelpers.AddNumericText(stack, LabelText(ChartErrorBarsDialogFieldId.Value), _valueBox, HelpText(ChartErrorBarsDialogFieldId.Value));
        AutomationProperties.SetName(_valueBox, AutomationNameText(ChartErrorBarsDialogFieldId.Value));
        ChartDialogHelpers.AddCheck(stack, _endCapsBox);
        root.Children.Add(CreateGroupBox(UiText.Get(section.HeaderResourceKey), stack));
        root.Children.Add(InsertChartDialog.CreateButtonRow(Accept));
        return root;
    }

    private void Load(ChartErrorBarsInput result)
    {
        _showBox.IsChecked = result.ShowErrorBars;
        _kindBox.SelectedItem = result.Kind;
        _directionBox.SelectedItem = result.Direction;
        _valueBox.Text = result.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _endCapsBox.IsChecked = result.EndCaps;
    }

    private void FocusInitialKeyboardTarget()
    {
        _showBox.Focus();
        Keyboard.Focus(_showBox);
    }

    private void Accept()
    {
        if (_hasAxisChoice)
        {
            _drafts[_axis] = CaptureDraft();
            var results = new Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>();
            foreach (var (axis, draft) in _drafts)
            {
                if (!TryReadDraft(draft, axis, out var axisInput, out var axisIssue))
                {
                    _axisBox.SelectedItem = axis;
                    ShowPlannerParseWarning(axisIssue);
                    return;
                }
                if (axisInput != ChartErrorBarsPlanner.ReadAxis(_chart, _seriesIndex, axis))
                    results[axis] = axisInput;
            }
            AxisResults = results;
            if (results.TryGetValue(_axis, out var current))
                Result = current;
            DialogResult = true;
            return;
        }

        if (!ChartErrorBarsPlanner.TryParseDialogInput(
                _showBox.IsChecked == true,
                SelectedKind(),
                SelectedDirection(),
                _valueBox.Text,
                _endCapsBox.IsChecked == true,
                out var input,
                out var issue))
        {
            ShowPlannerParseWarning(issue);
            return;
        }

        Result = CreateResult(
            input.ShowErrorBars,
            input.Kind,
            input.Direction,
            input.Value,
            input.EndCaps,
            Result.Ranges);
        DialogResult = true;
    }

    private Draft CaptureDraft() => new(_showBox.IsChecked == true, SelectedKind(), SelectedDirection(),
        _valueBox.Text, _endCapsBox.IsChecked == true);

    private void SelectAxis()
    {
        if (_loadingAxis || _axisBox.SelectedItem is not ChartErrorBarAxisDirection next || next == _axis)
            return;
        _drafts[_axis] = CaptureDraft();
        _axis = next;
        _loadingAxis = true;
        try
        {
            if (_drafts.TryGetValue(next, out var draft))
            {
                _showBox.IsChecked = draft.Show;
                _kindBox.SelectedItem = draft.Kind;
                _directionBox.SelectedItem = draft.Direction;
                _valueBox.Text = draft.Value;
                _endCapsBox.IsChecked = draft.Caps;
            }
            else
                Load(ChartErrorBarsPlanner.ReadAxis(_chart, _seriesIndex, next));
        }
        finally { _loadingAxis = false; }
    }

    private bool TryReadDraft(Draft draft, ChartErrorBarAxisDirection axis, out ChartErrorBarsInput input,
        out ChartErrorBarsParseIssue issue)
    {
        if (!ChartErrorBarsPlanner.TryParseDialogInput(draft.Show, draft.Kind, draft.Direction, draft.Value,
                draft.Caps, out input, out issue))
            return false;
        input = input with { Ranges = ChartErrorBarsPlanner.ReadAxis(_chart, _seriesIndex, axis).Ranges };
        return true;
    }

    private ChartErrorBarKind? SelectedKind() =>
        _kindBox.SelectedItem is ChartErrorBarKind value ? value : null;

    private ChartErrorBarDirection? SelectedDirection() =>
        _directionBox.SelectedItem is ChartErrorBarDirection value ? value : null;

    private void ShowPlannerParseWarning(ChartErrorBarsParseIssue issue)
    {
        var presentation = ChartValidationPresentationPlanner.Describe(issue);
        ShowInvalidInputWarning(presentation.Message.Resolve(UiText.Get, UiText.Format), _valueBox);
    }

    private bool ShowInvalidInputWarning(string message, TextBox target)
    {
        DialogFocus.ShowWarningAndFocus(this, message, Title, target);
        return true;
    }

    private void ApplyAutomationIds()
    {
        AutomationProperties.SetAutomationId(_showBox, Field(ChartErrorBarsDialogFieldId.ShowErrorBars).AutomationId);
        AutomationProperties.SetAutomationId(_kindBox, Field(ChartErrorBarsDialogFieldId.Kind).AutomationId);
        AutomationProperties.SetAutomationId(_directionBox, Field(ChartErrorBarsDialogFieldId.Direction).AutomationId);
        AutomationProperties.SetAutomationId(_valueBox, Field(ChartErrorBarsDialogFieldId.Value).AutomationId);
        AutomationProperties.SetAutomationId(_endCapsBox, Field(ChartErrorBarsDialogFieldId.EndCaps).AutomationId);
    }

    private static string LabelText(ChartErrorBarsDialogFieldId id) =>
        UiText.Get(Field(id).LabelResourceKey);

    private static string HelpText(ChartErrorBarsDialogFieldId id) =>
        UiText.Get(Field(id).HelpResourceKey ?? throw new InvalidOperationException($"Field {id} has no help resource key."));

    private static string AutomationNameText(ChartErrorBarsDialogFieldId id) =>
        UiText.Get(Field(id).AutomationNameResourceKey ?? Field(id).LabelResourceKey);

    private static ChartErrorBarsDialogFieldDescriptor Field(ChartErrorBarsDialogFieldId id) =>
        ChartErrorBarsPlanner.GetDialogField(id);
}
