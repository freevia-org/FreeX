using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

using FreeX.App.Presentation.DefinedNames;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaGrid = Avalonia.Controls.Grid;
using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// Paste Names dialog for the Avalonia/macOS shell (Formulas ▸ Use in Formula ▸ Paste Names). It lists the
/// workbook's defined names (Name | Refers To) and offers either inserting the selected name into
/// a pending formula or pasting the whole list as a two-column block. The portable projection and the
/// paste-list edit plan come from <see cref="PasteNamesPlanner"/>; edits run through the shared session
/// command path (undoable + refreshing). User-facing strings route through <see cref="UiText"/>.
/// </summary>
public sealed partial class MainWindow
{
    // ── Formulas ▸ Use in Formula entry point ──────────────────────────────────
    private void PasteNames() => RunGuarded(ShowPasteNamesDialogAsync);

    private async Task ShowPasteNamesDialogAsync()
    {
        if (_isOpening || _isSaving)
            return;

        // Opening or canceling this chooser must not commit even an incomplete formula. Capture
        // the editor before the modal takes focus, then insert only after its close lifecycle.
        var formulaText = _formulaBox.Text ?? "";
        var formulaCaret = _formulaBox.CaretIndex;
        var formulaSelectionStart = _formulaBox.SelectionStart;
        var formulaSelectionEnd = _formulaBox.SelectionEnd;
        var wasEditingFormula = _session.FormulaEditAddress is not null;
        var inlineEditor = _inlineCellEditor;
        var inlineHadFocus = inlineEditor?.IsFocused == true;
        var inlineCaret = inlineEditor?.CaretIndex ?? 0;
        var inlineSelectionStart = inlineEditor?.SelectionStart ?? 0;
        var inlineSelectionEnd = inlineEditor?.SelectionEnd ?? 0;
        var destination = _session.SelectedRange.Start;
        PasteNamesItem? acceptedName = null;
        IReadOnlyList<(CellAddress Address, Cell NewCell)>? acceptedListEdits = null;

        var commandPlan = DefinedNameUiPolicy.PlanUseInFormula(
            _session.Workbook,
            FormatRangeReferenceQualified,
            DefinedNameUiProfile.Avalonia);
        var items = commandPlan.Items;

        var dialog = new Window
        {
            Title = UiText.Get("PasteNames_Title"),
            // WPF PasteNamesDialog: Width = 380, Height = 300 (outer, resizable), MinWidth 340, MinHeight 260.
            Width = 380 - WpfResizableFrameWidth,
            Height = 300 - WpfResizableFrameHeight,
            MinWidth = 340 - WpfResizableFrameWidth,
            MinHeight = 260 - WpfResizableFrameHeight,
            FontFamily = FormulaBarFontFamily,
            FontSize = 12,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, "PasteNamesDialog");

        // WPF: a GridView with Name (130) | Refers To (210) columns.
        var namesList = new ListBox
        {
            MinHeight = 120,
            ItemTemplate = new FuncDataTemplate<PasteNamesItem>(
                (item, _) => BuildPasteNamesRowGrid(item), supportsRecycling: false),
        };
        ApplyNamesListBoxStyle(namesList);
        AutomationProperties.SetAutomationId(namesList, "PasteNamesList");
        AutomationProperties.SetName(namesList, UiText.Get("PasteNames_NamesAutomationName"));
        namesList.ItemsSource = items.ToList();
        if (items.Count > 0)
            namesList.SelectedIndex = 0;

        var warningText = new TextBlock
        {
            FontSize = 12,
            Foreground = Brush(180, 30, 30),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        AutomationProperties.SetAutomationId(warningText, "PasteNamesWarningText");

        // WPF: OK (72) | Paste List (92) | Cancel (72), 8px apart.
        var okButton = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true, MinWidth = 72 };
        ApplyNamesButtonChrome(okButton, minWidth: 72, isDefault: true);
        AutomationProperties.SetAutomationId(okButton, "PasteNamesOkButton");
        var pasteListButton = new Button { Content = UiText.Get("PasteNames_PasteList"), MinWidth = 92 };
        ApplyNamesButtonChrome(pasteListButton, minWidth: 92);
        AutomationProperties.SetAutomationId(pasteListButton, "PasteNamesPasteListButton");
        var cancelButton = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true, MinWidth = 72 };
        ApplyNamesButtonChrome(cancelButton, minWidth: 72);
        AutomationProperties.SetAutomationId(cancelButton, "PasteNamesCancelButton");

        void SyncButtonState()
        {
            var plan = DefinedNameUiPolicy.PlanPasteNamesSelection(items, namesList.SelectedIndex);
            okButton.IsEnabled = plan.CanInsertName;
            pasteListButton.IsEnabled = plan.CanPasteList;
        }

