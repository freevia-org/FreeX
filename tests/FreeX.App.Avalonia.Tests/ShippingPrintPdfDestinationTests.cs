extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Platform;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping print destinations with controlled discovery and storage; never CUPS.
/// A queue deliberately has the localized PDF label, so choosing PDF cannot rely on its text.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingPrintPdfDestinationTests
{
    [Theory]
    [InlineData("en-US", "preview")]
    [InlineData("fr-FR", "preview")]
    [InlineData("en-US", "backstage")]
    [InlineData("fr-FR", "backstage")]
    [InlineData("en-US", "dialog")]
    [InlineData("fr-FR", "dialog")]
    public Task AvailableQueues_KeepDistinctPdfDestination_AndCancelNeverSubmitsPrinter(string culture, string surface)
    {
        var print = new ControlledPrintService();
        var storage = new ControlledStorage();
        return Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var before = fixture.Capture();
            // Culture is established inside Run, before the controlled discovery request.
            print.QueueName = PdfLabel;
            Window? modal = null;
            Task? opener = null;
            Control root = owner;
            try
            {
                if (surface == "backstage")
                {
                    Invoke(owner, "ShowBackstagePrintPane", []);
                    await Fixture.DrainAsync();
                }
                else
                {
                    opener = (Task)Invoke(owner, surface == "preview" ? "ShowPrintPreviewDialogAsync" : "ShowPrintDialogAsync",
                        surface == "preview" ? [null, null, null] : [])!;
                    await Fixture.DrainAsync();
                    modal = owner.OwnedWindows.Should().ContainSingle().Which;
                    root = modal;
                }
                await UntilAsync(() => print.DiscoverCalls > 0);
                var selector = Fixture.Find<ComboBox>(root, surface == "dialog" ? "PrintPrinterComboBox" : "PrintPreviewSettingsPrinter");
                await UntilAsync(() => selector.Items.Cast<object>().Any(item => item is string name && name == print.QueueName));
                var choices = selector.Items.Cast<object>().ToArray();
                choices.OfType<string>().Should().Contain(print.QueueName, "the real queue remains selectable");
                var pdfChoices = choices.Where(item => item is not string && item.ToString() == PdfLabel).ToArray();
                pdfChoices.Should().ContainSingle("PDF must be a typed destination independent of a same-named queue");
                selector.SelectedItem = print.QueueName;
                await Fixture.DrainAsync();
                var sides = FindSides(root, surface);
                var properties = Fixture.Find<Button>(root, PropertiesId(surface));
                sides.IsEnabled.Should().BeTrue();
                properties.IsEnabled.Should().BeTrue();
                sides.SelectedIndex = 1;
                selector.SelectedItem = pdfChoices.Single();
                await Fixture.DrainAsync();
                sides.IsEnabled.Should().BeFalse("PDF has no physical duplex setting");
                properties.IsEnabled.Should().BeFalse("PDF has no queue properties");
                sides.SelectedIndex.Should().Be(1);
                selector.SelectedItem = print.QueueName;
                await Fixture.DrainAsync();
                sides.IsEnabled.Should().BeTrue();
                properties.IsEnabled.Should().BeTrue();
                sides.SelectedIndex.Should().Be(1, "queue preference survives switching to PDF and back");
                selector.SelectedItem = pdfChoices.Single();
                await Fixture.DrainAsync();
                if (surface == "preview")
                {
                    Fixture.Find<ComboBox>(root, "PrintPreviewToolbarPrinter").SelectedItem.Should().BeSameAs(pdfChoices.Single());
                    Fixture.Find<TextBox>(root, "PrintPreviewToolbarCopies").Text = "2";
                }
                else if (surface == "dialog")
                    Fixture.Find<TextBox>(root, "PrintCopies").Text = "2";
                Fixture.Click(root, surface switch
                {
                    "preview" => PrintPreviewDialogPlanner.PrintButtonAutomationId,
                    "backstage" => "BackstagePrintNowButton",
                    _ => "PrintConfirmButton",
                });
                await UntilAsync(() => storage.PickerCalls > 0 || print.SubmitCalls > 0);
                print.SubmitCalls.Should().Be(0, "PDF selection must not submit any real or same-named queue");
                storage.PickerCalls.Should().Be(1);
                storage.Owner.Should().BeSameAs(surface == "preview" ? modal : owner);
                storage.Cancel();
                await Fixture.DrainAsync();
                if (surface == "preview")
                {
                    modal!.IsVisible.Should().BeTrue();
                    opener!.IsCompleted.Should().BeFalse();
                }
                fixture.AssertModelUnchanged(before);
                print.SubmitCalls.Should().Be(0);
            }
            finally
            {
                storage.Cancel();
                if (modal is not null)
                {
                    foreach (var child in modal.OwnedWindows.ToArray()) child.Close();
                    if (modal.IsVisible) modal.Close();
                }
                if (opener is not null) await opener.WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();
            }
        }, culture, configureServices: () => ScopedStorageProviderFactoryOverride.Enter(storage), printService: print);
    }

    [Theory]
    [InlineData("en-US", "preview")]
    [InlineData("fr-FR", "preview")]
    [InlineData("en-US", "backstage")]
    [InlineData("fr-FR", "backstage")]
    public Task PendingDiscovery_PreservesInitialPdfSelection(string culture, string surface) =>
        WithSurface(culture, surface, delayDiscovery: true, async (fixture, owner, root, print, storage) =>
        {
            var before = fixture.Capture();
            await UntilAsync(() => print.DiscoverCalls > 0);
            var selector = Fixture.Find<ComboBox>(root, "PrintPreviewSettingsPrinter");
            var originalPdf = selector.SelectedItem;
            originalPdf.Should().NotBeNull().And.NotBeOfType<string>();
            originalPdf!.ToString().Should().Be(PdfLabel);
            print.AllowDiscovery();
            await UntilAsync(() => selector.Items.OfType<string>().Contains(print.QueueName));
            selector.SelectedItem.Should().BeSameAs(originalPdf, "async discovery must not silently select a hardware queue");
            if (surface == "preview")
                Fixture.Find<ComboBox>(root, "PrintPreviewToolbarPrinter").SelectedItem.Should().BeSameAs(originalPdf);
            FindSides(root, surface).IsEnabled.Should().BeFalse();
            Fixture.Find<Button>(root, PropertiesId(surface)).IsEnabled.Should().BeFalse();
            print.SubmitCalls.Should().Be(0);
            storage.PickerCalls.Should().Be(0);
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("session")]
    [InlineData("selection")]
    [InlineData("sheet")]
    public Task PrintDialog_AbandonsStaleTargetAfterPrinterDiscovery(string change)
    {
        var print = new ControlledPrintService { DelayDiscovery = true };
        var storage = new ControlledStorage();
        return Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            Task? opener = null;
            try
            {
                opener = (Task)Invoke(owner, "ShowPrintDialogAsync", [])!;
                await UntilAsync(() => print.DiscoverCalls > 0);
                opener.IsCompleted.Should().BeFalse("discovery is held by the controlled service");

                switch (change)
                {
                    case "session":
                        var replacement = new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true);
                        Invoke(owner, "ReplaceSession", [replacement]);
                        break;
                    case "selection":
                        fixture.Session.SelectCell(fixture.Address("B1"));
                        break;
                    case "sheet":
                        var otherSheet = fixture.Session.Workbook.AddSheet("OtherPrintTarget");
                        fixture.Session.SelectSheet(otherSheet.Id);
                        break;
                }

                print.AllowDiscovery();
                await UntilAsync(() => opener.IsCompleted || owner.OwnedWindows.Any());
                owner.OwnedWindows.Should().BeEmpty("a stale print request must not open a dialog");
                opener.IsCompleted.Should().BeTrue();
                await opener;
                print.SubmitCalls.Should().Be(0);
                storage.PickerCalls.Should().Be(0);
            }
            finally
            {
                print.AllowDiscovery();
                storage.Cancel();
                foreach (var child in owner.OwnedWindows.ToArray()) child.Close();
                if (opener is not null) await opener.WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();
            }
        }, "en-US", configureServices: () => ScopedStorageProviderFactoryOverride.Enter(storage), printService: print);
    }

    [Fact]
    public Task PrintDialog_AbandonsTargetChangedWhileDialogIsOpen() =>
        WithSurface("en-US", "dialog", delayDiscovery: false, async (fixture, owner, root, print, storage) =>
        {
            var selector = Fixture.Find<ComboBox>(root, "PrintPrinterComboBox");
            await UntilAsync(() => selector.Items.OfType<string>().Contains(print.QueueName));
            selector.SelectedItem = print.QueueName;
            fixture.Session.SelectCell(fixture.Address("B1"));
            Fixture.Click(root, "PrintConfirmButton");
            await UntilAsync(() => !((Window)root).IsVisible);
            await Fixture.DrainAsync();
            print.SubmitCalls.Should().Be(0);
            storage.PickerCalls.Should().Be(0);
        });

    [Theory]
    [InlineData("preview")]
    [InlineData("backstage")]
    [InlineData("dialog")]
    public Task SameNamedQueue_ExplicitSelectionSubmitsOnlyThatControlledPrinter(string surface) =>
        WithSurface("en-US", surface, delayDiscovery: false, async (fixture, owner, root, print, storage) =>
        {
            var before = fixture.Capture();
            var selector = Fixture.Find<ComboBox>(root, surface == "dialog" ? "PrintPrinterComboBox" : "PrintPreviewSettingsPrinter");
            await UntilAsync(() => selector.Items.OfType<string>().Contains(print.QueueName));
            var pdf = selector.Items.Cast<object>().Single(item => item is not string && item.ToString() == PdfLabel);
            selector.SelectedItem = pdf;
            await Fixture.DrainAsync();
            FindSides(root, surface).IsEnabled.Should().BeFalse();
            selector.SelectedItem = print.QueueName;
            await Fixture.DrainAsync();
            var sides = FindSides(root, surface);
            sides.IsEnabled.Should().BeTrue();
            sides.SelectedIndex = 1;
            Fixture.Click(root, surface switch
            {
                "preview" => PrintPreviewDialogPlanner.PrintButtonAutomationId,
                "backstage" => "BackstagePrintNowButton",
                _ => "PrintConfirmButton",
            });
            await UntilAsync(() => print.SubmitCalls > 0 || storage.PickerCalls > 0);
            print.SubmitCalls.Should().Be(1);
            print.LastSelection!.PrinterName.Should().Be(PdfLabel);
            print.LastSelection.Sides.Should().Be(PrintSides.TwoSidedLongEdge);
            storage.PickerCalls.Should().Be(0, "the explicitly selected string queue is not the typed PDF destination");
            fixture.AssertModelUnchanged(before);
        });

    [Fact]
    public Task PreviewPrintAvailability_FollowsDestinationWhenSavingIsUnavailable() =>
        WithSurface("en-US", "preview", delayDiscovery: false, async (fixture, owner, root, print, storage) =>
        {
            var before = fixture.Capture();
            var selector = Fixture.Find<ComboBox>(root, "PrintPreviewSettingsPrinter");
            await UntilAsync(() => selector.Items.OfType<string>().Contains(print.QueueName));
            var pdf = selector.Items.Cast<object>().Single(item => item is not string && item.ToString() == PdfLabel);
            storage.CanSave = false;
            selector.SelectedItem = print.QueueName;
            await Fixture.DrainAsync();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.PrintButtonAutomationId).IsEnabled.Should().BeTrue();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.ExportPdfButtonAutomationId).IsEnabled.Should().BeTrue();
            selector.SelectedItem = pdf;
            await Fixture.DrainAsync();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.PrintButtonAutomationId).IsEnabled.Should().BeFalse();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.ExportPdfButtonAutomationId).IsEnabled.Should().BeFalse();
            selector.SelectedItem = print.QueueName;
            await Fixture.DrainAsync();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.PrintButtonAutomationId).IsEnabled.Should().BeTrue();
            Fixture.Find<Button>(root, PrintPreviewDialogPlanner.ExportPdfButtonAutomationId).IsEnabled.Should().BeTrue();
            print.SubmitCalls.Should().Be(0);
            storage.PickerCalls.Should().Be(0);
            fixture.AssertModelUnchanged(before);
        });

    private static ComboBox FindSides(Control root, string surface) => surface switch
    {
        "preview" => Fixture.Find<ComboBox>(root, "PrintPreviewToolbarSides"),
        "dialog" => Fixture.Find<ComboBox>(root, "PrintSides"),
        _ => root.GetVisualDescendants().OfType<ComboBox>().Single(control =>
            AutomationProperties.GetName(control) == UiText.Get("PrintPreview_SidesAutomationName")),
    };

    private static string PropertiesId(string surface) => surface switch
    {
        "preview" => "PrintPreviewSettingsPrinterPropertiesButton",
        "backstage" => "BackstagePrinterPropertiesButton",
        _ => "PrintPrinterPropertiesButton",
    };

    private static Task WithSurface(string culture, string surface, bool delayDiscovery,
        Func<Fixture, Window, Control, ControlledPrintService, ControlledStorage, Task> test)
    {
        var print = new ControlledPrintService { DelayDiscovery = delayDiscovery };
        var storage = new ControlledStorage();
        return Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            print.QueueName = PdfLabel;
            Window? modal = null;
            Task? opener = null;
            try
            {
                if (surface == "backstage")
                {
                    Invoke(owner, "ShowBackstagePrintPane", []);
                    await Fixture.DrainAsync();
                }
                else
                {
                    opener = (Task)Invoke(owner, surface == "preview" ? "ShowPrintPreviewDialogAsync" : "ShowPrintDialogAsync",
                        surface == "preview" ? [null, null, null] : [])!;
                    await Fixture.DrainAsync();
                    modal = owner.OwnedWindows.Should().ContainSingle().Which;
                }
                await test(fixture, owner, modal is null ? owner : modal, print, storage);
            }
            finally
            {
                print.AllowDiscovery();
                storage.Cancel();
                await Fixture.DrainAsync();
                if (modal is not null)
                {
                    foreach (var child in modal.OwnedWindows.ToArray()) child.Close();
                    if (modal.IsVisible) modal.Close();
                }
                if (opener is not null) await opener.WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();
            }
        }, culture, configureServices: () => ScopedStorageProviderFactoryOverride.Enter(storage), printService: print);
    }

    private static string PdfLabel => UiText.Get("Print_SaveAsPdfButton")
        .Replace("_", string.Empty, StringComparison.Ordinal).TrimEnd('.');

    private static object? Invoke(Window owner, string method, object?[] arguments) =>
        owner.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, arguments);

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Fixture.DrainAsync();
            await Task.Delay(10);
        }
        condition().Should().BeTrue("the controlled shipping workflow must settle within five seconds");
    }

    private sealed class ControlledPrintService : IPlatformPrintService, IPlatformPrinterOptionsService
    {
        public string QueueName { get; set; } = "SYNTHETIC-NOT-A-HARDWARE-QUEUE";
        public int DiscoverCalls { get; private set; }
        public int SubmitCalls { get; private set; }
        public PrintSelection? LastSelection { get; private set; }
        public bool DelayDiscovery { get; init; }
        private readonly TaskCompletionSource _discovery = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void AllowDiscovery() => _discovery.TrySetResult();
        public bool IsSupported => true;
        public async Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default)
        {
            DiscoverCalls++;
            if (DelayDiscovery) await _discovery.Task.WaitAsync(cancellationToken);
            return new PrinterDiscoveryResult(PrinterDiscoveryStatus.Available,
                [new PrinterInfo(QueueName, IsDefault: true)], QueueName);
        }
        public Task<PrinterOptionsResult> GetOptionsAsync(string printerName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterOptionsResult(PrinterOptionsStatus.NoOptions, []));
        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default)
        {
            SubmitCalls++;
            LastSelection = selection;
            return Task.FromResult(new PrintSubmissionResult(PrintSubmissionStatus.Submitted, selection.PrinterName));
        }
    }

    private sealed class ControlledStorage : IStorageProviderFactory
    {
        private readonly TaskCompletionSource<IStorageFile?> _picker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool CanSave { get; set; } = true;
        public int PickerCalls { get; private set; }
        public TopLevel? Owner { get; private set; }
        public void Cancel() => _picker.TrySetResult(null);
        public IStorageProvider CreateProvider(TopLevel topLevel)
        {
            var proxy = DispatchProxy.Create<IStorageProvider, ShippingPrintReadyPdfSaveTests.StorageDispatchProxy>();
            ((ShippingPrintReadyPdfSaveTests.StorageDispatchProxy)(object)proxy).Dispatch = (method, args) => method.Name switch
            {
                "get_CanSave" => CanSave,
                "get_CanOpen" or "get_CanPickFolder" => false,
                "SaveFilePickerAsync" => PickAsync(topLevel),
                "SaveFilePickerWithResultAsync" => PickResultAsync(topLevel),
                _ => throw new NotSupportedException("Unexpected controlled storage member: " + method.Name),
            };
            return proxy;
        }
        private Task<IStorageFile?> PickAsync(TopLevel owner)
        {
            PickerCalls++;
            Owner = owner;
            return _picker.Task;
        }
        private async Task<SaveFilePickerResult> PickResultAsync(TopLevel owner) => new() { File = await PickAsync(owner) };
    }
}
