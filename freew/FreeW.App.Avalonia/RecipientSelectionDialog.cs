using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using Free.Shared.Shell.Avalonia;

namespace FreeW.App.Avalonia;

internal static class RecipientSelectionDialog
{
    private sealed class DialogWindow : FreeWDialogWindow { }

    public static async Task<IReadOnlyList<int>?> AskAsync(Window owner, RecipientListSelectionSession session)
    {
        var dialog = new DialogWindow
        {
            Title = session.Title, Width = 680, Height = 470,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var sort = new ComboBox { ItemsSource = session.SortColumns.Select(x => x.Label).ToArray(), SelectedIndex = 0, MinWidth = 120 };
        var direction = new ComboBox { ItemsSource = session.SortDirections.Select(x => x.Label).ToArray(), SelectedIndex = 0 };
        var column = new ComboBox { ItemsSource = session.FilterColumns.Select(x => x.Label).ToArray(), SelectedIndex = 0, MinWidth = 110 };
        var comparison = new ComboBox
        {
            ItemsSource = session.FilterComparisons.Select(x => x.Label).ToArray(), SelectedIndex = session.FilterComparisonIndex,
        };
        var value = new TextBox { MinWidth = 110 };
        AutomationProperties.SetAutomationId(sort, RecipientListSelectionSession.SortColumnAutomationId);
        AutomationProperties.SetAutomationId(direction, RecipientListSelectionSession.SortDirectionAutomationId);
        AutomationProperties.SetAutomationId(column, RecipientListSelectionSession.FilterColumnAutomationId);
        AutomationProperties.SetAutomationId(comparison, RecipientListSelectionSession.FilterComparisonAutomationId);
        AutomationProperties.SetAutomationId(value, RecipientListSelectionSession.FilterValueAutomationId);

        var summary = new TextBlock();
        var list = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<RecipientListRow>((row, _) =>
            {
                if (row is null) return new TextBlock();
                var check = new CheckBox { Content = string.Join("  |  ", row.Values), IsChecked = row.IsIncluded };
                check.IsCheckedChanged += (_, _) => { session.SetIncluded(row.SourceIndex, check.IsChecked == true); summary.Text = session.Summary; };
                return check;
            }, supportsRecycling: false),
        };
        AutomationProperties.SetAutomationId(list, RecipientListSelectionSession.GridAutomationId);
        void Refresh()
        {
            list.ItemsSource = session.VisibleRows;
            summary.Text = session.Summary;
        }
        void ApplySort()
        {
            if (sort.SelectedIndex > 0)
                session.Sort(session.SortColumns[sort.SelectedIndex].Value, direction.SelectedIndex != 1);
            Refresh();
        }
        void ApplyFilter()
        {
            if (comparison.SelectedIndex < 0 || column.SelectedIndex < 0) return;
            session.SetFilter(session.FilterColumns[column.SelectedIndex].Value,
                session.FilterComparisons[comparison.SelectedIndex].Value, value.Text);
            value.IsEnabled = session.FilterNeedsValue;
            Refresh();
        }
        sort.SelectionChanged += (_, _) => ApplySort();
        direction.SelectionChanged += (_, _) => ApplySort();
        column.SelectionChanged += (_, _) => ApplyFilter();
        comparison.SelectionChanged += (_, _) => ApplyFilter();
        value.TextChanged += (_, _) => ApplyFilter();

        var selectAll = new Button { Content = MailMergeRecipientSourceText.SelectAll };
        var clearAll = new Button { Content = MailMergeRecipientSourceText.ClearAll };
        var clearFilter = new Button { Content = MailMergeRecipientSourceText.ClearFilter };
        AutomationProperties.SetAutomationId(selectAll, RecipientListSelectionSession.SelectAllAutomationId);
        AutomationProperties.SetAutomationId(clearAll, RecipientListSelectionSession.ClearAllAutomationId);
        AutomationProperties.SetAutomationId(clearFilter, RecipientListSelectionSession.ClearFilterAutomationId);
        selectAll.Click += (_, _) => { session.SetAllVisibleIncluded(true); Refresh(); };
        clearAll.Click += (_, _) => { session.SetAllVisibleIncluded(false); Refresh(); };
        clearFilter.Click += (_, _) =>
        {
            column.SelectedIndex = 0;
            comparison.SelectedIndex = (int)RecipientFilterComparison.Contains;
            value.Text = string.Empty;
            session.ClearFilter();
            Refresh();
        };
        var ok = new Button { Content = MailMergeDialogMetadata.OkLabel, IsDefault = true };
        var cancel = new Button { Content = MailMergeDialogMetadata.CancelLabel, IsCancel = true };
        IReadOnlyList<int>? result = null;
        ok.Click += (_, _) => { result = session.BuildSelection(); dialog.Close(); };
        cancel.Click += (_, _) => dialog.Close();

        var controls = new StackPanel { Spacing = 6 };
        controls.Children.Add(new TextBlock { Text = MailMergeRecipientSourceText.EditListHint });
        controls.Children.Add(new TextBlock { Text = MailMergeRecipientSourceText.SortLabel });
        controls.Children.Add(new WrapPanel { Children = { sort, direction } });
        controls.Children.Add(new TextBlock { Text = MailMergeRecipientSourceText.FilterLabel });
        controls.Children.Add(new WrapPanel { Children = { column, comparison, value, clearFilter } });
        controls.Children.Add(new TextBlock { Text = MailMergeRecipientSourceText.IncludeColumn + ": " + string.Join(" | ", session.Columns) });
        var footer = new StackPanel { Spacing = 6 };
        footer.Children.Add(new WrapPanel { Children = { selectAll, clearAll } });
        footer.Children.Add(summary);
        footer.Children.Add(AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0)));
        var grid = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(list, 1);
        Grid.SetRow(footer, 2);
        grid.Children.Add(controls);
        grid.Children.Add(list);
        grid.Children.Add(footer);
        dialog.Content = grid;
        Refresh();
        await dialog.ShowDialog(owner);
        return result;
    }
}