        namesList.SelectionChanged += (_, _) => SyncButtonState();
        SyncButtonState();

        void ShowWarning(string message)
        {
            warningText.Text = message;
            warningText.IsVisible = true;
        }

        okButton.Click += (_, _) =>
        {
            warningText.IsVisible = false;
            var plan = DefinedNameUiPolicy.PlanPasteNamesSelection(items, namesList.SelectedIndex);
            if (plan.SelectedItem is not { } item)
                return;

            acceptedName = item;
            dialog.Close();
        };

        pasteListButton.Click += (_, _) =>
        {
            warningText.IsVisible = false;
            if (!PasteNamesPlanner.TryBuildPasteListEdits(destination, items, out var edits, out var error))
            {
                ShowWarning(DescribePasteNamesListError(error));
                return;
            }

            acceptedListEdits = edits.ToArray();
            dialog.Close();
        };
        cancelButton.Click += (_, _) => dialog.Close();

        // WPF: double-clicking a name accepts it like OK.
        namesList.DoubleTapped += (_, _) =>
        {
            if (okButton.IsEnabled)
                okButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };

        // WPF: buttons.Margin = (0, 12, 0, 0); OK, Paste List, Cancel.
        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { okButton, pasteListButton, cancelButton },
        };
        AvaloniaGrid.SetRow(buttonRow, 3);

        // WPF: Label { Padding = (0, 0, 0, 4) } above the list.
        var namesLabel = new TextBlock
        {
            Text = StripDisplayMnemonic(UiText.Get("PasteNames_NamesLabel")),
            FontSize = 12,
            Foreground = HeaderForeground,
            Margin = new Thickness(0, 0, 0, 4),
        };

        var namesHeader = BuildPasteNamesColumnHeader();
        DockPanel.SetDock(namesHeader, Dock.Top);
        var namesPanel = new DockPanel { Children = { namesHeader, namesList } };
        AvaloniaGrid.SetRow(namesPanel, 1);

        warningText.Margin = new Thickness(0, 8, 0, 0);
        AvaloniaGrid.SetRow(warningText, 2);

        // WPF CreateContent: Grid { Margin = 16 } with rows Auto / * / Auto (label, list, buttons).
        dialog.Content = new AvaloniaGrid
        {
            Margin = new Thickness(16),
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
            Children = { namesLabel, namesPanel, warningText, buttonRow },
        };
        // WPF FocusInitialTarget: the list when it has names, otherwise Cancel.
        dialog.Opened += (_, _) =>
        {
            if (items.Count > 0)
                namesList.Focus();
            else
                cancelButton.Focus();
        };

        await dialog.ShowDialog(this);

        if (acceptedName is not null)
        {
            RestoreFormulaEditorState();
            ApplyPasteNameReference(acceptedName);
            return;
        }

        if (acceptedListEdits is not null)
        {
            var sheetIds = _session.GetCurrentGroupedEditSheetIds();
            IWorkbookCommand command = sheetIds.Count > 1
                ? new GroupedEditCellsCommand(sheetIds, destination.Sheet, acceptedListEdits)
                : new EditCellsCommand(destination.Sheet, acceptedListEdits);
            var result = _session.ExecuteCommandPreservingSelection(command);
            if (!result.Success)
            {
                ShowEditIssue(result.ErrorMessage ?? DescribePasteNamesListError(PasteNamesListError.NoNames));
                return;
            }

            RefreshShell(UiText.Format("PasteNames_PastedList", items.Count));
            return;
        }

        if (wasEditingFormula)
        {
            if (inlineHadFocus && inlineEditor is not null && ReferenceEquals(inlineEditor, _inlineCellEditor))
            {
                inlineEditor.Focus();
                inlineEditor.CaretIndex = inlineCaret;
                inlineEditor.SelectionStart = inlineSelectionStart;
                inlineEditor.SelectionEnd = inlineSelectionEnd;
            }
            else
            {
                _formulaBox.Focus();
            }
            RestoreFormulaEditorState();
        }

        void RestoreFormulaEditorState()
        {
            _formulaBox.Text = formulaText;
            _formulaBox.CaretIndex = formulaCaret;
            _formulaBox.SelectionStart = formulaSelectionStart;
            _formulaBox.SelectionEnd = formulaSelectionEnd;
        }
    }

    /// <summary>
    /// Stages a live name reference at the formula caret, using the same insertion service as WPF.
    /// Ordinary Enter commits through the formula editor; Escape discards it without a model edit.
    /// </summary>
    private bool ApplyPasteNameReference(PasteNamesItem item)
    {
        if (_inlineCellEditor is { IsVisible: true } inlineEditor && _inlineCellEditAddress is not null)
        {
            var inlineInsertion = FormulaInsertionService.InsertDefinedName(
                inlineEditor.Text, inlineEditor.CaretIndex, item.Name);
            _isApplyingFormulaBoxText = true;
            try
            {
                inlineEditor.Text = inlineInsertion.Text;
                inlineEditor.CaretIndex = inlineInsertion.CaretIndex;
                inlineEditor.SelectionStart = inlineInsertion.CaretIndex;
                inlineEditor.SelectionEnd = inlineInsertion.CaretIndex;
                _inlineCellEditSelectionStart = inlineInsertion.CaretIndex;
                _inlineCellEditSelectionEnd = inlineInsertion.CaretIndex;
                _pendingInlineCellCaretIndex = null;
                SynchronizeFormulaEditors(inlineEditor);
            }
            finally
            {
                _isApplyingFormulaBoxText = false;
            }

            inlineEditor.Focus();
            HideFormulaFunctionAutocomplete();
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(_inlineCellEditor, inlineEditor) &&
                    string.Equals(inlineEditor.Text, inlineInsertion.Text, StringComparison.Ordinal) &&
                    inlineEditor.CaretIndex == inlineInsertion.CaretIndex)
                    HideFormulaFunctionAutocomplete();
            }, global::Avalonia.Threading.DispatcherPriority.Normal);
            return true;
        }

        var address = _session.FormulaEditAddress ?? _session.SelectedRange.Start;
        var text = _formulaBox.Text ?? "";
        var caret = _formulaBox.CaretIndex;
        if (_session.FormulaEditAddress is null &&
            _inlineCellEditor?.IsVisible != true &&
            !_formulaRangeEditingSession.IsFormulaText(text) &&
            string.Equals(text, FormatEditText(_session.Workbook.GetSheet(address.Sheet)?.GetCell(address), address), StringComparison.Ordinal))
        {
            text = "";
            caret = 0;
        }

        var insertion = FormulaInsertionService.InsertDefinedName(text, caret, item.Name);
        ClearInlineCellEditorState();
        BeginFormulaEdit(address, insertion.Text);
        _formulaBox.CaretIndex = insertion.CaretIndex;
        _formulaBox.SelectionStart = insertion.CaretIndex;
        _formulaBox.SelectionEnd = insertion.CaretIndex;
        HideFormulaFunctionAutocomplete();
        // TextBox posts TextChanged at Normal priority. Let those already queued insertion
        // notifications settle, then dismiss completion for this accepted name only. A later
        // editor change must retain its ordinary autocomplete behavior.
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && _session.FormulaEditAddress == address &&
                string.Equals(_formulaBox.Text, insertion.Text, StringComparison.Ordinal) &&
                _formulaBox.CaretIndex == insertion.CaretIndex)
            {
                HideFormulaFunctionAutocomplete();
            }
        }, global::Avalonia.Threading.DispatcherPriority.Normal);
        return true;
    }

    private static AvaloniaGrid CreatePasteNamesColumnGrid() => new()
    {
        ColumnDefinitions =
        {
            new ColumnDefinition { Width = new GridLength(130) },
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
        },
    };

    private static Border BuildPasteNamesColumnHeader()
    {
        var grid = CreatePasteNamesColumnGrid();
        var keys = new[] { "NamedRange_Name", "NamedRange_RefersTo" };
        for (var i = 0; i < keys.Length; i++)
        {
            var header = new TextBlock
            {
                Text = StripDisplayMnemonic(UiText.Get(keys[i])),
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
                Margin = new Thickness(6, 3),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            AvaloniaGrid.SetColumn(header, i);
            grid.Children.Add(header);
        }

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = Brush(213, 213, 213),
            BorderThickness = new Thickness(1, 1, 1, 0),
            Child = grid,
        };
    }

    private static Control BuildPasteNamesRowGrid(PasteNamesItem item)
    {
        var grid = CreatePasteNamesColumnGrid();
        AutomationProperties.SetName(grid, DefinedNameUiPolicy.FormatPasteNamesRow(item));
        var values = new[] { item.Name, item.RefersTo };
        for (var i = 0; i < values.Length; i++)
        {
            var cell = new TextBlock
            {
                Text = values[i],
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
                Margin = new Thickness(2, 0, 6, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
            };
            AvaloniaGrid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        return grid;
    }

    private static string DescribePasteNamesListError(PasteNamesListError error) =>
        UiText.Get(DefinedNameUiPolicy.GetPasteNamesListErrorResourceKey(error, DefinedNameUiProfile.Avalonia));
}
