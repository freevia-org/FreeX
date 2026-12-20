using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO.RecipientSources;
using FreeW.Core.Model;
using Free.Shared.Shell.Avalonia;

namespace FreeW.App.Avalonia;

internal static class RecipientListEditorDialog
{
    private sealed class DialogWindow : FreeWDialogWindow { }

    public static async Task<MergeData?> AskAsync(Window owner)
    {
        var session = new RecipientListEditorSession();
        MergeData? result = null;
        var dialog = Create(session, SaveAsync, data => result = data);
        await dialog.ShowDialog(owner);
        return result;
    }

    internal static Window Create(
        RecipientListEditorSession session,
        Func<Window, MergeData, Task<bool>> save,
        Action<MergeData> accept)
    {
        var dialog = new DialogWindow
        {
            Title = session.Title, Width = 760, Height = 410,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var grid = new Grid();
        var scroll = new ScrollViewer
        {
            Content = grid, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        AutomationProperties.SetAutomationId(grid, RecipientListEditorSession.GridAutomationId);
        var selectedRow = 0;
        var selectedColumn = 0;
        var rowHeaders = new List<Button>();
        var columnHeaders = new List<Button>();

        void Highlight()
        {
            for (var i = 0; i < rowHeaders.Count; i++)
                rowHeaders[i].FontWeight = i == selectedRow ? FontWeight.Bold : FontWeight.Normal;
            for (var i = 0; i < columnHeaders.Count; i++)
                columnHeaders[i].FontWeight = i == selectedColumn ? FontWeight.Bold : FontWeight.Normal;
        }

        void Rebuild()
        {
            selectedRow = Math.Clamp(selectedRow, 0, session.RowCount - 1);
            selectedColumn = Math.Clamp(selectedColumn, 0, session.Columns.Count - 1);
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();
            rowHeaders.Clear();
            columnHeaders.Clear();
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(46)));
            foreach (var _ in session.Columns)
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(140)));
            for (var row = 0; row <= session.RowCount; row++)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            for (var col = 0; col < session.Columns.Count; col++)
            {
                var index = col;
                var header = new Button { Content = session.Columns[col], HorizontalAlignment = HorizontalAlignment.Stretch };
                header.Click += (_, _) => { selectedColumn = index; Highlight(); };
                columnHeaders.Add(header);
                Grid.SetColumn(header, col + 1);
                grid.Children.Add(header);
            }
            for (var row = 0; row < session.RowCount; row++)
            {
                var rowIndex = row;
                var header = new Button { Content = (row + 1).ToString(), HorizontalAlignment = HorizontalAlignment.Stretch };
                header.Click += (_, _) => { selectedRow = rowIndex; Highlight(); };
                rowHeaders.Add(header);
                Grid.SetRow(header, row + 1);
                grid.Children.Add(header);
                for (var col = 0; col < session.Columns.Count; col++)
                {
                    var columnIndex = col;
                    var cell = new TextBox { Text = session.Cell(row, col), Margin = new Thickness(1), MinWidth = 0 };
                    cell.GotFocus += (_, _) => { selectedRow = rowIndex; selectedColumn = columnIndex; Highlight(); };
                    cell.PropertyChanged += (_, args) =>
                    {
                        if (args.Property == TextBox.TextProperty)
                            session.SetCell(rowIndex, columnIndex, cell.Text);
                    };
                    Grid.SetRow(cell, row + 1);
                    Grid.SetColumn(cell, col + 1);
                    grid.Children.Add(cell);
                }
            }
            Highlight();
        }

        var addRow = new Button { Content = MailMergeRecipientSourceText.NewEntry };
        var deleteRow = new Button { Content = MailMergeRecipientSourceText.DeleteEntry };
        var addColumn = new Button { Content = MailMergeRecipientSourceText.AddColumn };
        var removeColumn = new Button { Content = MailMergeRecipientSourceText.RemoveColumn };
        var renameColumn = new Button { Content = MailMergeRecipientSourceText.RenameColumn };
        AutomationProperties.SetAutomationId(addRow, RecipientListEditorSession.NewEntryAutomationId);
        AutomationProperties.SetAutomationId(deleteRow, RecipientListEditorSession.DeleteEntryAutomationId);
        AutomationProperties.SetAutomationId(addColumn, RecipientListEditorSession.AddColumnAutomationId);
        AutomationProperties.SetAutomationId(removeColumn, RecipientListEditorSession.RemoveColumnAutomationId);
        AutomationProperties.SetAutomationId(renameColumn, RecipientListEditorSession.RenameColumnAutomationId);
        addRow.Click += (_, _) => { selectedRow = session.AddRow(); Rebuild(); };
        deleteRow.Click += (_, _) => { session.RemoveRow(selectedRow); Rebuild(); };
        removeColumn.Click += async (_, _) =>
        {
            try
            {
                var change = session.RemoveColumn(selectedColumn);
                if (!change.Success) await FreeWInfoDialog.ShowAsync(dialog, change.Message ?? string.Empty, session.Title);
                Rebuild();
            }
            catch (Exception exception)
            {
                await ShowUnexpectedFailureAsync(dialog, exception, session.Title);
            }
        };
        async Task ChangeColumn(bool rename)
        {
            var name = await MailMergeDialogs.AskMergeRulePromptAsync(dialog,
                MailMergeRecipientSourceText.ColumnNameTitle, MailMergeRecipientSourceText.ColumnNamePrompt,
                rename ? session.Columns[selectedColumn] : string.Empty);
            if (name is null) return;
            var change = rename ? session.RenameColumn(selectedColumn, name) : session.AddColumn(name);
            if (!change.Success)
                await FreeWInfoDialog.ShowAsync(dialog, change.Message ?? string.Empty, session.Title);
            else
            {
                if (!rename) selectedColumn = session.Columns.Count - 1;
                Rebuild();
            }
        }
        addColumn.Click += async (_, _) =>
        {
            try { await ChangeColumn(false); }
            catch (Exception exception) { await ShowUnexpectedFailureAsync(dialog, exception, session.Title); }
        };
        renameColumn.Click += async (_, _) =>
        {
            try { await ChangeColumn(true); }
            catch (Exception exception) { await ShowUnexpectedFailureAsync(dialog, exception, session.Title); }
        };

        var ok = new Button { Content = MailMergeDialogMetadata.OkLabel, IsDefault = true };
        var cancel = new Button { Content = MailMergeDialogMetadata.CancelLabel, IsCancel = true };
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false;
            try
            {
                var data = session.Build();
                if (await save(dialog, data)) { accept(data); dialog.Close(); }
            }
            catch (Exception exception)
            {
                await ShowUnexpectedFailureAsync(dialog, exception, session.Title);
            }
            finally { ok.IsEnabled = true; }
        };
        cancel.Click += (_, _) => dialog.Close();
        var actions = new StackPanel { Spacing = 6 };
        actions.Children.Add(new WrapPanel { Children = { addRow, deleteRow, addColumn, removeColumn, renameColumn } });
        actions.Children.Add(AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel], new Thickness(0)));
        var layout = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(new TextBlock { Text = MailMergeRecipientSourceText.NewListHint, TextWrapping = TextWrapping.Wrap });
        Grid.SetRow(scroll, 1);
        Grid.SetRow(actions, 2);
        layout.Children.Add(scroll);
        layout.Children.Add(actions);
        dialog.Content = layout;
        Rebuild();
        return dialog;
    }

    // Async click handlers return void, so an escaping exception would terminate the app (r606).
    private static Task ShowUnexpectedFailureAsync(Window owner, Exception exception, string title) =>
        FreeWInfoDialog.ShowAsync(owner, exception.Message, title);

    private static async Task<bool> SaveAsync(Window owner, MergeData data)
    {
        try
        {
            using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = MailMergeRecipientSourceText.SaveTitle,
                SuggestedFileName = MailMergeRecipientSourceText.DefaultFileName,
                DefaultExtension = "csv",
                FileTypeChoices = MailMergeRecipientSourcePlanner.SaveFilters.Select(filter => new FilePickerFileType(filter.Label)
                    { Patterns = filter.Extensions.Select(ext => "*" + ext).ToArray() }).ToArray(),
            });
            if (file is null) return false;
            await using var stream = await file.OpenWriteAsync();
            RecipientListFile.Save(stream, Path.GetExtension(file.Name), data);
            return true;
        }
        catch (Exception exception) when (exception is RecipientSourceException or IOException or UnauthorizedAccessException)
        {
            await FreeWInfoDialog.ShowAsync(owner,
                MailMergeRecipientSourceText.SaveError(MailMergeRecipientSourcePlanner.DescribeFailure(exception)),
                MailMergeRecipientSourceText.SaveTitle);
            return false;
        }
    }
}
