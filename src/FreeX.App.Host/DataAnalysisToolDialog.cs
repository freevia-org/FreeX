using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Host;

/// <summary>
/// One Analysis ToolPak tool's dialog, built from <see cref="DataAnalysisDialogSchema"/>: the
/// Input group, the tool's options and the Output options, with OK/Cancel stacked on the right
/// as in Excel. Validation and the run itself happen in <see cref="DataAnalysisPlanner"/>, through
/// the <c>accept</c> callback, so the dialog stays open on bad input.
/// </summary>
public sealed class DataAnalysisToolDialog : Window
{
    private readonly AnalysisToolKind _tool;
    private readonly Func<DataAnalysisRequest, string?> _accept;
    private readonly Action<DataAnalysisToolDialog, TextBox>? _requestRangeSelection;
    private readonly Dictionary<string, TextBox> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckBox> _checks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RadioButton> _options = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Group, string Choice, RadioButton Button)> _choiceButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrameworkElement> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Label> _parameterLabels = new(StringComparer.Ordinal);
    private ComboBox? _distribution;

    public DataAnalysisToolDialog(
        AnalysisToolKind tool,
        DataAnalysisDialogValues? previous,
        Func<DataAnalysisRequest, string?> accept,
        Action<DataAnalysisToolDialog, TextBox>? requestRangeSelection = null)
    {
        _tool = tool;
        _accept = accept;
        _requestRangeSelection = requestRangeSelection;
        Title = UiText.Get(DataAnalysisToolCatalog.Get(tool).ResourceKey);
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetAutomationId(this, "DataAnalysisToolDialog");

        var grid = new Grid { MinWidth = 380 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 170 });
        foreach (var control in DataAnalysisDialogSchema.Build(tool))
            AddRow(grid, control);

        var buttons = DialogButtonRowFactory.Create(Accept, buttonWidth: 76);
        buttons.Orientation = Orientation.Vertical;
        buttons.VerticalAlignment = VerticalAlignment.Top;
        foreach (var child in buttons.Children.OfType<Button>())
            child.Margin = new Thickness(0, 0, 0, 8);
        buttons.Margin = new Thickness(16, 0, 0, 0);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Right);
        root.Children.Add(buttons);
        root.Children.Add(grid);
        Content = root;

        if (previous is not null)
            Restore(previous);
        UpdateDistributionRows();
        Loaded += (_, _) =>
        {
            var first = _texts.GetValueOrDefault(DataAnalysisDialogSchema.InputRange)
                ?? _texts.GetValueOrDefault(DataAnalysisDialogSchema.NumberOfVariables);
            if (first is not null)
                DialogFocus.FocusAndSelect(first);
        };
    }

    /// <summary>What the controls hold now, to restore next time the same tool opens (Excel remembers).</summary>
    public DataAnalysisDialogValues Values
    {
        get
        {
            var values = new DataAnalysisDialogValues();
            foreach (var (id, box) in _texts)
                values.Texts[id] = box.Text;
            foreach (var (id, box) in _checks)
                values.Checks[id] = box.IsChecked == true;
            foreach (var (id, button) in _options)
            {
                if (button.IsChecked == true && button.Tag is string group)
                    values.Choices[group] = id;
            }

            foreach (var (group, choice, button) in _choiceButtons.Values)
            {
                if (button.IsChecked == true)
                    values.Choices[group] = choice;
            }

            if (_distribution?.SelectedItem is ComboBoxItem { Tag: string distribution })
                values.Choices[DataAnalysisDialogSchema.Distribution] = distribution;
            return values;
        }
    }

    public void ApplyRangeSelection(TextBox target, string reference)
    {
        target.Text = reference;
        DialogFocus.FocusAndSelect(target);
    }

    private void Accept()
    {
        var error = _accept(DataAnalysisDialogSchema.ToRequest(_tool, Values));
        if (error is null)
        {
            DialogResult = true;
            return;
        }

        // Empty: the user declined a follow-up prompt (overwrite); stay open without a warning.
        if (error.Length == 0)
            return;

        var focus = DataAnalysisDialogSchema.FocusTargetFor(error);
        if (focus is not null && _texts.TryGetValue(focus, out var box))
            DialogFocus.ShowWarningAndFocus(this, error, Title, box);
        else
            DialogMessageHelper.ShowWarning(this, error, Title);
    }

    private void AddRow(Grid grid, DataAnalysisControl control)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = row == 0 ? 0 : 6;
        var label = control.LabelKey.Length == 0 ? string.Empty : UiText.Get(control.LabelKey);

        switch (control.Kind)
        {
            case DataAnalysisControlKind.Heading:
            {
                var heading = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, row == 0 ? 0 : 12, 0, 0) };
                Place(grid, heading, row, 0, span: 2);
                _rows[control.Id] = heading;
                break;
            }

            case DataAnalysisControlKind.Range:
            case DataAnalysisControlKind.Text:
            {
                var box = NewTextBox(control);
                var caption = new Label { Content = label, Target = box, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, top, 8, 0) };
                if (control.Id.StartsWith(DataAnalysisDialogSchema.Parameter, StringComparison.Ordinal))
                    _parameterLabels[control.Id] = caption;
                Place(grid, caption, row, 0);
                var editor = control.Kind == DataAnalysisControlKind.Range ? RangeEditor(box, label) : (FrameworkElement)box;
                editor.Margin = new Thickness(0, top, 0, 0);
                Place(grid, editor, row, 1);
                _rows[control.Id] = new RowPair(caption, editor);
                break;
            }

            case DataAnalysisControlKind.Check:
            {
                var check = new CheckBox { Content = label, IsChecked = control.DefaultChecked, Margin = new Thickness(12, top, 0, 0) };
                AutomationProperties.SetAutomationId(check, "DataAnalysis" + control.Id + "Check");
                _checks[control.Id] = check;
                Place(grid, check, row, 0, span: 2);
                break;
            }

            case DataAnalysisControlKind.CheckWithText:
            {
                var check = new CheckBox { Content = label, IsChecked = control.DefaultChecked, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, top, 8, 0) };
                AutomationProperties.SetAutomationId(check, "DataAnalysis" + control.Id + "Check");
                _checks[control.Id] = check;
                var box = NewTextBox(control);
                box.Width = 60;
                box.HorizontalAlignment = HorizontalAlignment.Left;
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, top, 0, 0) };
                panel.Children.Add(box);
                if (control.Suffix is { } suffix)
                    panel.Children.Add(new TextBlock { Text = suffix, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
                Place(grid, check, row, 0);
                Place(grid, panel, row, 1);
                break;
            }

            case DataAnalysisControlKind.Choice:
            {
                var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, top, 8, 0) };
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, top, 0, 0) };
                foreach (var choice in control.Choices ?? [])
                {
                    var button = new RadioButton
                    {
                        Content = UiText.Get(choice.LabelKey),
                        GroupName = "DataAnalysis" + control.Id,
                        IsChecked = choice.Id == control.DefaultText,
                        Margin = new Thickness(0, 0, 16, 0),
                    };
                    AutomationProperties.SetAutomationId(button, "DataAnalysis" + control.Id + choice.Id);
                    _choiceButtons[control.Id + "." + choice.Id] = (control.Id, choice.Id, button);
                    panel.Children.Add(button);
                }

                Place(grid, caption, row, 0);
                Place(grid, panel, row, 1);
                break;
            }

            case DataAnalysisControlKind.Option:
            {
                var option = new RadioButton
                {
                    Content = label,
                    GroupName = "DataAnalysis" + control.OptionGroup,
                    IsChecked = control.DefaultChecked,
                    Tag = control.OptionGroup,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, top, 8, 0),
                };
                AutomationProperties.SetAutomationId(option, "DataAnalysis" + control.Id + "Option");
                _options[control.Id] = option;
                Place(grid, option, row, 0);
                break;
            }

            case DataAnalysisControlKind.OptionWithText:
            {
                var option = new RadioButton
                {
                    Content = label,
                    GroupName = "DataAnalysis" + control.OptionGroup,
                    IsChecked = control.DefaultChecked,
                    Tag = control.OptionGroup,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, top, 8, 0),
                };
                AutomationProperties.SetAutomationId(option, "DataAnalysis" + control.Id + "Option");
                _options[control.Id] = option;
                var box = NewTextBox(control);
                box.GotKeyboardFocus += (_, _) => option.IsChecked = true;
                var editor = control.Id == DataAnalysisDialogSchema.OutputRange ? RangeEditor(box, label) : (FrameworkElement)box;
                editor.Margin = new Thickness(0, top, 0, 0);
                Place(grid, option, row, 0);
                Place(grid, editor, row, 1);
                break;
            }

            case DataAnalysisControlKind.DropDown:
            {
                var combo = new ComboBox { Margin = new Thickness(0, top, 0, 0) };
                foreach (var choice in control.Choices ?? [])
                    combo.Items.Add(new ComboBoxItem { Content = UiText.Get(choice.LabelKey), Tag = choice.Id });
                combo.SelectedIndex = 0;
                combo.SelectionChanged += (_, _) => UpdateDistributionRows(resetDefaults: true);
                AutomationProperties.SetAutomationId(combo, "DataAnalysis" + control.Id + "Combo");
                AutomationProperties.SetName(combo, UiText.CreateAutomationName(label));
                _distribution = combo;
                var caption = new Label { Content = label, Target = combo, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, top, 8, 0) };
                Place(grid, caption, row, 0);
                Place(grid, combo, row, 1);
                break;
            }
        }
    }

    private TextBox NewTextBox(DataAnalysisControl control)
    {
        var box = new TextBox { Text = control.DefaultText ?? string.Empty, MinWidth = 60 };
        AutomationProperties.SetAutomationId(box, "DataAnalysis" + control.Id + "Box");
        if (control.LabelKey.Length > 0)
            AutomationProperties.SetName(box, UiText.CreateAutomationName(UiText.Get(control.LabelKey)));
        _texts[control.Id] = box;
        return box;
    }

    private FrameworkElement RangeEditor(TextBox box, string label) =>
        DialogReferencePicker.CreateEditor(
            box,
            UiText.Format("DataAnalysis_RangePickerAutomationNameFormat", UiText.CreateAutomationName(label).TrimEnd(':')),
            new Thickness(6, 0, 0, 0),
            Dock.Right,
            request => _requestRangeSelection?.Invoke(this, request.Target));

    private void UpdateDistributionRows(bool resetDefaults = false)
    {
        if (_distribution?.SelectedItem is not ComboBoxItem { Tag: string id }
            || !Enum.TryParse<RandomDistribution>(id, out var distribution))
            return;

        var parameters = DataAnalysisDialogSchema.DistributionParameters(distribution);
        for (var i = 0; i < DataAnalysisDialogSchema.MaxDistributionParameters; i++)
        {
            var key = DataAnalysisDialogSchema.Parameter + i;
            if (!_rows.TryGetValue(key, out var row))
                continue;
            var visible = i < parameters.Count;
            SetRowVisible(row, visible);
            if (visible)
            {
                _parameterLabels[key].Content = UiText.Get(parameters[i].LabelKey);
                AutomationProperties.SetName(_texts[key], UiText.CreateAutomationName(UiText.Get(parameters[i].LabelKey)));
                if (resetDefaults || string.IsNullOrEmpty(_texts[key].Text))
                    _texts[key].Text = parameters[i].Default;
            }
        }

        if (_rows.TryGetValue(DataAnalysisDialogSchema.SecondRange, out var discreteRow))
            SetRowVisible(discreteRow, distribution == RandomDistribution.Discrete);
    }

    private static void SetRowVisible(FrameworkElement row, bool visible)
    {
        if (row is RowPair pair)
        {
            pair.Caption.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            pair.Editor.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            row.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void Restore(DataAnalysisDialogValues values)
    {
        // Distribution first: switching it rewrites the parameter rows, which the texts then refill.
        foreach (var (group, choice) in values.Choices)
        {
            if (group == DataAnalysisDialogSchema.Distribution && _distribution is not null)
            {
                foreach (var item in _distribution.Items.OfType<ComboBoxItem>())
                {
                    if (item.Tag as string == choice)
                        _distribution.SelectedItem = item;
                }
            }
            else if (_options.TryGetValue(choice, out var option))
            {
                option.IsChecked = true;
            }
            else if (_choiceButtons.TryGetValue(group + "." + choice, out var entry))
            {
                entry.Button.IsChecked = true;
            }
        }

        foreach (var (id, text) in values.Texts)
        {
            if (_texts.TryGetValue(id, out var box))
                box.Text = text ?? string.Empty;
        }

        foreach (var (id, isChecked) in values.Checks)
        {
            if (_checks.TryGetValue(id, out var check))
                check.IsChecked = isChecked;
        }
    }

    private static void Place(Grid grid, UIElement element, int row, int column, int span = 1)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, span);
        grid.Children.Add(element);
    }

    /// <summary>Caption and editor of one row, shown or hidden together.</summary>
    private sealed class RowPair(FrameworkElement caption, FrameworkElement editor) : FrameworkElement
    {
        public FrameworkElement Caption { get; } = caption;

        public FrameworkElement Editor { get; } = editor;
    }
}
