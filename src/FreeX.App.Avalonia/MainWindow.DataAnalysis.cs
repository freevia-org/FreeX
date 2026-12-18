using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.App.Services;
using FreeX.App.Presentation.Dialogs;
using FreeX.Core.Calc.AnalysisToolPak;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Data &gt; Analysis &gt; Data Analysis: Excel's Analysis ToolPak. The picker lists the tools; each tool's
/// dialog is rendered from <see cref="DataAnalysisDialogSchema"/> (the same rows the WPF host renders)
/// and runs through <see cref="DataAnalysisPlanner"/> and <c>WorkbookSession.ExecuteDataAnalysisPlan</c>.
/// </summary>
public sealed partial class MainWindow
{
    internal const string DataAnalysisToolDialogAutomationId = "DataAnalysisToolDialog";

    // Excel remembers each tool's last settings for the session.
    private readonly Dictionary<AnalysisToolKind, DataAnalysisDialogValues> _dataAnalysisValues = [];
    private AnalysisToolKind? _lastDataAnalysisTool;

    /// <summary>"New Workbook" output: the result opens in its own new workbook window.</summary>
    private void OpenDataAnalysisWorkbook(DataAnalysisPlan plan, string toolName)
    {
        var (viewportHeight, viewportWidth) = GetCurrentSheetViewportSize();
        var workbook = WorkbookFactory.CreateFromAppOptions(
            _optionsRuntimeSession.LiveOptions,
            NewWorkbookNames.Next(),
            ResolveDefaultPaperSize());
        var session = DataAnalysisWorkbookBuilder.CreateSession(plan, _sessionFactory, workbook, viewportHeight, viewportWidth);
        if (session is null)
        {
            ShowEditIssue(toolName);
            return;
        }

        // Like Excel's, the new workbook holds unsaved results: closing it asks to save.
        session.MarkDirtyFromHost();
        var window = App.OpenNewDocumentWindow();
        window.ReplaceSession(session);
        window.RefreshViewportSizeForZoom();
        window.ClearSelectedDrawingObject();
        window._session.DataValidationPromptResolver = window.ResolveDataValidationPrompt;
        window._session.SortAdjacentDataPromptResolver = window.ResolveSortAdjacentDataPrompt;
        window.RefreshShell(UiText.Format("DataAnalysis_StatusFormat", toolName, workbook.Name));
    }

    private async Task ShowDataAnalysisDialogAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var tool = await ShowDataAnalysisPickerAsync();
        if (tool is not { } kind)
            return;

        _lastDataAnalysisTool = kind;
        var plan = await ShowDataAnalysisToolDialogAsync(kind);
        if (plan is null)
            return;

        var toolName = UiText.Get(DataAnalysisToolCatalog.Get(kind).ResourceKey);
        if (plan.CreatesNewWorkbook)
        {
            OpenDataAnalysisWorkbook(plan, toolName);
            return;
        }

        var result = _session.ExecuteDataAnalysisPlan(plan);
        if (!result.Success)
        {
            RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
            ShowEditIssue(result.ErrorMessage ?? toolName);
            return;
        }

