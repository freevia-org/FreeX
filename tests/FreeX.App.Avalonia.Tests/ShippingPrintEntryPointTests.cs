extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.App.Services.Ribbon;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingPrintEntryPointTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task PrintEntryPoints_OpenFullPreviewAndCancelWithoutSubmitting(bool quickAccess, bool printerAvailable)
    {
        var printer = new PrintService(printerAvailable);
        return Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var before = fixture.Capture();
            if (quickAccess)
            {
                var options = (AppOptions)owner.GetType().GetField("_avaloniaQuickAccessOptions", flags)!.GetValue(owner)!;
                options.QuickAccessToolbarCommands = [QuickAccessToolbarCommandIds.Print];
                owner.GetType().GetMethod("RebuildAvaloniaQuickAccessToolbar", flags)!.Invoke(owner, null);
                await Fixture.DrainAsync();
                Fixture.Find<Button>(owner, "PrintQatBtn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                var item = (NativeMenuItem)owner.GetType().GetField("_printMenuItem", flags)!.GetValue(owner)!;
                ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();
            }

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!owner.OwnedWindows.Any() && DateTime.UtcNow < deadline)
            {
                await Fixture.DrainAsync();
                await Task.Delay(10);
            }
            var preview = owner.OwnedWindows.Should().ContainSingle().Which;
            try
            {
                Fixture.Find<Border>(preview, PrintPreviewDialogPlanner.PageHostAutomationId).Should().NotBeNull();
                Fixture.Find<Button>(preview, "PrintPreviewSettingsPageSetupLink").Should().NotBeNull();
                printer.SubmitCalls.Should().Be(0);
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                preview.Close();
                await Fixture.DrainAsync();
            }
            printer.SubmitCalls.Should().Be(0);
        }, "en-US", printService: printer);
    }

    private sealed class PrintService(bool available) : IPlatformPrintService
    {
        public int SubmitCalls { get; private set; }
        public bool IsSupported => available;
        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(available ? PrinterDiscoveryStatus.Available : PrinterDiscoveryStatus.Unavailable,
                available ? [new PrinterInfo("Synthetic queue", IsDefault: true)] : [], available ? "Synthetic queue" : null));

        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default)
        {
            SubmitCalls++;
            return Task.FromResult(new PrintSubmissionResult(PrintSubmissionStatus.Submitted, selection.PrinterName));
        }
    }
}
