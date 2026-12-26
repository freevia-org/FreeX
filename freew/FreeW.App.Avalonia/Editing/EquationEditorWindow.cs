using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

internal sealed class EquationEditorWindow : Window
{
    private readonly EquationEditorSession _session;
    private readonly Func<Equation, Control> _previewFactory;
    private readonly EquationEditorSurface _surface = EquationEditorText.BuildSurface();
    private readonly TextBox _text;
    private readonly Border _preview;
    private readonly RadioButton _inline;
    private readonly RadioButton _display;
    private readonly ComboBox _justification;
    private bool _updating;

    internal TextBox LinearTextBox => _text;

    public event Action<EquationEditorCommit>? Committed;

    public EquationEditorWindow(EquationEditorSession session, Func<Equation, Control> previewFactory)
    {
        _session = session;
        _previewFactory = previewFactory;
        Title = _surface.Title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetAutomationId(this, EquationEditorSurface.AutomationId);
        _preview = new Border { MinHeight = 64, Padding = new Thickness(12, 8), Background = Brushes.White,
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        AutomationProperties.SetAutomationId(_preview, EquationEditorSurface.PreviewAutomationId);
        _text = new TextBox { Text = session.Text, FontSize = 16, AcceptsReturn = false };
        AutomationProperties.SetAutomationId(_text, EquationEditorSurface.LinearTextAutomationId);
        _inline = new RadioButton { Content = _surface.InlineLabel, GroupName = "EquationLayout", IsChecked = !session.IsDisplay };
        _display = new RadioButton { Content = _surface.DisplayLabel, GroupName = "EquationLayout", IsChecked = session.IsDisplay };
        AutomationProperties.SetAutomationId(_inline, EquationEditorSurface.InlineAutomationId);
        AutomationProperties.SetAutomationId(_display, EquationEditorSurface.DisplayAutomationId);
        _justification = new ComboBox { ItemsSource = _surface.Justifications.Select(item => item.Label).ToArray(), MinWidth = 140,
            SelectedIndex = _surface.Justifications.ToList().FindIndex(item => item.Justification == session.Justification) };
        AutomationProperties.SetAutomationId(_justification, EquationEditorSurface.JustificationAutomationId);
        var layout = new WrapPanel { Orientation = Orientation.Horizontal, Children = { _inline, _display,
            new TextBlock { Text = _surface.JustificationLabel, VerticalAlignment = VerticalAlignment.Center }, _justification } };
        var ok = new Button { Content = UiText.Get("Common_OkText"), MinWidth = 76 };
        var cancel = new Button { Content = UiText.Get("Common_CancelText"), MinWidth = 76 };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => Close();
        Content = new StackPanel { Margin = new Thickness(14), Spacing = 8, Children = {
            new TextBlock { Text = _surface.PreviewLabel }, _preview,
            new TextBlock { Text = _surface.LinearLabel }, _text,
            new TextBlock { Text = _surface.OpaquePartsNotice, TextWrapping = TextWrapping.Wrap, IsVisible = session.HasOpaqueParts },
            layout, new TextBlock { Text = _surface.Hint, TextWrapping = TextWrapping.Wrap, Opacity = 0.75 },
            AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0, 8, 0, 0))
        } };
        _text.TextChanged += (_, _) => TextChangedInEditor();
        _inline.IsCheckedChanged += (_, _) => LayoutChanged();
        _display.IsCheckedChanged += (_, _) => LayoutChanged();
        _justification.SelectionChanged += (_, _) => LayoutChanged();
        AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) => { _text.Focus(); _text.CaretIndex = _text.Text?.Length ?? 0; };
        UpdatePreview();
    }

    public void InsertText(string snippet)
    {
        var start = Math.Min(_text.SelectionStart, _text.SelectionEnd);
        var length = Math.Abs(_text.SelectionEnd - _text.SelectionStart);
        ApplyEdit(EquationEditorSession.Insert(_text.Text, start, length, snippet));
        Activate();
        _text.Focus();
    }

    private void ApplyEdit(EquationEditorTextEdit edit)
    {
        _updating = true;
        try
        {
            _text.Text = edit.Text;
            _text.SelectionStart = edit.SelectionStart;
            _text.SelectionEnd = edit.SelectionStart + edit.SelectionLength;
        }
        finally { _updating = false; }
        _session.SetText(edit.Text);
        UpdatePreview();
    }

    private void TextChangedInEditor()
    {
        if (_updating) return;
        if (EquationEditorSession.AutoCorrect(_text.Text, _text.CaretIndex) is { } edit)
        {
            ApplyEdit(edit);
            return;
        }
        _session.SetText(_text.Text);
        UpdatePreview();
    }

    private void LayoutChanged()
    {
        _session.IsDisplay = _display.IsChecked == true;
        if (_justification.SelectedIndex >= 0 && _justification.SelectedIndex < _surface.Justifications.Count)
            _session.Justification = _surface.Justifications[_justification.SelectedIndex].Justification;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        _justification.IsEnabled = _session.IsDisplay;
        var equation = _session.BuildEquation();
        _preview.Child = equation.Runs.Count == 0
            ? new TextBlock { Text = _surface.EmptyPreview, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center }
            : _previewFactory(equation);
        _preview.Child.HorizontalAlignment = !_session.IsDisplay ? HorizontalAlignment.Left : _session.Justification switch
        {
            MathJustification.Left => HorizontalAlignment.Left,
            MathJustification.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && !_justification.IsDropDownOpen)
        { e.Handled = true; Accept(); }
    }

    internal void Accept()
    {
        // TextChanged can be dispatched after the user accepts the dialog.
        TextChangedInEditor();
        var commit = _session.Commit();
        Close();
        if (commit is not null) Committed?.Invoke(commit);
    }
}