        RefreshShell(UiText.Format(
            "DataAnalysis_StatusFormat",
            toolName,
            FormatRangeReference(_session.SelectedRange)));
    }

    private async Task<AnalysisToolKind?> ShowDataAnalysisPickerAsync()
    {
        AnalysisToolKind? selected = null;
        var dialog = new Window
        {
            Title = UiText.Get(DataAnalysisDialogSchema.PickerTitleKey),
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = FormulaBarFontFamily,
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(dialog, "DataAnalysisDialog");

        var list = new ListBox
        {
            Height = 170,
            MinWidth = 250,
            ItemsSource = DataAnalysisToolCatalog.Tools.Select(tool => UiText.Get(tool.ResourceKey)).ToList(),
            SelectedIndex = _lastDataAnalysisTool is { } last
                ? DataAnalysisToolCatalog.Tools.ToList().FindIndex(tool => tool.Kind == last)
                : 0,
        };
        AutomationProperties.SetAutomationId(list, "DataAnalysisToolList");
        AutomationProperties.SetName(list, UiText.Get("DataAnalysis_PickerAutomationName"));

        void Accept()
        {
            if (list.SelectedIndex < 0)
                return;
            selected = DataAnalysisToolCatalog.Tools[list.SelectedIndex].Kind;
            dialog.Close();
        }

        // ListBoxItem consumes Enter as selection before the dialog's default button sees it.
        // Match the WPF picker's default action without changing modified keys or other dialogs.
        list.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None)
                return;
            e.Handled = true;
            Accept();
        }, RoutingStrategies.Tunnel);
        list.DoubleTapped += (_, _) => Accept();
        var (ok, cancel) = CreateDataAnalysisButtons(Accept, dialog.Close);
        dialog.KeyDown += (_, e) => HandleDataAnalysisDialogKey(e, Accept, dialog.Close);
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                DockRight(new StackPanel { Spacing = 8, Margin = new Thickness(12, 20, 0, 0), Children = { ok, cancel } }),
                new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = StripDisplayMnemonic(UiText.Get(DataAnalysisDialogSchema.PickerListLabelKey)) },
                        list,
                    },
                },
            },
        };
        if (dialog.Content is Control contentRoot)
        {
            ConfigureNativeDialogInitialFocusWithResolver(dialog, contentRoot, () =>
            {
                if (list.SelectedIndex < 0)
                    return null;
                list.ScrollIntoView(list.SelectedIndex);
                return list.ContainerFromIndex(list.SelectedIndex) as ListBoxItem;
            });
        }
        await dialog.ShowDialog(this);
        return selected;
    }

    private async Task<DataAnalysisPlan?> ShowDataAnalysisToolDialogAsync(AnalysisToolKind tool)
    {
        DataAnalysisPlan? accepted = null;
        var toolName = UiText.Get(DataAnalysisToolCatalog.Get(tool).ResourceKey);
        var dialog = new Window
        {
            Title = toolName,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            FontFamily = FormulaBarFontFamily,
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(dialog, DataAnalysisToolDialogAutomationId);

        var form = new DataAnalysisAvaloniaForm(tool);
        // The tool dialogs are built per tool from the shared schema, so their pickers are wired
        // directly rather than through the fixed per-dialog registration table.
        foreach (var (target, picker, box) in form.RangePickers)
        {
            var registration = new DialogRangePickerRegistration(
                target,
                DataAnalysisToolDialogAutomationId,
                AutomationProperties.GetAutomationId(picker) ?? string.Empty,
                AutomationProperties.GetAutomationId(box) ?? string.Empty,
                DialogRangeSelectionFormat.AbsoluteRange);
            picker.Click += (_, _) => BeginDialogRangeSelection(dialog, box, registration);
        }
        if (_dataAnalysisValues.TryGetValue(tool, out var previous))
            form.Restore(previous);

        // Kept short so its catch sits right under the boundary; the work is in AcceptAsync.
        async void Accept()
        {
            try
            {
                await AcceptAsync();
            }
            catch (Exception ex)
            {
                RefreshShell(UiText.Format("InsertLoc_CommandFailed", ex.Message));
            }
        }

        async Task AcceptAsync()
        {
            var plan = DataAnalysisPlanner.CreatePlan(_session.Workbook, _session.ActiveSheet.Id, DataAnalysisDialogSchema.ToRequest(tool, form.Values));
            if (!plan.IsReady)
            {
                var message = plan.ErrorMessage ?? toolName;
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, toolName);
                form.Focus(DataAnalysisDialogSchema.FocusTargetFor(message));
                return;
            }

            if (plan.OverwritesExistingData && plan.OutputRange is { } range)
            {
                var answer = await AvaloniaUserMessageDialog.ShowMessageAsync(
                    dialog,
                    new UserMessageRequest(
                        UiText.Format("DataAnalysis_OverwritePrompt", FormatRangeReference(range)),
                        toolName,
                        UserMessageButtons.OkCancel,
                        UserMessageIcon.Warning));
                if (answer != UserMessageResult.Ok)
                    return;
            }

            accepted = plan;
            dialog.Close();
        }

        var (ok, cancel) = CreateDataAnalysisButtons(Accept, dialog.Close);
        dialog.KeyDown += (_, e) => HandleDataAnalysisDialogKey(e, Accept, dialog.Close);
        var screen = Screens?.ScreenFromWindow(this) ?? Screens?.Primary;
        // Keep the action buttons visible on short displays, including when a tool has many options.
        var maxFormHeight = screen is null
            ? 640
            : Math.Max(120, screen.WorkingArea.Height / Math.Max(screen.Scaling, 1) - 80);
        var formScroll = new ScrollViewer
        {
            Content = form.Root,
            MaxHeight = maxFormHeight,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        AutomationProperties.SetAutomationId(formScroll, "DataAnalysisFormScroll");
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                DockRight(new StackPanel { Spacing = 8, Margin = new Thickness(16, 0, 0, 0), Children = { ok, cancel } }),
                formScroll,
            },
        };
        dialog.Opened += (_, _) => form.FocusFirst();
        await dialog.ShowDialog(this);
        _dataAnalysisValues[tool] = form.Values;
        return accepted;
    }

    private static (Button Ok, Button Cancel) CreateDataAnalysisButtons(Action accept, Action cancel)
    {
        var ok = new Button { Content = StripDisplayMnemonic(UiText.Get("Common_Ok")), Width = 76, MinWidth = 76, IsDefault = true };
        ApplyDataToolsButtonChrome(ok, 76, isDefault: true);
        AutomationProperties.SetAutomationId(ok, "DataAnalysisOkButton");
        AutomationProperties.SetName(ok, UiText.CreateAutomationName(UiText.Get("Common_Ok")));
        ok.Click += (_, _) => accept();
        var cancelButton = new Button { Content = StripDisplayMnemonic(UiText.Get("Common_Cancel")), Width = 76, MinWidth = 76, IsCancel = true };
        ApplyDataToolsButtonChrome(cancelButton, 76);
        AutomationProperties.SetAutomationId(cancelButton, "DataAnalysisCancelButton");
        AutomationProperties.SetName(cancelButton, UiText.CreateAutomationName(UiText.Get("Common_Cancel")));
        cancelButton.Click += (_, _) => cancel();
        return (ok, cancelButton);
    }

    private static void HandleDataAnalysisDialogKey(KeyEventArgs e, Action accept, Action cancel)
    {
        if (e.Key == Key.Enter && e.Source is not ListBox)
        {
            e.Handled = true;
            accept();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            cancel();
        }
    }

    private static Control DockRight(Control control)
    {
        DockPanel.SetDock(control, Dock.Right);
        return control;
    }

    /// <summary>Renders one tool's <see cref="DataAnalysisDialogSchema"/> rows and reads them back.</summary>
    private sealed class DataAnalysisAvaloniaForm
    {
        private readonly Dictionary<string, TextBox> _texts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CheckBox> _checks = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Group, RadioButton Button)> _options = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Group, string Choice, RadioButton Button)> _choices = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Control[]> _rows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TextBlock> _parameterLabels = new(StringComparer.Ordinal);
        private readonly List<(string Target, Button Picker, TextBox Box)> _pickers = [];
        private ComboBox? _distribution;
        private bool _restoring;

        public DataAnalysisAvaloniaForm(AnalysisToolKind tool)
        {
            Root = new Grid { MinWidth = 380 };
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star, MinWidth = 170 });
            foreach (var control in DataAnalysisDialogSchema.Build(tool))
                AddRow(control);
            UpdateDistributionRows(resetDefaults: false);
        }

        public Grid Root { get; }

        public IReadOnlyList<(string Target, Button Picker, TextBox Box)> RangePickers => _pickers;

        public DataAnalysisDialogValues Values
        {
            get
            {
                var values = new DataAnalysisDialogValues();
                foreach (var (id, box) in _texts)
                    values.Texts[id] = box.Text;
                foreach (var (id, check) in _checks)
                    values.Checks[id] = check.IsChecked == true;
                foreach (var (id, (group, button)) in _options)
                {
                    if (button.IsChecked == true)
                        values.Choices[group] = id;
                }

                foreach (var (group, choice, button) in _choices.Values)
                {
                    if (button.IsChecked == true)
                        values.Choices[group] = choice;
                }

                if (_distribution?.SelectedIndex is int index and >= 0)
                    values.Choices[DataAnalysisDialogSchema.Distribution] = DataAnalysisDialogSchema.Distributions[index].Id;
                return values;
            }
        }

        public void Restore(DataAnalysisDialogValues values)
        {
            _restoring = true;
            foreach (var (group, choice) in values.Choices)
            {
                if (group == DataAnalysisDialogSchema.Distribution && _distribution is not null)
                {
                    var index = DataAnalysisDialogSchema.Distributions.ToList().FindIndex(c => c.Id == choice);
                    if (index >= 0)
                        _distribution.SelectedIndex = index;
                }
                else if (_options.TryGetValue(choice, out var option))
                {
                    option.Button.IsChecked = true;
                }
                else if (_choices.TryGetValue(group + "." + choice, out var entry))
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

            _restoring = false;
            UpdateDistributionRows(resetDefaults: false);
        }

        public void FocusFirst()
        {
            var first = _texts.GetValueOrDefault(DataAnalysisDialogSchema.InputRange)
                ?? _texts.GetValueOrDefault(DataAnalysisDialogSchema.NumberOfVariables);
            first?.Focus();
            first?.SelectAll();
        }

        public void Focus(string? id)
        {
            if (id is not null && _texts.TryGetValue(id, out var box))
            {
                box.Focus();
                box.SelectAll();
            }
        }

        private void AddRow(DataAnalysisControl control)
        {
            var row = Root.RowDefinitions.Count;
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var top = row == 0 ? 0 : 6;
            var label = control.LabelKey.Length == 0 ? string.Empty : StripDisplayMnemonic(UiText.Get(control.LabelKey));

            switch (control.Kind)
            {
                case DataAnalysisControlKind.Heading:
                {
                    var heading = new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, row == 0 ? 0 : 12, 0, 0) };
                    Place(heading, row, 0, 2);
                    _rows[control.Id] = [heading];
                    break;
                }

                case DataAnalysisControlKind.Range:
                case DataAnalysisControlKind.Text:
                {
                    var caption = Caption(label, top);
                    if (control.Id.StartsWith(DataAnalysisDialogSchema.Parameter, StringComparison.Ordinal))
                        _parameterLabels[control.Id] = caption;
                    var box = NewTextBox(control, label);
                    var editor = control.Kind == DataAnalysisControlKind.Range ? RangeEditor(control.Id, box, label) : box;
                    editor.Margin = new Thickness(0, top, 0, 0);
                    Place(caption, row, 0);
                    Place(editor, row, 1);
                    _rows[control.Id] = [caption, editor];
                    break;
                }

                case DataAnalysisControlKind.Check:
                {
                    var check = new CheckBox { Content = label, IsChecked = control.DefaultChecked, Margin = new Thickness(12, top, 0, 0) };
                    AutomationProperties.SetAutomationId(check, "DataAnalysis" + control.Id + "Check");
                    _checks[control.Id] = check;
                    Place(check, row, 0, 2);
                    break;
                }

                case DataAnalysisControlKind.CheckWithText:
                {
                    var check = new CheckBox { Content = label, IsChecked = control.DefaultChecked, Margin = new Thickness(12, top, 8, 0), VerticalAlignment = AvaloniaVerticalAlignment.Center };
                    AutomationProperties.SetAutomationId(check, "DataAnalysis" + control.Id + "Check");
                    _checks[control.Id] = check;
                    var box = NewTextBox(control, label);
                    box.Width = 60;
                    var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, top, 0, 0), Children = { box } };
                    if (control.Suffix is { } suffix)
                        panel.Children.Add(new TextBlock { Text = suffix, VerticalAlignment = AvaloniaVerticalAlignment.Center });
                    Place(check, row, 0);
                    Place(panel, row, 1);
                    break;
                }

                case DataAnalysisControlKind.Choice:
                {
                    var caption = Caption(label, top);
                    var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(0, top, 0, 0) };
                    foreach (var choice in control.Choices ?? [])
                    {
                        var button = new RadioButton
                        {
                            Content = StripDisplayMnemonic(UiText.Get(choice.LabelKey)),
                            GroupName = "DataAnalysis" + control.Id,
                            IsChecked = choice.Id == control.DefaultText,
                        };
                        AutomationProperties.SetAutomationId(button, "DataAnalysis" + control.Id + choice.Id);
                        _choices[control.Id + "." + choice.Id] = (control.Id, choice.Id, button);
                        panel.Children.Add(button);
                    }

                    Place(caption, row, 0);
                    Place(panel, row, 1);
                    break;
                }

                case DataAnalysisControlKind.Option:
                {
                    var option = new RadioButton
                    {
                        Content = label,
                        GroupName = "DataAnalysis" + control.OptionGroup,
                        IsChecked = control.DefaultChecked,
                        Margin = new Thickness(12, top, 8, 0),
                        VerticalAlignment = AvaloniaVerticalAlignment.Center,
                    };
                    AutomationProperties.SetAutomationId(option, "DataAnalysis" + control.Id + "Option");
                    _options[control.Id] = (control.OptionGroup ?? control.Id, option);
                    Place(option, row, 0);
                    break;
                }

                case DataAnalysisControlKind.OptionWithText:
                {
                    var option = new RadioButton
                    {
                        Content = label,
                        GroupName = "DataAnalysis" + control.OptionGroup,
                        IsChecked = control.DefaultChecked,
                        Margin = new Thickness(12, top, 8, 0),
                        VerticalAlignment = AvaloniaVerticalAlignment.Center,
                    };
                    AutomationProperties.SetAutomationId(option, "DataAnalysis" + control.Id + "Option");
                    _options[control.Id] = (control.OptionGroup ?? control.Id, option);
                    var box = NewTextBox(control, label);
                    box.GotFocus += (_, _) => option.IsChecked = true;
                    var editor = control.Id == DataAnalysisDialogSchema.OutputRange ? RangeEditor(control.Id, box, label) : box;
                    editor.Margin = new Thickness(0, top, 0, 0);
                    Place(option, row, 0);
                    Place(editor, row, 1);
                    break;
                }

                case DataAnalysisControlKind.DropDown:
                {
                    var caption = Caption(label, top);
                    var combo = new ComboBox
                    {
                        ItemsSource = (control.Choices ?? []).Select(choice => UiText.Get(choice.LabelKey)).ToList(),
                        SelectedIndex = 0,
                        HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
                        Margin = new Thickness(0, top, 0, 0),
                    };
                    AutomationProperties.SetAutomationId(combo, "DataAnalysis" + control.Id + "Combo");
                    AutomationProperties.SetName(combo, label);
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (!_restoring)
                            UpdateDistributionRows(resetDefaults: true);
                    };
                    _distribution = combo;
                    Place(caption, row, 0);
                    Place(combo, row, 1);
                    break;
                }
            }
        }

        private static TextBlock Caption(string text, int top) =>
            new() { Text = text, VerticalAlignment = AvaloniaVerticalAlignment.Center, Margin = new Thickness(12, top, 8, 0) };

        private TextBox NewTextBox(DataAnalysisControl control, string label)
        {
            var box = new TextBox { Text = control.DefaultText ?? string.Empty, MinWidth = 60 };
            ApplyDataToolsTextBoxChrome(box);
            AutomationProperties.SetAutomationId(box, "DataAnalysis" + control.Id + "Box");
            if (label.Length > 0)
                AutomationProperties.SetName(box, label);
            _texts[control.Id] = box;
            return box;
        }

        private Control RangeEditor(string id, TextBox box, string label)
        {
            var picker = CreateDialogRangePickerButton(
                "DataAnalysis" + id + "Picker",
                UiText.Format("DataAnalysis_RangePickerAutomationNameFormat", label.TrimEnd(':')));
            _pickers.Add((RangeTargetId(id), picker, box));
            return BuildDialogRangePickerRow(box, picker);
        }

        private void UpdateDistributionRows(bool resetDefaults)
        {
            if (_distribution is null || _distribution.SelectedIndex < 0)
                return;
            var distribution = Enum.Parse<RandomDistribution>(DataAnalysisDialogSchema.Distributions[_distribution.SelectedIndex].Id);
            var parameters = DataAnalysisDialogSchema.DistributionParameters(distribution);
            for (var i = 0; i < DataAnalysisDialogSchema.MaxDistributionParameters; i++)
            {
                var key = DataAnalysisDialogSchema.Parameter + i;
                if (!_rows.TryGetValue(key, out var controls))
                    continue;
                var visible = i < parameters.Count;
                foreach (var control in controls)
                    control.IsVisible = visible;
                if (!visible)
                    continue;
                var text = StripDisplayMnemonic(UiText.Get(parameters[i].LabelKey));
                _parameterLabels[key].Text = text;
                AutomationProperties.SetName(_texts[key], text);
                if (resetDefaults || string.IsNullOrEmpty(_texts[key].Text))
                    _texts[key].Text = parameters[i].Default;
            }

            if (_rows.TryGetValue(DataAnalysisDialogSchema.SecondRange, out var discrete))
            {
                foreach (var control in discrete)
                    control.IsVisible = distribution == RandomDistribution.Discrete;
            }
        }

        private void Place(Control control, int row, int column, int span = 1)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            Grid.SetColumnSpan(control, span);
            Root.Children.Add(control);
        }
    }

    internal static string RangeTargetId(string controlId) => controlId switch
    {
        DataAnalysisDialogSchema.SecondRange => "range.data-analysis.second-range",
        DataAnalysisDialogSchema.OutputRange => "range.data-analysis.output-range",
        _ => "range.data-analysis.input-range",
    };
}
