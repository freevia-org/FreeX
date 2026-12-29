using Avalonia.Controls;
using Avalonia.Layout;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Avalonia;
using FreeP.App.Avalonia;
using FreeP.App.Compositor;

namespace FreeP.App.Avalonia.Printing;

/// <summary>
/// FreeP adapter for the shared portable print surface. Presentation-specific layout context and
/// automation identifiers stay here; document planning and queue submission remain upstream.
/// </summary>
internal sealed class CupsPrintDialog : FreePDialogWindow
{
    private static readonly AvaloniaPrintDialogAutomationIds AutomationIds = new(
        Printer: "FreePPortablePrinterPicker",
        Copies: "FreePPortablePrintCopies",
        PageRange: "FreePPortablePrintPageRange",
        Orientation: "FreePPortablePrintOrientation",
        Collation: "FreePPortablePrintCollation",
        Submit: "FreePPortablePrintSubmit");

    private CupsPrintDialog()
    {
    }

    public static Task<PrintSelection?> ShowAsync(
        Window owner,
        PrinterDiscoveryResult discovery,
        PrintSelection? requested = null,
        string? layoutSummary = null,
        CancellationToken cancellationToken = default) =>
        ShowWithPageOptionsAsync(owner, discovery, requested, layoutSummary, cancellationToken);

    private static async Task<PrintSelection?> ShowWithPageOptionsAsync(Window owner,
        PrinterDiscoveryResult discovery, PrintSelection? requested, string? layoutSummary,
        CancellationToken cancellationToken)
    {
        static string Text(string suffix) => PresentationShellTextCatalog.PrintDialogText("Print_Dialog_" + suffix);
        var papers = new List<(string Label, PrintPaperSize? Size)>
        {
            (Text("DocumentPaper"), null),
            ("A4", new(595.276, 841.89)),
            ("Letter", new(612, 792))
        };
        if (requested?.Paper is { } custom && !papers.Any(p => p.Size == custom))
            papers.Add(($"{custom.WidthPoints} x {custom.HeightPoints} pt", custom));
        var paper = new ComboBox
        {
            ItemsSource = papers.Select(p => p.Label).ToArray(),
            SelectedIndex = Math.Max(0, papers.FindIndex(p => p.Size == requested?.Paper)),
            MinWidth = 240
        };
        var scaling = new ComboBox
        {
            ItemsSource = new[] { Text("FitPaper"), Text("ActualSize") },
            SelectedIndex = requested?.Scaling == PrintPageScaling.ActualSize ? 1 : 0,
            MinWidth = 240
        };
        var selection = await AvaloniaPrintDialogWorkflow.ShowAsync(
            owner,
            discovery,
            static () => new CupsPrintDialog(),
            new AvaloniaPrintDialogOptions
            {
                Width = 500,
                ChoiceMinWidth = 240,
                LayoutSummary = layoutSummary,
                AutomationIds = AutomationIds,
                PageRangeKinds = [PrintPageRangeKind.All, PrintPageRangeKind.Range, PrintPageRangeKind.List],
                ShowOrientation = true,
                CreateAdditionalContent = () => new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = Text("PaperLabel") }, paper,
                        new TextBlock { Text = Text("ScalingLabel") }, scaling
                    }
                },
                Collation = AvaloniaPrintDialogCollation.Selectable,
                ApplyCompactActionButtonChrome = true,
                Text = BuildText(),
            },
            requested,
            cancellationToken);
        return selection is null ? null : selection with
        {
            Paper = papers[Math.Clamp(paper.SelectedIndex, 0, papers.Count - 1)].Size,
            Scaling = scaling.SelectedIndex == 1 ? PrintPageScaling.ActualSize : PrintPageScaling.Fit
        };
    }

    private static AvaloniaPrintDialogText BuildText()
    {
        static string Text(string suffix) => PresentationShellTextCatalog.PrintDialogText("Print_Dialog_" + suffix);

        return new AvaloniaPrintDialogText(
            Text("Title"),
            Text("PrinterLabel"),
            Text("CopiesLabel"),
            Text("PagesLabel"),
            Text("FirstPageLabel"),
            Text("LastPageLabel"),
            Text("OrientationLabel"),
            Text("LayoutLabel"),
            [Text("AllPages")],
            [Text("DocumentOrientation"), Text("PortraitOrientation"), Text("LandscapeOrientation")],
            Text("CollateCopies"),
            Text("Submit"),
            Text("Cancel"),
            new PrintDialogText(
                Text("ReadyStatus"),
                Text("UnavailableStatus"),
                Text("CopiesOutOfRange"),
                Text("FirstPageInvalid"),
                Text("LastPageBeforeFirstPage")));
    }
}
