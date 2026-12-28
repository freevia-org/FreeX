using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;

namespace FreeW.App.Avalonia.Printing;

internal sealed partial class CupsPrintDialog : FreeWDialogWindow
{
    private static readonly AvaloniaPrintDialogOptions Options = new()
    {
        Width = 480,
        ChoiceMinWidth = 220,
        Collation = AvaloniaPrintDialogCollation.Selectable,
        ApplyCompactActionButtonChrome = true,
    };

    private CupsPrintDialog()
    {
    }

    public static async Task<PrintSelection?> ShowAsync(
        Window owner,
        PrinterDiscoveryResult discovery,
        PrintSelection? requested = null,
        IPlatformPrinterOptionsService? printerOptions = null,
        int? currentPage = null,
        bool canPrintSelection = false,
        CancellationToken cancellationToken = default)
    {
        ComboBox? sides = null;
        var overrides = new Dictionary<string, PrinterOptionSelection>(StringComparer.OrdinalIgnoreCase);
        if (requested?.PrinterOptions is { } initial)
            overrides[initial.PrinterName] = initial;
        var options = Options with
        {
            Text = CreateText(currentPage, canPrintSelection),
            CurrentPage = currentPage,
            CanPrintSelection = canPrintSelection,
            PageRangeKinds = PageKinds(currentPage, canPrintSelection),
            PageListLabel = UiText.Get("PrintDialog_ListLabel"),
            CreatePrinterAccessory = printerOptions is not null && discovery.IsAvailable ? (dialog, printer) =>
            {
                var button = new Button { Content = UiText.Get("PrintProperties_Button") };
                var loading = false;
                void Update() => button.IsEnabled = !loading && printer.SelectedItem is string;
                printer.SelectionChanged += (_, _) => Update();
                Update();
                button.Click += async (_, _) =>
                {
                    if (printer.SelectedItem is not string name) return;
                    loading = true;
                    Update();
                    button.Content = UiText.Get("PrintProperties_Loading");
                    try
                    {
                        PrinterOptionsResult result;
                        try { result = await printerOptions.GetOptionsAsync(name, cancellationToken); }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        { result = new PrinterOptionsResult(PrinterOptionsStatus.Failed, [], ex.Message); }
                        if (!dialog.IsVisible || cancellationToken.IsCancellationRequested) return;
                        var selection = await CupsPrinterPropertiesDialog.ShowAsync(dialog, name, result, overrides.GetValueOrDefault(name));
                        if (selection is not null)
                        {
                            if (selection.Values.Count == 0) overrides.Remove(name);
                            else overrides[name] = selection;
                        }
                    }
                    finally
                    {
                        loading = false;
                        button.Content = UiText.Get("PrintProperties_Button");
                        Update();
                    }
                };
                return button;
            } : null,
            CreateAdditionalContent = () =>
            {
                var choices = new[]
                {
                    new SidesChoice(PrintSides.PrinterDefault, UiText.Get("PrintSides_PrinterDefault")),
                    new SidesChoice(PrintSides.OneSided, UiText.Get("PrintSides_OneSided")),
                    new SidesChoice(PrintSides.TwoSidedLongEdge, UiText.Get("PrintSides_LongEdge")),
                    new SidesChoice(PrintSides.TwoSidedShortEdge, UiText.Get("PrintSides_ShortEdge"))
                };
                sides = new ComboBox
                {
                    ItemsSource = choices,
                    SelectedItem = choices.FirstOrDefault(choice => choice.Value == (requested?.Sides ?? PrintSides.PrinterDefault)) ?? choices[0],
                    MinWidth = 220,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                AutomationProperties.SetName(sides, UiText.Get("PrintSides_Label"));
                return new StackPanel
                {
                    Spacing = 4,
                    Children = { new TextBlock { Text = UiText.Get("PrintSides_Label") }, sides }
                };
            }
        };
        var selection = await AvaloniaPrintDialogWorkflow.ShowAsync(
            owner,
            discovery,
            static () => new CupsPrintDialog(),
            options,
            requested,
            cancellationToken);
        return selection is null ? null : selection with
        {
            Sides = (sides?.SelectedItem as SidesChoice)?.Value ?? PrintSides.PrinterDefault,
            PrinterOptions = selection.PrinterName is { } name ? overrides.GetValueOrDefault(name) : null
        };
    }

    private static AvaloniaPrintDialogText CreateText(int? currentPage, bool canPrintSelection) => new(
        UiText.Get("Print_Title"),
        UiText.Get("PrintDialog_Printer"),
        UiText.Get("PrintDialog_Copies"),
        UiText.Get("PrintDialog_Pages"),
        UiText.Get("PrintDialog_First"),
        UiText.Get("PrintDialog_Last"),
        UiText.Get("PrintDialog_Orientation"),
        UiText.Get("PrintDialog_Layout"),
        PageChoices(currentPage, canPrintSelection),
        [UiText.Get("PrintDialog_Document"), UiText.Get("PrintDialog_Portrait"), UiText.Get("PrintDialog_Landscape")],
        UiText.Get("PrintDialog_Collate"),
        UiText.Get("Print_Title"),
        UiText.Get("Common_CancelText"),
        new PrintDialogText(
            UiText.Get("PrintDialog_Ready"),
            UiText.Get("PrintDialog_Unavailable"),
            UiText.Get("PrintDialog_CopiesInvalid"),
            UiText.Get("PrintDialog_FirstInvalid"),
            UiText.Get("PrintDialog_LastInvalid"))
        { PageListInvalid = UiText.Get("PrintDialog_ListInvalid") });

    private static IReadOnlyList<PrintPageRangeKind> PageKinds(int? currentPage, bool canPrintSelection)
    {
        List<PrintPageRangeKind> kinds = [PrintPageRangeKind.All, PrintPageRangeKind.Single,
            PrintPageRangeKind.Range, PrintPageRangeKind.List];
        if (currentPage is > 0) kinds.Add(PrintPageRangeKind.Current);
        if (canPrintSelection) kinds.Add(PrintPageRangeKind.Selection);
        return kinds;
    }

    private static IReadOnlyList<string> PageChoices(int? currentPage, bool canPrintSelection)
    {
        List<string> choices = [UiText.Get("PrintDialog_All"), UiText.Get("PrintDialog_Single"),
            UiText.Get("PrintDialog_Range"), UiText.Get("PrintDialog_List")];
        if (currentPage is > 0)
            choices.Add(UiText.Format("PrintDialog_CurrentFormat", currentPage.Value));
        if (canPrintSelection)
            choices.Add(UiText.Get("PrintDialog_Selection"));
        return choices;
    }

    private sealed record SidesChoice(PrintSides Value, string Label)
    {
        public override string ToString() => Label;
    }
}
