extern alias ProductionAvalonia;

using System.Reflection;
using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using FreeX.App.Presentation.PageLayout;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping Preview/Print routes. Controlled storage means no native picker,
/// CUPS submission or sandbox-grant proof; native acceptance remains separate.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingPrintPreviewOwnerWorkflowTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task PrintPreview_CanceledPdfPicker_UsesPreviewAndKeepsItOpen(string culture) =>
        WithPreview(culture, async (fixture, owner, preview, opener, storage, files) =>
        {
            var before = fixture.Capture();
            var sentinel = Path.Combine(files.Path, "unchanged-synthetic.pdf");
            var original = new byte[] { 11, 27, 44 };
            await File.WriteAllBytesAsync(sentinel, original);
            Fixture.Click(preview, PrintPreviewDialogPlanner.PrintButtonAutomationId);
            await UntilAsync(() => storage.PickerCalls == 1);
            try
            {
                var print = Fixture.Find<Button>(preview, PrintPreviewDialogPlanner.PrintButtonAutomationId);
                print.IsEnabled.Should().BeFalse("an outstanding picker must block repeated Print submissions");
                // Raised events can bypass IsEnabled; the local submission guard must protect both entry controls.
                print.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Fixture.DrainAsync();
                storage.PickerCalls.Should().Be(1);
                storage.PickerOwner.Should().BeSameAs(preview,
                    "the modal Preview owns the Save PDF picker, not its disabled workbook owner");
                storage.PreviewVisibleAtPicker.Should().BeTrue();
                preview.IsVisible.Should().BeTrue();
                opener.IsCompleted.Should().BeFalse();
            }
            finally
            {
                storage.CancelPicker();
            }
            await Fixture.DrainAsync();
            preview.IsVisible.Should().BeTrue();
            preview.IsActive.Should().BeTrue();
            Fixture.Find<Button>(preview, PrintPreviewDialogPlanner.PrintButtonAutomationId).IsEnabled.Should().BeTrue();
            owner.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(preview);
            preview.OwnedWindows.Should().BeEmpty();
            opener.IsCompleted.Should().BeFalse("Cancel returns to Preview, as in WPF");
            storage.PickerCalls.Should().Be(1);
            (await File.ReadAllBytesAsync(sentinel)).Should().Equal(original);
            Directory.GetFiles(files.Path).Should().ContainSingle().Which.Should().Be(sentinel);
            fixture.AssertModelUnchanged(before);
        });

    [Fact]
    public Task PrintPreview_SaveUnavailableWarning_IsOwnedByPreviewWithoutClosingIt() =>
        WithPreview("en-US", async (fixture, owner, preview, opener, storage, files) =>
        {
            storage.CanSave = false;
            var before = fixture.Capture();
            Fixture.Click(preview, PrintPreviewDialogPlanner.PrintButtonAutomationId);
            await UntilAsync(() => preview.OwnedWindows.Any());
            var warning = preview.OwnedWindows.Should().ContainSingle().Which;
            warning.Owner.Should().BeSameAs(preview);
            warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
                .Should().Contain(UiText.Get("Print_NoSpoolerNoSave"));
            preview.IsVisible.Should().BeTrue();
            opener.IsCompleted.Should().BeFalse();
            storage.PickerCalls.Should().Be(0);
            warning.Close();
            await Fixture.DrainAsync();
            preview.IsActive.Should().BeTrue();
            owner.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(preview);
            Directory.GetFiles(files.Path).Should().BeEmpty();
            fixture.AssertModelUnchanged(before);
        });

    [Theory]
    [InlineData("en-US", "Choose the print destination.", "Choose one-sided or duplex printing when the printer supports it.")]
    [InlineData("fr-FR", "Choisissez la destination d'impression.", "Choisissez l'impression recto ou recto verso lorsque l'imprimante la prend en charge.")]
    public Task PrintPreview_ActualControlPeers_UseLocalizedNeutralDestinationAndSidesHelp(
        string culture, string destinationHelp, string sidesHelp) =>
        WithPreview(culture, (fixture, owner, preview, opener, storage, files) =>
        {
            var before = fixture.Capture();
            var printer = Fixture.Find<ComboBox>(preview, "PrintPreviewSettingsPrinter");
            var sides = preview.GetVisualDescendants().OfType<ComboBox>().Single(control =>
                AutomationProperties.GetName(control) == UiText.Get("PrintPreview_SidesAutomationName"));
            ControlAutomationPeer.CreatePeerForElement(printer)!.GetHelpText().Should().Be(destinationHelp);
            ToolTip.GetTip(printer).Should().Be(destinationHelp);
            ControlAutomationPeer.CreatePeerForElement(sides)!.GetHelpText().Should().Be(sidesHelp);
            storage.PickerCalls.Should().Be(0);
            fixture.AssertModelUnchanged(before);
            return Task.CompletedTask;
        });

    [Fact]
    public void PrintPreview_NeutralHelp_HasExplicitLocalizedCoverageForEveryResourceCulture()
    {
        var resources = TestWorkspaceFileLocator.FindDirectoryFromBaseDirectory(
            "src", "FreeX.App.Localization", "Resources");
        var paths = Directory.GetFiles(resources, "Strings*.resx");
        paths.Should().HaveCount(44);
        foreach (var path in paths)
        {
            var data = XDocument.Load(path).Root!.Elements("data");
            var destination = data.Single(item => (string?)item.Attribute("name") == "PrintPreview_DestinationHelpText")
                .Element("value")!.Value;
            destination.Should().NotBeNullOrWhiteSpace(Path.GetFileName(path));
            destination.Should().NotContain("Windows").And.NotContain("macOS");
            if (Path.GetFileName(path) != "Strings.resx" && !Path.GetFileName(path).StartsWith("Strings.en-", StringComparison.Ordinal))
                destination.Should().NotBe("Choose the print destination.", "localized resources must not silently use English copy");
            var sides = data.Single(item => (string?)item.Attribute("name") == "PrintPreview_SidesToolTip")
                .Element("value")!.Value;
            sides.Should().NotBeNullOrWhiteSpace().And.NotContain("Windows");
        }
    }

    private static async Task WithPreview(string culture,
        Func<Fixture, Window, Window, Task, PickerFactory, TestTemporaryDirectory, Task> test)
    {
        using var files = new TestTemporaryDirectory("freex-preview-owner-workflow-");
        var storage = new PickerFactory();
        await Fixture.Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            // Existing printer override prevents real host discovery/submission; actual Print handler,
            // rendering, fallback and TopLevel storage factory are otherwise untouched.
            var opener = (Task)owner.GetType().GetMethod("ShowPrintPreviewDialogAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner,
                [UiText.Get("Print_SaveAsPdfButton"), null, null])!;
            await Fixture.DrainAsync();
            var preview = owner.OwnedWindows.Should().ContainSingle().Which;
            try
            {
                await test(fixture, owner, preview, opener, storage, files);
            }
            finally
            {
                storage.CancelPicker();
                foreach (var child in preview.OwnedWindows.ToArray()) child.Close();
                if (preview.IsVisible) preview.Close();
                await opener.WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();
            }
        }, culture, configureServices: () => ScopedStorageProviderFactoryOverride.Enter(storage));
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Fixture.DrainAsync();
            await Task.Delay(10);
        }
        condition().Should().BeTrue("the real asynchronous Print route must settle within the bounded fixture wait");
    }

    private sealed class PickerFactory : IStorageProviderFactory
    {
        private readonly TaskCompletionSource<IStorageFile?> _picker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool CanSave { get; set; } = true;
        public int PickerCalls { get; private set; }
        public TopLevel? PickerOwner { get; private set; }
        public bool PreviewVisibleAtPicker { get; private set; }
        public void CancelPicker() => _picker.TrySetResult(null);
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
        private Task<IStorageFile?> PickAsync(TopLevel topLevel)
        {
            PickerCalls++;
            PickerOwner = topLevel;
            PreviewVisibleAtPicker = topLevel.IsVisible;
            return _picker.Task;
        }
        private async Task<SaveFilePickerResult> PickResultAsync(TopLevel topLevel) =>
            new() { File = await PickAsync(topLevel) };
    }
}
