using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Host;

/// <summary>
/// Excel's report filter (page field) dropdown: a search box, one pick from "(All)" and the items, or a
/// checked list once "Select Multiple Items" is on. State and the resulting page field come from the
/// portable <see cref="PivotReportFilterPlanner"/>.
/// </summary>
public sealed class PivotReportFilterDialog : Window
{
    private readonly IReadOnlyList<string> _items;
    private readonly PivotFieldModel _field;
    private readonly TextBox _searchBox = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly ListBox _singleList = new() { Height = 220 };
    private readonly ListBox _multiList = new() { Height = 220 };
    private readonly CheckBox _multipleBox = new()
    {
        Content = UiText.Get("PivotReportFilter_SelectMultipleItems"),
        Margin = new Thickness(0, 8, 0, 0),
    };
    private PivotReportFilterSelection _selection;
    private bool _loading;

    public PivotFieldModel Result { get; private set; }

    public PivotReportFilterDialog(string fieldCaption, IReadOnlyList<string> items, PivotFieldModel field)
    {
        _items = items;
        _field = field;
        Result = field;
        _selection = PivotReportFilterPlanner.Capture(field, items);

        Title = fieldCaption;
        Width = 280;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        AutomationProperties.SetName(_searchBox, UiText.Get("PivotFieldFilter_Search"));
        AutomationProperties.SetName(_multipleBox, UiText.Get("PivotReportFilter_SelectMultipleItems"));
        _searchBox.TextChanged += (_, _) => Reload();
        _singleList.SelectionChanged += (_, _) =>
        {
            if (!_loading && _singleList.SelectedItem is ListBoxItem { Tag: string pick })
                _selection = _selection with { SingleItem = pick == PivotReportFilterPlanner.AllItem ? null : pick };
        };
        _multipleBox.IsChecked = _selection.MultipleItems;
        _multipleBox.Click += (_, _) =>
        {
            _selection = PivotReportFilterPlanner.WithMultipleItems(_selection, _multipleBox.IsChecked == true, _items);
            Reload();
        };

        var stack = new StackPanel { Margin = new Thickness(12) };
        PivotDialogLayout.AddLabeledControl(stack, UiText.Get("PivotFieldFilter_Search"), _searchBox);
        stack.Children.Add(_singleList);
        stack.Children.Add(_multiList);
        stack.Children.Add(_multipleBox);
        var buttons = PivotDialogLayout.CreateButtonRow(Accept);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        stack.Children.Add(buttons);
        Content = stack;
        Reload();
        Loaded += (_, _) => Keyboard.Focus(_searchBox);
    }

    private void Reload()
    {
        _loading = true;
        var multiple = _selection.MultipleItems;
        _singleList.Visibility = multiple ? Visibility.Collapsed : Visibility.Visible;
        _multiList.Visibility = multiple ? Visibility.Visible : Visibility.Collapsed;
        if (multiple)
        {
            var checkedSet = new HashSet<string>(_selection.CheckedItems, StringComparer.OrdinalIgnoreCase);
            _multiList.Items.Clear();
            foreach (var item in PivotReportFilterPlanner.VisibleItems(_items, _searchBox.Text))
            {
                var box = new CheckBox { Content = item, IsChecked = checkedSet.Contains(item) };
                box.Click += (_, _) =>
                {
                    var next = _selection.CheckedItems.Where(existing => !string.Equals(existing, item, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (box.IsChecked == true)
                        next.Add(item);
                    _selection = _selection with { CheckedItems = next };
                };
                _multiList.Items.Add(box);
            }
        }
        else
        {
            _singleList.Items.Clear();
            foreach (var choice in PivotReportFilterPlanner.SingleChoices(_items, _searchBox.Text))
            {
                var entry = new ListBoxItem
                {
                    Content = choice == PivotReportFilterPlanner.AllItem ? UiText.Get("PivotReportFilter_All") : choice,
                    Tag = choice,
                };
                _singleList.Items.Add(entry);
                if ((_selection.SingleItem is null && choice == PivotReportFilterPlanner.AllItem) ||
                    string.Equals(choice, _selection.SingleItem, StringComparison.OrdinalIgnoreCase))
                {
                    _singleList.SelectedItem = entry;
                }
            }
        }

        _loading = false;
    }

    private void Accept()
    {
        if (!PivotReportFilterPlanner.TryApply(_field, _items, _selection, out var result, out _))
        {
            DialogFocus.ShowWarningAndFocus(this, UiText.Get("PivotReportFilter_SelectAtLeastOneItem"), Title, _multiList);
            return;
        }

        Result = result;
        DialogResult = true;
    }
}
