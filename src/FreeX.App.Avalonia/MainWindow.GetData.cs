using System.IO;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using FreeX.App.Presentation.Import;
using FreeX.App.Presentation;
using FreeX.App.Services;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

using AvaloniaGrid = Avalonia.Controls.Grid;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // -------------------------------------------------------------------------------------------------------
    // GetData dialog chrome helpers
    // -------------------------------------------------------------------------------------------------------

    private static AvaloniaCompactDialogChromeStyle GetDataDialogChromeStyle => new(FormulaBarFontFamily);

    private static void ApplyGetDataButtonChrome(Button button, double minWidth = 80, bool isDefault = false)
        => AvaloniaCompactDialogChrome.ApplyButton(button, GetDataDialogChromeStyle, minWidth, isDefault);

    private static void ApplyGetDataTextBoxChrome(TextBox tb)
        => AvaloniaCompactDialogChrome.ApplyTextBox(tb, GetDataDialogChromeStyle);

    private static void ApplyGetDataComboBoxChrome(ComboBox cb)
        => AvaloniaCompactDialogChrome.ApplyComboBox(cb, GetDataDialogChromeStyle);

    private static void ApplyGetDataCheckBoxChrome(CheckBox cb)
    {
        StripContentMnemonic(cb);
        AvaloniaCompactDialogChrome.ApplyCheckBox(cb, GetDataDialogChromeStyle);
    }

    private static void ApplyGetDataRadioButtonChrome(RadioButton rb)
    {
        StripContentMnemonic(rb);
        AvaloniaCompactDialogChrome.ApplyRadioButton(rb, GetDataDialogChromeStyle);
    }

    // Keep the latest source and the other destinations in this workbook for Refresh All.
    private TextImportRefreshSource? _lastImportSource;
    private bool _isGetDataBusy;
    internal TextImportAccessStore ImportAccessStore { get; set; } = new();
    private readonly List<TextImportRefreshSource> _otherImportSources = [];

    private sealed record TextImportRefreshSource(
        WorkbookImportRefreshSource Target, ImportDataOptions Options, WorkbookFileAccessIdentity? AccessIdentity = null,
        WorksheetTextImportSource? Metadata = null);

    // The delimiter dropdown order. The index maps to a kind; "Custom" reveals the custom-character box.
    private static readonly IReadOnlyList<(ImportDelimiterKind Kind, string Key)> GetDataDelimiterChoices =
    [
        (ImportDelimiterKind.Detect, "GetData_DelimiterDetect"),
        (ImportDelimiterKind.Comma, "GetData_DelimiterComma"),
        (ImportDelimiterKind.Tab, "GetData_DelimiterTab"),
        (ImportDelimiterKind.Semicolon, "GetData_DelimiterSemicolon"),
        (ImportDelimiterKind.Space, "GetData_DelimiterSpace"),
        (ImportDelimiterKind.Pipe, "GetData_DelimiterPipe"),
        (ImportDelimiterKind.Custom, "GetData_DelimiterCustom"),
    ];

    private static readonly IReadOnlyList<(ImportEncodingKind Kind, string Key)> GetDataEncodingChoices =
    [
        (ImportEncodingKind.Detect, "GetData_EncodingDetect"),
        (ImportEncodingKind.Utf8, "GetData_EncodingUtf8"),
        (ImportEncodingKind.Utf16Le, "GetData_EncodingUtf16Le"),
        (ImportEncodingKind.Utf16Be, "GetData_EncodingUtf16Be"),
        (ImportEncodingKind.Windows1252, "GetData_EncodingWindows1252"),
        (ImportEncodingKind.Latin1, "GetData_EncodingLatin1"),
    ];

    /// <summary>Opens the Get Data ▸ From Text/CSV import dialog (Data-tab Get Data button / menu).</summary>
    private void GetDataFromText() => RunGuarded(ShowGetDataDialogAsync);

    /// <summary>
    /// The Get Data / From Text-CSV import dialog: Browse to a CSV/TSV/text file, choose the delimiter
    /// (auto-detect/comma/tab/semicolon/space/pipe/custom) and the encoding (auto-detect or an explicit
    /// code page), decide whether to load into the current sheet at the active cell or a new sheet, and
    /// confirm against a live preview. All non-UI decisions (delimiter/encoding resolution, byte decode,
    /// the split preview) run through the portable <see cref="ImportDataPlanner"/>; the parse reuses the
    /// existing delimited-text reader and the load applies via <see cref="ImportSheetCommand"/> on the
    /// shared session command path (undoable + recalc). External DB/web connectors are out of scope.
    /// </summary>
    private async Task ShowGetDataDialogAsync()
    {
        if (_isOpening || _isSaving || _isGetDataBusy || !TryCommitPendingFormulaEdit())
            return;

        if (!((IStorageProvider)StorageProvider).CanOpen)
        {
            ShowEditIssue(UiText.Get("GetData_ImportFailed"));
            return;
        }

        var dialog = new Window
        {
            Title = UiText.Get("GetData_DialogTitle"),
            Width = 600,
            Height = 560,
            MinWidth = 520,
            MinHeight = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, "GetDataDialog");

        var fileLabel = new TextBlock { Text = UiText.Get("GetData_FileLabel"), VerticalAlignment = VerticalAlignment.Center, FontSize = 12, FontFamily = FormulaBarFontFamily };
        var fileBox = new TextBox { IsReadOnly = true, MinWidth = 320 };
        ApplyGetDataTextBoxChrome(fileBox);
        AutomationProperties.SetAutomationId(fileBox, "GetDataFileBox");
        var browseButton = new Button { Content = UiText.Get("GetData_BrowseButton"), MinWidth = 90 };
        ApplyGetDataButtonChrome(browseButton, minWidth: 90);
        AutomationProperties.SetAutomationId(browseButton, "GetDataBrowseButton");

        var fileRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(fileLabel, Dock.Left);
        DockPanel.SetDock(browseButton, Dock.Right);
        fileLabel.Margin = new Thickness(0, 0, 8, 0);
        browseButton.Margin = new Thickness(8, 0, 0, 0);
        fileRow.Children.Add(fileLabel);
        fileRow.Children.Add(browseButton);
        fileRow.Children.Add(fileBox);

        var delimiterBox = new ComboBox
        {
            ItemsSource = GetDataDelimiterChoices.Select(c => UiText.Get(c.Key)).ToList(),
            SelectedIndex = 0,
            MinWidth = 220,
        };
        ApplyGetDataComboBoxChrome(delimiterBox);
        AutomationProperties.SetAutomationId(delimiterBox, "GetDataDelimiterBox");

        var customDelimiterBox = new TextBox { MaxLength = 1, Width = 48, IsVisible = false };
        ApplyGetDataTextBoxChrome(customDelimiterBox);
        AutomationProperties.SetAutomationId(customDelimiterBox, "GetDataCustomDelimiterBox");

        var encodingBox = new ComboBox
        {
            ItemsSource = GetDataEncodingChoices.Select(c => UiText.Get(c.Key)).ToList(),
            SelectedIndex = 0,
            MinWidth = 220,
        };
        ApplyGetDataComboBoxChrome(encodingBox);
        AutomationProperties.SetAutomationId(encodingBox, "GetDataEncodingBox");

        var treatConsecutiveBox = new CheckBox { Content = UiText.Get("GetData_TreatConsecutive") };
        ApplyGetDataCheckBoxChrome(treatConsecutiveBox);
        AutomationProperties.SetAutomationId(treatConsecutiveBox, "GetDataTreatConsecutiveBox");

        var currentSheetButton = new RadioButton
        {
            Content = UiText.Get("GetData_DestinationCurrentSheet"),
            GroupName = "GetDataDestination",
            IsChecked = true,
        };
        ApplyGetDataRadioButtonChrome(currentSheetButton);
        AutomationProperties.SetAutomationId(currentSheetButton, "GetDataCurrentSheetButton");
        var newSheetButton = new RadioButton
        {
            Content = UiText.Get("GetData_DestinationNewSheet"),
            GroupName = "GetDataDestination",
        };
        ApplyGetDataRadioButtonChrome(newSheetButton);
        AutomationProperties.SetAutomationId(newSheetButton, "GetDataNewSheetButton");

        var previewSummary = new TextBlock
        {
            Text = UiText.Get("GetData_PreviewEmpty"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 4),
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
        };
        AutomationProperties.SetAutomationId(previewSummary, "GetDataPreviewSummary");

        var previewHost = new ScrollViewer
        {
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            MinHeight = 160,
        };
        AutomationProperties.SetAutomationId(previewHost, "GetDataPreviewGrid");

        var warningText = new TextBlock
        {
            Foreground = Brushes.Firebrick,
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
            Margin = new Thickness(0, 4, 0, 0),
        };
        AutomationProperties.SetAutomationId(warningText, "GetDataWarningText");

        string? selectedPath = null;
        string? decodedText = null;
        byte[]? selectedBytes = null;
        WorkbookFileAccessIdentity? selectedIdentity = null;
        byte[]? xmlBytes = null;

        ImportDataOptions BuildOptions()
        {
            var delimiterKind = GetDataDelimiterChoices[Math.Max(0, delimiterBox.SelectedIndex)].Kind;
            var encodingKind = GetDataEncodingChoices[Math.Max(0, encodingBox.SelectedIndex)].Kind;
            char? custom = delimiterKind == ImportDelimiterKind.Custom &&
                !string.IsNullOrEmpty(customDelimiterBox.Text)
                ? customDelimiterBox.Text![0]
                : null;
            return new ImportDataOptions
            {
                Delimiter = delimiterKind,
                CustomDelimiter = custom,
                Encoding = encodingKind,
                TreatConsecutiveDelimitersAsOne = treatConsecutiveBox.IsChecked == true,
                Destination = newSheetButton.IsChecked == true
                    ? ImportDestinationKind.NewSheet
                    : ImportDestinationKind.CurrentSheet,
            };
        }

        void RefreshPreview()
        {
            var isXml = xmlBytes is not null;
            delimiterBox.IsEnabled = encodingBox.IsEnabled = treatConsecutiveBox.IsEnabled = !isXml;
            if (isXml)
            {
                try
                {
                    using var stream = new MemoryStream(xmlBytes!);
                    var workbook = new SpreadsheetXmlFileAdapter().Load(stream);
                    var used = workbook.Sheets.FirstOrDefault()?.GetUsedRange();
                    var rows = new List<IReadOnlyList<string>>();
                    if (used is { } range)
                    {
                        var sheet = workbook.Sheets[0];
                        for (uint r = 0; r < Math.Min(range.RowCount, 30u); r++)
                        {
                            var row = new List<string>();
                            for (uint c = 0; c < Math.Min(range.ColCount, 100u); c++)
                                row.Add(SpreadsheetDisplayFormatter.FormatCellValue(sheet.GetValue(range.Start.Row + r, range.Start.Col + c)));
                            rows.Add(row);
                        }
                    }
                    previewSummary.Text = UiText.Format("GetData_ImportedStatus", Path.GetFileName(selectedPath), used?.RowCount ?? 0, used?.ColCount ?? 0);
                    previewHost.Content = BuildGetDataPreviewGrid(new ImportDataPreview(
                        (int)Math.Min(used?.ColCount ?? 0, 100u), rows, ',', "xml", (int)(used?.RowCount ?? 0)));
                    warningText.IsVisible = false;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.Xml.XmlException)
                {
                    previewHost.Content = null;
                    warningText.Text = UiText.Format("GetData_ImportFailed", ex.Message);
                    warningText.IsVisible = true;
                }
                customDelimiterBox.IsVisible = false;
                return;
            }
            customDelimiterBox.IsVisible =
                GetDataDelimiterChoices[Math.Max(0, delimiterBox.SelectedIndex)].Kind == ImportDelimiterKind.Custom;

            if (decodedText is null)
            {
                previewSummary.Text = UiText.Get("GetData_PreviewEmpty");
                previewHost.Content = null;
                return;
            }

            var options = BuildOptions();
            var preview = ImportDataPlanner.PreviewText(decodedText, options, sampleRowLimit: 30);
            previewSummary.Text = UiText.Format(
                "GetData_PreviewSummary",
                DescribeDelimiter(preview.Delimiter),
                preview.EncodingName,
                preview.TotalRowCount,
                preview.ColumnCount);
            previewHost.Content = BuildGetDataPreviewGrid(preview);
        }

        async Task BrowseAsync()
        {
            var pickerPlan = ImportDataFilePickerPlanner.BuildImportOpenPickerPlan(UiText.Get("GetData_FileTypeName"), _session.FileAdapters);
            using var pickedFile = await AvaloniaFilePickerService.PickSingleOpenFileWithLocalPathAsync(
                StorageProvider,
                AvaloniaFilePickerOpenRequest.FromDescriptors(
                    UiText.Get("GetData_FilePickerTitle"),
                    pickerPlan.FileTypes));

            if (pickedFile is null)
                return;

            var path = pickedFile.LocalPath;
            if (string.IsNullOrEmpty(path))
            {
                warningText.Text = UiText.Format("GetData_ReadError", pickedFile.Name);
                warningText.IsVisible = true;
                return;
            }

            var readResult = await FileByteReadWorkflow.ReadStreamAsync(pickedFile.StorageFile.OpenReadAsync);
            if (readResult.Outcome == FileByteReadOutcome.Canceled)
                return;
            if (!readResult.IsReadable)
            {
                warningText.Text = UiText.Format("GetData_ReadError", readResult.FailureMessage);
                warningText.IsVisible = true;
                return;
            }

            var identity = await _workbookFileAccessService.CreateIdentityAsync(path, pickedFile.StorageFile);
            selectedPath = path;
            selectedBytes = readResult.Bytes;
            selectedIdentity = identity;
            fileBox.Text = path;
            xmlBytes = IsSpreadsheetXmlSource(path) ? readResult.Bytes : null;
            var encodingKind = GetDataEncodingChoices[Math.Max(0, encodingBox.SelectedIndex)].Kind;
            decodedText = ImportDataPlanner.DecodeBytes(readResult.Bytes, encodingKind);
            warningText.IsVisible = false;
            RefreshPreview();
        }

        // Keep the preview and import on the same snapshot selected by the file picker.
        void ReDecode()
        {
            if (selectedBytes is not null)
            {
                var encodingKind = GetDataEncodingChoices[Math.Max(0, encodingBox.SelectedIndex)].Kind;
                decodedText = ImportDataPlanner.DecodeBytes(selectedBytes, encodingKind);
            }

            RefreshPreview();
        }

        browseButton.Click += (_, _) => RunGuarded(BrowseAsync);
        delimiterBox.SelectionChanged += (_, _) => RefreshPreview();
        customDelimiterBox.TextChanged += (_, _) => RefreshPreview();
        treatConsecutiveBox.IsCheckedChanged += (_, _) => RefreshPreview();
        encodingBox.SelectionChanged += (_, _) => ReDecode();

        var loadButton = new Button { Content = UiText.Get("GetData_LoadButton"), IsDefault = true, MinWidth = 90 };
        ApplyGetDataButtonChrome(loadButton, minWidth: 90, isDefault: true);
        AutomationProperties.SetAutomationId(loadButton, "GetDataLoadButton");
        var cancelButton = new Button { Content = UiText.Get("GetData_CancelButton"), IsCancel = true, MinWidth = 90 };
        ApplyGetDataButtonChrome(cancelButton, minWidth: 90);
        AutomationProperties.SetAutomationId(cancelButton, "GetDataCancelButton");

        loadButton.Click += (_, _) => RunGuarded(async () =>
        {
            if (_isGetDataBusy)
                return;
            if (selectedPath is null || decodedText is null)
            {
                warningText.Text = UiText.Get("GetData_NoFileSelected");
                warningText.IsVisible = true;
                return;
            }

            var path = selectedPath;
            var text = decodedText;
            var bytes = xmlBytes;
            var identity = selectedIdentity;
            var options = BuildOptions();
            using var cancellation = new CancellationTokenSource();
            void CancelOnClose(object? sender, EventArgs args) => cancellation.Cancel();
            dialog.Closed += CancelOnClose;
            _isGetDataBusy = true;
            loadButton.IsEnabled = browseButton.IsEnabled = false;
            delimiterBox.IsEnabled = customDelimiterBox.IsEnabled = encodingBox.IsEnabled = false;
            treatConsecutiveBox.IsEnabled = currentSheetButton.IsEnabled = newSheetButton.IsEnabled = false;
            try
            {
                var (imported, error) = await ImportGetDataSnapshotAsync(path, bytes, text, options,
                    () => !cancellation.IsCancellationRequested, cancellationToken: cancellation.Token);
                if (cancellation.IsCancellationRequested)
                    return;
                if (!imported)
                {
                    warningText.Text = error ?? UiText.Get("GetData_ImportFailed");
                    warningText.IsVisible = true;
                    return;
                }

                if (_lastImportSource is { } source)
                {
                    _lastImportSource = source with { AccessIdentity = identity };
                    if (OperatingSystem.IsMacOS())
                        if (source.Metadata?.LocalAccessId is { } accessId)
                            ImportAccessStore.Remember(accessId, identity);
                }
                dialog.Close();
            }
            finally
            {
                dialog.Closed -= CancelOnClose;
                _isGetDataBusy = false;
                loadButton.IsEnabled = browseButton.IsEnabled = true;
                delimiterBox.IsEnabled = customDelimiterBox.IsEnabled = encodingBox.IsEnabled = true;
                treatConsecutiveBox.IsEnabled = currentSheetButton.IsEnabled = newSheetButton.IsEnabled = true;
            }
        });
        cancelButton.Click += (_, _) => dialog.Close();

        var optionsGrid = new AvaloniaGrid { Margin = new Thickness(0, 0, 0, 8) };
        optionsGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        optionsGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (var i = 0; i < 4; i++)
            optionsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        void AddOptionRow(int row, string headerKey, Control control)
        {
            var header = new TextBlock
            {
                Text = UiText.Get(headerKey),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 12, 4),
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
            };
            AvaloniaGrid.SetRow(header, row);
            AvaloniaGrid.SetColumn(header, 0);
            AvaloniaGrid.SetRow(control, row);
            AvaloniaGrid.SetColumn(control, 1);
            control.Margin = new Thickness(0, 4, 0, 4);
            optionsGrid.Children.Add(header);
            optionsGrid.Children.Add(control);
        }

        var delimiterPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        delimiterPanel.Children.Add(delimiterBox);
        delimiterPanel.Children.Add(customDelimiterBox);

        var destinationPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        destinationPanel.Children.Add(currentSheetButton);
        destinationPanel.Children.Add(newSheetButton);

        AddOptionRow(0, "GetData_DelimiterHeader", delimiterPanel);
        AddOptionRow(1, "GetData_EncodingHeader", encodingBox);
        AddOptionRow(2, "GetData_DestinationHeader", destinationPanel);
        AddOptionRow(3, "GetData_PreviewHeader", treatConsecutiveBox);

        var buttonRow = AvaloniaCompactDialogChrome.CreateActionRow([loadButton, cancelButton], new Thickness(0, 8, 0, 0));

        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(fileRow, Dock.Top);
        DockPanel.SetDock(optionsGrid, Dock.Top);
        DockPanel.SetDock(previewSummary, Dock.Top);
        DockPanel.SetDock(warningText, Dock.Bottom);
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        root.Children.Add(fileRow);
        root.Children.Add(optionsGrid);
        root.Children.Add(previewSummary);
        root.Children.Add(buttonRow);
        root.Children.Add(warningText);
        root.Children.Add(previewHost);

        dialog.Content = root;
        RefreshPreview();
        await dialog.ShowDialog(this);
    }

    // Parsing uses a detached workbook. Apply only on the UI thread after checking that the
    // workbook, destination and source are still current.
    internal async Task<(bool Applied, string? Error)> ImportGetDataSnapshotAsync(
        string filePath, byte[]? xmlBytes, string? decodedText, ImportDataOptions options,
        Func<bool> isCurrent, WorkbookImportRefreshSource? refreshTarget = null,
        CancellationToken cancellationToken = default)
    {
        var session = _session;
        var destination = session.SelectedRange.Start;
        bool IsCurrent() => !cancellationToken.IsCancellationRequested && !_isOpening && !_isSaving &&
            ReferenceEquals(_session, session) && isCurrent() &&
            (refreshTarget is not null ? refreshTarget.CanRefresh(session.Workbook) : session.SelectedRange.Start == destination);

        if (!IsCurrent())
            return (false, null);

        GetDataSnapshotParser.ParsedGetData parsed;
        try
        {
            parsed = await GetDataSnapshotParser.ParseAsync(xmlBytes, decodedText, options, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.Xml.XmlException)
        {
            return (false, UiText.Format("GetData_ImportFailed", ex.Message));
        }

        if (!IsCurrent() || !TryCommitPendingFormulaEdit() || !IsCurrent())
            return (false, null);
        var applied = ApplyImportedData(filePath, parsed.Workbook, parsed.Adapter, options, out var error, refreshTarget);
        return (applied, error);
    }

    // Synchronous entry points also support callers that already own a synchronous import transaction.
    private bool TryImportFromText(
        string filePath, string decodedText, ImportDataOptions options, out string? error,
        WorkbookImportRefreshSource? refreshTarget = null) =>
        TryImportSnapshot(filePath, null, decodedText, options, out error, refreshTarget);

    private bool TryImportFromXml(
        string filePath, byte[] bytes, ImportDataOptions options, out string? error,
        WorkbookImportRefreshSource? refreshTarget = null) =>
        TryImportSnapshot(filePath, bytes, null, options, out error, refreshTarget);

    private bool TryImportSnapshot(
        string filePath, byte[]? xmlBytes, string? decodedText, ImportDataOptions options,
        out string? error, WorkbookImportRefreshSource? refreshTarget)
    {
        error = null;
        if (refreshTarget is not null && !refreshTarget.CanRefresh(_session.Workbook))
        {
            error = UiText.Get("GetData_RefreshNoSource");
            return false;
        }
        GetDataSnapshotParser.ParsedGetData parsed;
        try
        {
            parsed = GetDataSnapshotParser.Parse(xmlBytes, decodedText, options);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.Xml.XmlException)
        {
            error = UiText.Format("GetData_ImportFailed", ex.Message);
            return false;
        }
        return ApplyImportedData(filePath, parsed.Workbook, parsed.Adapter, options, out error, refreshTarget);
    }

    private bool ApplyImportedData(
        string filePath, Workbook imported, IFileAdapter adapter, ImportDataOptions options, out string? error,
        WorkbookImportRefreshSource? refreshTarget)
    {
        error = null;
        var workbook = _session.Workbook;
        if (refreshTarget is not null && !refreshTarget.CanRefresh(workbook))
        {
            error = UiText.Get("GetData_RefreshNoSource");
            return false;
        }
        if (imported.Sheets.Count == 0 || (refreshTarget is null && imported.Sheets[0].GetUsedRange() is null))
        {
            error = UiText.Get("GetData_EmptyFile");
            return false;
        }

        var sourceSheet = imported.Sheets[0];
        var resolvedDestination = options.Destination;

        CellAddress destination;
        if (refreshTarget is not null)
        {
            destination = refreshTarget.Anchor;
        }
        else
        {
            if (resolvedDestination == ImportDestinationKind.NewSheet)
            {
                var addResult = _session.AddSheet();
                if (!addResult.Success)
                {
                    error = addResult.ErrorMessage ?? UiText.Get("GetData_ImportFailed");
                    return false;
                }
            }

            var targetSheetId = _session.ActiveSheet.Id;
            destination = resolvedDestination == ImportDestinationKind.NewSheet
                ? new CellAddress(targetSheetId, 1, 1)
                : _session.SelectedRange.Start;
        }

        SynchronizeImportSources(workbook);
        var used = sourceSheet.GetUsedRange();
        var rowCount = used?.End.Row ?? 0;
        var colCount = used?.End.Col ?? 0;
        var previousAccessId = refreshTarget is null ? null : EnumerateImportSources()
            .FirstOrDefault(source => ReferenceEquals(source.Target, refreshTarget))?.Metadata?.LocalAccessId;
        var metadata = new WorksheetTextImportSource(destination.Row, destination.Col, filePath,
            options.Delimiter.ToString(), options.Encoding.ToString(), options.CustomDelimiter,
            options.TreatConsecutiveDelimitersAsOne, options.TextQualifier,
            options.DecimalSeparator, options.ThousandsSeparator, rowCount, colCount)
        {
            LocalAccessId = previousAccessId ?? (OperatingSystem.IsMacOS() ? Guid.NewGuid() : null)
        };
        // Let the import command clear cells left over from a larger prior result at this anchor.
        var priorTarget = refreshTarget ?? EnumerateImportSources()
            .FirstOrDefault(source => source.Target.CanRefresh(workbook) && source.Target.Anchor == destination)?.Target;
        var previousExtent = priorTarget?.PreviousExtentFor(workbook.Id, destination);
        var importResult = WorkbookImportWorkflow.ApplyImportedWorkbookEdit(
            imported,
            destination.Sheet,
            destination,
            command => _session.ExecuteImportCommand(command,
                new SetWorksheetTextImportSourceCommand(destination.Sheet, metadata), preserveSelection: refreshTarget is not null),
            previousExtent,
            preserveSourceOrigin: true);
        if (!importResult.Succeeded)
        {
            error = importResult.CellEditResult?.ErrorMessage ?? UiText.Get("GetData_ImportFailed");
            return false;
        }

        if (refreshTarget is null)
            _session.SelectCell(destination);
        // CSV positions are relative to A1, including leading empty rows and columns.
        var previousSource = refreshTarget is null ? null : EnumerateImportSources()
            .FirstOrDefault(source => ReferenceEquals(source.Target, refreshTarget));
        var updatedSource = new TextImportRefreshSource(
            new WorkbookImportRefreshSource(
                workbook.Id, filePath, Path.GetExtension(filePath), adapter, adapter.FormatName, destination, rowCount, colCount),
            options,
            previousSource?.AccessIdentity, metadata);
        if (refreshTarget is null)
        {
            _otherImportSources.RemoveAll(source => !source.Target.CanRefresh(workbook) || source.Target.Anchor == destination);
            if (_lastImportSource is { } last && last.Target.CanRefresh(workbook) && last.Target.Anchor != destination)
                _otherImportSources.Add(last);
            _lastImportSource = updatedSource;
        }
        else if (ReferenceEquals(_lastImportSource?.Target, refreshTarget))
        {
            _lastImportSource = updatedSource;
        }
        else
        {
            var index = _otherImportSources.FindIndex(source => ReferenceEquals(source.Target, refreshTarget));
            if (index >= 0)
                _otherImportSources[index] = updatedSource;
        }

        if (OperatingSystem.IsMacOS() && metadata.LocalAccessId is { } accessId && updatedSource.AccessIdentity is { } identity)
            ImportAccessStore.Remember(accessId, identity);

        RefreshShell(UiText.Format(
            "GetData_ImportedStatus",
            System.IO.Path.GetFileName(filePath),
            rowCount,
            colCount));
        return true;
    }

    // Restore saved sources lazily. Keeping matching instances also preserves in-flight
    // refresh checks and any access identity granted during this session.
    private void SynchronizeImportSources(Workbook workbook)
    {
        var cached = EnumerateImportSources().ToArray();
        var restored = new List<TextImportRefreshSource>();
        foreach (var sheet in workbook.Sheets)
        foreach (var metadata in sheet.TextImportSources.Where(item => item.IsValid))
        {
            if (!Enum.TryParse<ImportDelimiterKind>(metadata.Delimiter, out var delimiter) || !Enum.IsDefined(delimiter)
                || !Enum.TryParse<ImportEncodingKind>(metadata.Encoding, out var encoding) || !Enum.IsDefined(encoding))
                continue;
            var anchor = new CellAddress(sheet.Id, metadata.Row, metadata.Col);
            var match = cached.FirstOrDefault(source => source.Target.WorkbookId == workbook.Id
                && source.Target.Anchor == anchor && source.Metadata == metadata);
            if (match is not null)
            {
                restored.Add(match);
                continue;
            }
            var options = new ImportDataOptions
            {
                Delimiter = delimiter, Encoding = encoding, CustomDelimiter = metadata.CustomDelimiter,
                TreatConsecutiveDelimitersAsOne = metadata.TreatConsecutiveDelimitersAsOne,
                TextQualifier = metadata.TextQualifier, DecimalSeparator = metadata.DecimalSeparator,
                ThousandsSeparator = metadata.ThousandsSeparator
            };
            IFileAdapter adapter = IsSpreadsheetXmlSource(metadata.FilePath)
                ? new SpreadsheetXmlFileAdapter()
                : new DelimitedTextFileAdapter(".csv", "Text", ',', false, false);
            var target = new WorkbookImportRefreshSource(workbook.Id, metadata.FilePath,
                Path.GetExtension(metadata.FilePath), adapter, adapter.FormatName, anchor, metadata.RowCount, metadata.ColCount);
            var access = OperatingSystem.IsMacOS() ? ImportAccessStore.Find(metadata.LocalAccessId, metadata.FilePath) : null;
            restored.Add(new TextImportRefreshSource(target, options, access, metadata));
        }
        _lastImportSource = restored.LastOrDefault();
        _otherImportSources.Clear();
        _otherImportSources.AddRange(restored.Take(Math.Max(0, restored.Count - 1)));
    }

    private IEnumerable<TextImportRefreshSource> EnumerateImportSources()
    {
        foreach (var source in _otherImportSources)
            yield return source;
        if (_lastImportSource is { } last)
            yield return last;
    }

    private static bool IsSpreadsheetXmlSource(string path) =>
        string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase);

    private async Task RunGetDataExclusiveAsync(Func<Task> operation)
    {
        if (_isGetDataBusy)
            return;
        _isGetDataBusy = true;
        try
        {
            await operation();
        }
        finally
        {
            _isGetDataBusy = false;
        }
    }

    /// <summary>Refreshes each file-backed import in the current workbook.</summary>
    private Task RefreshImportedDataAsync() => RunGetDataExclusiveAsync(RefreshImportedDataCoreAsync);

    private async Task RefreshImportedDataCoreAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var session = _session;
        SynchronizeImportSources(session.Workbook);
        var sources = EnumerateImportSources().Where(source => source.Target.CanRefresh(session.Workbook)).ToArray();
        if (sources.Length == 0)
        {
            if (!RefreshPivotsAfterImports(session))
                RefreshShell(UiText.Get("GetData_RefreshNoSource"));
            return;
        }

        foreach (var source in sources)
        {
            if (!ReferenceEquals(_session, session))
                return;
            using var access = await _workbookFileAccessService.BeginAccessAsync(StorageProvider, source.AccessIdentity);
            await RefreshImportSourceAsync(session, source, static path => FileByteReadWorkflow.ReadLocalPathAsync(path),
                OperatingSystem.IsMacOS() ? ReauthorizeImportSourceAsync : null);
        }

        RefreshPivotsAfterImports(session);
    }

    // Pivot sources may be populated by the imports above. Refresh them only after
    // all import writes have completed, and never against a replacement workbook.
    private bool RefreshPivotsAfterImports(WorkbookSession session)
    {
        if (!ReferenceEquals(_session, session) || _isOpening || _isSaving)
            return false;
        return PivotApplication.PlanRefreshAll() is { } plan && ApplyPivotApplicationPlan(plan, preserveSelection: true);
    }

    internal Task RefreshImportedDataFromPathAsync(
        Func<string, Task<FileByteReadResult>> readSourceAsync,
        Func<string, Task<(FileByteReadResult Read, WorkbookFileAccessIdentity Identity)?>>? reauthorize = null) =>
        RunGetDataExclusiveAsync(() => RefreshImportedDataFromPathCoreAsync(readSourceAsync, reauthorize));

    private async Task RefreshImportedDataFromPathCoreAsync(
        Func<string, Task<FileByteReadResult>> readSourceAsync,
        Func<string, Task<(FileByteReadResult Read, WorkbookFileAccessIdentity Identity)?>>? reauthorize)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var session = _session;
        SynchronizeImportSources(session.Workbook);
        var sources = EnumerateImportSources().Where(source => source.Target.CanRefresh(session.Workbook)).ToArray();
        foreach (var source in sources)
        {
            if (!ReferenceEquals(_session, session))
                return;
            await RefreshImportSourceAsync(session, source, readSourceAsync, reauthorize);
        }

        if (!RefreshPivotsAfterImports(session) && sources.Length == 0 && ReferenceEquals(_session, session))
            RefreshShell(UiText.Get("GetData_RefreshNoSource"));
    }

    private async Task RefreshImportSourceAsync(
        WorkbookSession session, TextImportRefreshSource source, Func<string, Task<FileByteReadResult>> readSourceAsync,
        Func<string, Task<(FileByteReadResult Read, WorkbookFileAccessIdentity Identity)?>>? reauthorize = null)
    {
        bool IsCurrent() => !_isOpening && !_isSaving && ReferenceEquals(_session, session)
            && EnumerateImportSources().Any(candidate => ReferenceEquals(candidate, source))
            && source.Target.CanRefresh(session.Workbook);

        if (!IsCurrent())
            return;

        var readResult = await readSourceAsync(source.Target.FilePath);
        // A workbook swap, replacement import, or sheet deletion can invalidate this refresh.
        if (!IsCurrent())
            return;

        if (readResult.Outcome == FileByteReadOutcome.Canceled)
            return;
        if (!readResult.IsReadable && reauthorize is not null)
        {
            var renewed = await reauthorize(source.Target.FilePath);
            if (!IsCurrent() || renewed is null)
                return;
            if (!PlatformPathIdentityComparer.Current.Equals(source.Target.FilePath, renewed.Value.Identity.LocalPath))
            {
                ShowEditIssue(UiText.Get("GetData_ReauthorizePathMismatch"));
                return;
            }
            if (renewed.Value.Read.IsReadable)
            {
                readResult = renewed.Value.Read;
                var updated = source with { AccessIdentity = renewed.Value.Identity };
                if (ReferenceEquals(_lastImportSource, source))
                    _lastImportSource = updated;
                else
                {
                    var index = _otherImportSources.FindIndex(item => ReferenceEquals(item, source));
                    if (index >= 0)
                        _otherImportSources[index] = updated;
                }
                source = updated;
            }
            else
                readResult = renewed.Value.Read;
        }
        if (!readResult.IsReadable)
        {
            ShowEditIssue(UiText.Format("GetData_ReadError", readResult.FailureMessage));
            return;
        }

        var isXml = source.Target.Adapter is SpreadsheetXmlFileAdapter;
        var decoded = isXml ? null : await Task.Run(() => ImportDataPlanner.DecodeBytes(readResult.Bytes, source.Options.Encoding));
        if (!IsCurrent())
            return;
        var (imported, error) = await ImportGetDataSnapshotAsync(source.Target.FilePath,
            isXml ? readResult.Bytes : null, decoded, source.Options, IsCurrent, source.Target);
        if (!IsCurrent() && !imported)
            return;
        if (!imported)
        {
            ShowEditIssue(error ?? UiText.Get("GetData_ImportFailed"));
            return;
        }

        RefreshShell(UiText.Format("GetData_RefreshedStatus", System.IO.Path.GetFileName(source.Target.FilePath)));
    }

    private async Task<(FileByteReadResult Read, WorkbookFileAccessIdentity Identity)?> ReauthorizeImportSourceAsync(string path)
    {
        var pickerPlan = ImportDataFilePickerPlanner.BuildImportOpenPickerPlan(UiText.Get("GetData_FileTypeName"), _session.FileAdapters);
        using var picked = await AvaloniaFilePickerService.PickSingleOpenFileWithLocalPathAsync(
            StorageProvider, AvaloniaFilePickerOpenRequest.FromDescriptors(
                UiText.Format("GetData_ReauthorizeTitle", Path.GetFileName(path)), pickerPlan.FileTypes));
        if (picked?.LocalPath is not { } pickedPath)
            return null;
        if (!PlatformPathIdentityComparer.Current.Equals(path, pickedPath))
        {
            ShowEditIssue(UiText.Get("GetData_ReauthorizePathMismatch"));
            return null;
        }
        var identity = await _workbookFileAccessService.CreateIdentityAsync(path, picked.StorageFile);
        var read = await FileByteReadWorkflow.ReadStreamAsync(picked.StorageFile.OpenReadAsync);
        return (read, identity);
    }

    /// <summary>Maps a resolved delimiter character to a readable label for the preview summary.</summary>
    private static string DescribeDelimiter(char delimiter) => delimiter switch
    {
        '\t' => UiText.Get("GetData_DelimiterTabGlyph"),
        ' ' => UiText.Get("GetData_DelimiterSpaceGlyph"),
        _ => delimiter.ToString(),
    };

    /// <summary>Builds the read-only preview table: a header row of column numbers and one row per sample.</summary>
    private static Control BuildGetDataPreviewGrid(ImportDataPreview preview)
    {
        var grid = new AvaloniaGrid { Margin = new Thickness(1) };
        var columnCount = Math.Max(1, preview.ColumnCount);
        for (var c = 0; c < columnCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var r = 0; r < preview.SampleRows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (var c = 0; c < columnCount; c++)
        {
            var header = MakeGetDataPreviewCell((c + 1).ToString(), isHeader: true);
            AvaloniaGrid.SetRow(header, 0);
            AvaloniaGrid.SetColumn(header, c);
            grid.Children.Add(header);
        }

        for (var r = 0; r < preview.SampleRows.Count; r++)
        {
            var fields = preview.SampleRows[r];
            for (var c = 0; c < columnCount; c++)
            {
                var text = c < fields.Count ? fields[c] : string.Empty;
                var cell = MakeGetDataPreviewCell(text, isHeader: false);
                AvaloniaGrid.SetRow(cell, r + 1);
                AvaloniaGrid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return grid;
    }

    private static Border MakeGetDataPreviewCell(string text, bool isHeader) => new()
    {
        BorderBrush = Brushes.Gainsboro,
        BorderThickness = new Thickness(0.5),
        Padding = new Thickness(6, 2, 6, 2),
        Background = isHeader ? Brushes.WhiteSmoke : Brushes.Transparent,
        Child = new TextBlock
        {
            Text = text,
            FontWeight = isHeader ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 200,
        },
    };
}
