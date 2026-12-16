using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.SheetUI;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public sealed class MoveOrCopySheetDialog : Window
{
    private readonly ComboBox _bookBox = new();
    private readonly ListBox _beforeSheetBox = new();
    private readonly CheckBox _createCopyBox = new();
    private readonly Button _okButton = new() { Content = UiText.Ok, Width = 72, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
    private readonly Button _cancelButton = new() { Content = UiText.Cancel, Width = 72, IsCancel = true };
    private readonly Workbook _sourceWorkbook;
    private readonly SheetId _sourceSheetId;
    private readonly IReadOnlyList<MoveCopyWorkbookTarget> _workbookTargets;

    public MoveCopySheetPlan Result { get; private set; }
    public Workbook DestinationWorkbook => (_bookBox.SelectedItem as MoveCopyWorkbookTarget)?.Workbook ?? _sourceWorkbook;

    public MoveOrCopySheetDialog(Workbook workbook, SheetId sourceSheetId)
        : this(workbook, sourceSheetId, [])
    {
    }

    public MoveOrCopySheetDialog(
        Workbook workbook,
        SheetId sourceSheetId,
        IReadOnlyList<MoveCopyWorkbookTarget> otherWorkbooks)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(otherWorkbooks);
        _sourceWorkbook = workbook;
        _sourceSheetId = sourceSheetId;
        _workbookTargets = [new MoveCopyWorkbookTarget(workbook.Name, workbook), .. otherWorkbooks];
        var sourceIndex = FindSheetIndexOrZero(workbook, sourceSheetId);
        Result = CreateResult(sourceIndex, createCopy: false, workbook.Sheets.Count);

        Title = UiText.Get("MoveOrCopySheet_Title");
        Width = 360;
        Height = 310;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        _bookBox.ItemsSource = _workbookTargets;
        _bookBox.DisplayMemberPath = nameof(MoveCopyWorkbookTarget.DisplayName);
        _bookBox.SelectedIndex = 0;
        _bookBox.IsEnabled = _workbookTargets.Count > 1;
        AutomationProperties.SetName(_bookBox, UiText.Get("MoveOrCopySheet_ToBookAutomationName"));
        AutomationProperties.SetAutomationId(_bookBox, "MoveOrCopySheetToBookBox");
        AutomationProperties.SetHelpText(_bookBox, UiText.Get("MoveOrCopySheet_ToBookHelpText"));

        _beforeSheetBox.DisplayMemberPath = nameof(MoveCopySheetTarget.DisplayName);
        RebuildBeforeSheetTargets();
        _beforeSheetBox.SelectionMode = SelectionMode.Single;
        _beforeSheetBox.MinHeight = 112;
        AutomationProperties.SetName(_beforeSheetBox, UiText.Get("MoveOrCopySheet_BeforeSheetAutomationName"));
        AutomationProperties.SetAutomationId(_beforeSheetBox, "MoveOrCopySheetBeforeSheetList");
        AutomationProperties.SetHelpText(_beforeSheetBox, UiText.Get("MoveOrCopySheet_BeforeSheetHelpText"));
        _beforeSheetBox.SelectionChanged += (_, _) => UpdateButtonState();
        _bookBox.SelectionChanged += (_, _) => RebuildBeforeSheetTargets();
        _beforeSheetBox.MouseDoubleClick += BeforeSheetBox_MouseDoubleClick;

        _createCopyBox.Content = UiText.Get("MoveOrCopySheet_CreateACopy");
        AutomationProperties.SetName(_createCopyBox, UiText.CreateAutomationName(UiText.Get("MoveOrCopySheet_CreateACopy")));
        AutomationProperties.SetAutomationId(_createCopyBox, "MoveOrCopySheetCreateCopyCheckBox");
        AutomationProperties.SetHelpText(_createCopyBox, UiText.Get("MoveOrCopySheet_CreateCopyHelpText"));

        AutomationProperties.SetName(_okButton, UiText.Get("MoveOrCopySheet_OkAutomationName"));
        AutomationProperties.SetAutomationId(_okButton, "MoveOrCopySheetOkButton");
        AutomationProperties.SetHelpText(_okButton, UiText.Get("MoveOrCopySheet_OkHelpText"));
        _okButton.Click += (_, _) => Accept();
        AutomationProperties.SetName(_cancelButton, UiText.Get("MoveOrCopySheet_CancelAutomationName"));
        AutomationProperties.SetAutomationId(_cancelButton, "MoveOrCopySheetCancelButton");
        AutomationProperties.SetHelpText(_cancelButton, UiText.Get("MoveOrCopySheet_CancelHelpText"));

        Content = CreateContent();
        UpdateButtonState();
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    public static MoveCopySheetPlan CreateResult(
        int insertBeforeIndex,
        bool createCopy,
        int sheetCount) =>
        MoveCopySheetPlanner.CreatePlan(insertBeforeIndex, createCopy, sheetCount);

    private static int FindSheetIndexOrZero(Workbook workbook, SheetId sourceSheetId)
        => Math.Max(0, workbook.IndexOfSheet(sourceSheetId));

    private UIElement CreateContent()
    {
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(new TextBlock
        {
            Text = UiText.Get("MoveOrCopySheet_MoveSelectedSheets"),
            Margin = new Thickness(0, 0, 0, 12)
        });
        stack.Children.Add(new Label
        {
            Content = UiText.Get("MoveOrCopySheet_ToBook"),
            Target = _bookBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _bookBox.Margin = new Thickness(0, 0, 0, 10);
        stack.Children.Add(_bookBox);

        stack.Children.Add(new Label
        {
            Content = UiText.Get("MoveOrCopySheet_BeforeSheet"),
            Target = _beforeSheetBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _beforeSheetBox.Margin = new Thickness(0, 0, 0, 10);
        stack.Children.Add(_beforeSheetBox);

        _createCopyBox.Margin = new Thickness(0, 0, 0, 14);
        stack.Children.Add(_createCopyBox);
        stack.Children.Add(CreateButtonRow());
        return stack;
    }

    private void FocusInitialKeyboardTarget()
    {
        _beforeSheetBox.Focus();
        Keyboard.Focus(_beforeSheetBox);
    }

    private UIElement CreateButtonRow()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        row.Children.Add(_okButton);
        row.Children.Add(_cancelButton);
        return row;
    }

    private void UpdateButtonState()
    {
        _okButton.IsEnabled = _beforeSheetBox.SelectedItem is MoveCopySheetTarget;
    }

    private void RebuildBeforeSheetTargets()
    {
        var destination = (_bookBox.SelectedItem as MoveCopyWorkbookTarget)?.Workbook ?? _sourceWorkbook;
        var targets = MoveCopySheetPlanner.BuildTargets(
            destination.Sheets.Select(sheet => sheet.Name).ToArray(),
            UiText.Get("MoveOrCopySheet_MoveToEnd"));
        _beforeSheetBox.ItemsSource = targets;
        var initialIndex = ReferenceEquals(destination, _sourceWorkbook)
            ? FindSheetIndexOrZero(_sourceWorkbook, _sourceSheetId)
            : destination.Sheets.Count;
        _beforeSheetBox.SelectedIndex = MoveCopySheetPlanner.InitialTargetIndex(targets, initialIndex);

        var crossWorkbook = !ReferenceEquals(destination, _sourceWorkbook);
        if (crossWorkbook)
            _createCopyBox.IsChecked = true;
        _createCopyBox.IsEnabled = !crossWorkbook;
        UpdateButtonState();
    }

    private bool Accept()
    {
        if (_beforeSheetBox.SelectedItem is not MoveCopySheetTarget target)
            return false;

        Result = CreateResult(target.InsertBeforeIndex, _createCopyBox.IsChecked == true, DestinationWorkbook.Sheets.Count);
        DialogResult = true;
        return true;
    }

    private void BeforeSheetBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Accept())
            e.Handled = true;
    }

}

public sealed record MoveCopyWorkbookTarget(string DisplayName, Workbook Workbook);
