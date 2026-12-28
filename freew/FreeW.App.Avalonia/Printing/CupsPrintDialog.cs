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
        CancellationToken cancellationToken = default)
    {
        ComboBox? sides = null;
        var options = Options with
        {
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
            Sides = (sides?.SelectedItem as SidesChoice)?.Value ?? PrintSides.PrinterDefault
        };
    }

    private sealed record SidesChoice(PrintSides Value, string Label)
    {
        public override string ToString() => Label;
    }
}
