using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Services;

namespace FreeX.App.Host;

public sealed class SortOptionsDialog : Window
{
    private readonly CheckBox _caseSensitiveBox;
    private readonly ComboBox _firstKeySortOrderBox;
    private readonly RadioButton _topToBottomButton;
    private readonly RadioButton _leftToRightButton;

    public SortDialogOptions Result { get; private set; }

    public SortOptionsDialog(
        SortDialogOptions? current = null,
        IEnumerable<IEnumerable<string>>? customLists = null)
    {
        current ??= new SortDialogOptions();
        Result = current;
        var presentation = SortOptionsDialogCatalog.AddCustomLists(
            SortOptionsDialogCatalog.Create(UiText.Get), customLists);
        Title = presentation.Title;
        Width = 330;
        Height = 260;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(12) };
        var body = new StackPanel();
        DockPanel.SetDock(body, Dock.Top);
        root.Children.Add(body);

        _caseSensitiveBox = new CheckBox
        {
            Content = presentation.CaseSensitive,
            IsChecked = current.CaseSensitive,
            Margin = new Thickness(0, 0, 0, 10)
        };
        body.Children.Add(_caseSensitiveBox);

        // Excel offers both named custom lists and direct entry in this combo. Saved FreeX Options
        // lists are appended to the built-in choices, while IsEditable preserves ad hoc orders.
        _firstKeySortOrderBox = new ComboBox
        {
            ItemsSource = presentation.FirstKeySortOrders,
            DisplayMemberPath = nameof(SortOptionsFirstKeyOrderChoice.Label),
            SelectedValuePath = nameof(SortOptionsFirstKeyOrderChoice.Value),
            IsEditable = true,
            IsTextSearchEnabled = true,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var firstKeySelection = SortOptionsPolicy.ResolveFirstKeyOrderSelection(
            current.FirstKeySortOrder,
            presentation.FirstKeySortOrders,
            preserveUnlistedEditorText: true);
        _firstKeySortOrderBox.SelectedItem = firstKeySelection.SelectedChoice;
        if (firstKeySelection.SelectedChoice is null)
        {
            // Not one of the 4 built-ins (and not "Normal") -- a previously-authored custom list
            // (e.g. round-tripped from WorksheetSortStateModel.CustomList). Show its literal text
            // directly in the editable box instead of silently reverting the choice to "Normal".
            _firstKeySortOrderBox.Text = firstKeySelection.EditorText;
        }
        body.Children.Add(new Label
        {
            Content = presentation.FirstKeySortOrderLabel,
            Target = _firstKeySortOrderBox,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 3)
        });
        body.Children.Add(_firstKeySortOrderBox);

        _topToBottomButton = new RadioButton { Content = presentation.SortTopToBottom, IsChecked = !current.LeftToRight };
        _leftToRightButton = new RadioButton { Content = presentation.SortLeftToRight, IsChecked = current.LeftToRight };

        var orientation = new GroupBox
        {
            Header = presentation.Orientation,
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 10),
            Content = new StackPanel
            {
                Children =
                {
                    _topToBottomButton,
                    _leftToRightButton
                }
            }
        };
        body.Children.Add(orientation);

        var buttons = DialogButtonRowFactory.Create(() =>
        {
            // WPF clears SelectedItem when editable text no longer matches a choice, leaving an
            // ad hoc custom order in Text.
            Result = SortOptionsPolicy.CreateResult(
                _caseSensitiveBox.IsChecked == true,
                _leftToRightButton.IsChecked == true,
                _firstKeySortOrderBox.SelectedItem as SortOptionsFirstKeyOrderChoice,
                _firstKeySortOrderBox.Text);
            DialogResult = true;
        }, buttonWidth: 72);
        buttons.VerticalAlignment = VerticalAlignment.Bottom;
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => FocusInitialKeyboardTarget();
    }

    private void FocusInitialKeyboardTarget()
    {
        _caseSensitiveBox.Focus();
        Keyboard.Focus(_caseSensitiveBox);
    }
}
