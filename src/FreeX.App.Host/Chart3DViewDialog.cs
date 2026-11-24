using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed class Chart3DViewDialog : Window
{
    private readonly TextBox _rotationX = new();
    private readonly TextBox _rotationY = new();
    private readonly TextBox _height = new();
    private readonly TextBox _depth = new();
    private readonly TextBox _perspective = new();
    private readonly CheckBox _rightAngleAxes = new() { Content = UiText.Get("Chart3DView_RightAngleAxes") };

    public Chart3DViewInput Result { get; private set; }

    public Chart3DViewDialog(ChartModel chart)
    {
        Result = Chart3DViewPlanner.Read(chart);
        Title = UiText.Get(Chart3DViewPlanner.TitleResourceKey);
        Width = 390;
        Height = 390;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Content = CreateContent();
        Load(Result);
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    private UIElement CreateContent()
    {
        var root = ChartDialogHelpers.DialogStack();
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = UiText.Get("Chart3DView_HelpText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });
        ChartDialogHelpers.AddNumericText(stack, UiText.Get("Chart3DView_RotationX"), _rotationX, UiText.Get("Chart3DView_RotationXHelpText"));
        ChartDialogHelpers.AddNumericText(stack, UiText.Get("Chart3DView_RotationY"), _rotationY, UiText.Get("Chart3DView_RotationYHelpText"));
        ChartDialogHelpers.AddNumericText(stack, UiText.Get("Chart3DView_Height"), _height, UiText.Get("Chart3DView_HeightHelpText"));
        ChartDialogHelpers.AddNumericText(stack, UiText.Get("Chart3DView_Depth"), _depth, UiText.Get("Chart3DView_DepthHelpText"));
        ChartDialogHelpers.AddCheck(stack, _rightAngleAxes);
        ChartDialogHelpers.AddNumericText(stack, UiText.Get("Chart3DView_Perspective"), _perspective, UiText.Get("Chart3DView_PerspectiveHelpText"));
        root.Children.Add(stack);
        root.Children.Add(InsertChartDialog.CreateButtonRow(Accept));
        return root;
    }

    private void Load(Chart3DViewInput input)
    {
        _rotationX.Text = input.RotationX.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _rotationY.Text = input.RotationY.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _height.Text = input.HeightPercent.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _depth.Text = input.DepthPercent.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _rightAngleAxes.IsChecked = input.RightAngleAxes;
        _perspective.Text = input.Perspective.ToString(System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetAutomationId(_rotationX, "Chart3DViewRotationXBox");
        AutomationProperties.SetAutomationId(_rotationY, "Chart3DViewRotationYBox");
        AutomationProperties.SetAutomationId(_height, "Chart3DViewHeightBox");
        AutomationProperties.SetAutomationId(_depth, "Chart3DViewDepthBox");
        AutomationProperties.SetAutomationId(_rightAngleAxes, "Chart3DViewRightAngleAxesCheckBox");
        AutomationProperties.SetAutomationId(_perspective, "Chart3DViewPerspectiveBox");
    }

    private void FocusInitialKeyboardTarget()
    {
        _rotationX.Focus();
        _rotationX.SelectAll();
        Keyboard.Focus(_rotationX);
    }

    private void Accept()
    {
        if (!Chart3DViewPlanner.TryParse(
                _rotationX.Text,
                _rotationY.Text,
                _height.Text,
                _depth.Text,
                _rightAngleAxes.IsChecked == true,
                _perspective.Text,
                out var input,
                out var errorKey))
        {
            var control = errorKey switch
            {
                "Chart3DView_InvalidRotationY" => _rotationY,
                "Chart3DView_InvalidHeight" => _height,
                "Chart3DView_InvalidDepth" => _depth,
                "Chart3DView_InvalidPerspective" => _perspective,
                _ => _rotationX,
            };
            DialogFocus.ShowWarningAndFocus(this, UiText.Get(errorKey!), Title, control);
            return;
        }

        Result = input;
        DialogResult = true;
    }
}
