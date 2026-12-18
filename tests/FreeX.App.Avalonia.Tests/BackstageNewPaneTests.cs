using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel's File &gt; New lands on a template-selection page (manual QA iteration 27 / UXQA-20261116-15)
/// instead of creating a blank workbook straight away.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class BackstageNewPaneTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(FreeXBackstagePaneId.New, "freex.backstage.pane.new")]
    [InlineData(FreeXBackstagePaneId.SaveAs, "freex.backstage.pane.saveas")]
    public Task WorkbookPaneShortcut_ShowsTheRequestedPage(FreeXBackstagePaneId pane, string entryId) =>
        Session.Dispatch(() => WithWindow([], (window, overlay) =>
        {
            typeof(MainWindow).GetMethod("ShowBackstageWorkbookPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [pane]);
            Settle(window);
            overlay.IsVisible.Should().BeTrue();
            overlay.CurrentEntryId.Should().Be(entryId);
            overlay.CurrentPaneContent.Should().NotBeNull();
        }), CancellationToken.None);

    [Fact]
    public Task NewRailEntry_ShowsBlankWorkbookAndPersonalTemplates_WithoutCreatingAWorkbook() =>
        Session.Dispatch(() => WithWindow(
            [new FreeXBackstageTemplateEntry("Invoice", Path.Combine("templates", "Invoice.xltx"), FreeXBackstageNewPanePlanner.TemplateAutomationId)],
            (window, overlay) =>
            {
                var workbook = window.Session.Workbook;
                overlay.TryActivateEntry("freex.backstage.pane.new").Should().BeTrue();
                Settle(window);

                overlay.CurrentEntryId.Should().Be("freex.backstage.pane.new");
                ReferenceEquals(window.Session.Workbook, workbook).Should().BeTrue(
                    "choosing File > New must not create a workbook until Blank workbook or a template is chosen");
                var content = overlay.CurrentPaneContent!;
                FindById<Button>(content, FreeXBackstageNewPanePlanner.BlankWorkbookAutomationId);
                var template = FindById<Button>(content, FreeXBackstageNewPanePlanner.TemplateAutomationId);
                AutomationProperties.GetName(template).Should().Be("Invoice");
                FindAll(content, "BackstageNewEmptyState").Should().BeEmpty();
            }), CancellationToken.None);

    [Fact]
    public Task NewPane_ExplainsWhereTemplatesComeFrom_WhenThereAreNone() =>
        Session.Dispatch(() => WithWindow(
            [],
            (window, overlay) =>
            {
                overlay.TryActivateEntry("freex.backstage.pane.new").Should().BeTrue();
                Settle(window);
                var content = overlay.CurrentPaneContent!;
                FindById<TextBlock>(content, "BackstageNewEmptyState").Text.Should().NotBeNullOrWhiteSpace();
                FindAll(content, FreeXBackstageNewPanePlanner.TemplateAutomationId).Should().BeEmpty();
            }), CancellationToken.None);

    [Fact]
    public Task BlankWorkbookCard_CreatesANewWorkbookAndClosesBackstage() =>
        Session.Dispatch(async () =>
        {
            var finished = false;
            await WithWindowAsync([], async (window, overlay) =>
            {
                var workbook = window.Session.Workbook;
                overlay.TryActivateEntry("freex.backstage.pane.new").Should().BeTrue();
                Settle(window);
                FindById<Button>(overlay.CurrentPaneContent!, FreeXBackstageNewPanePlanner.BlankWorkbookAutomationId)
                    .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 20 && ReferenceEquals(window.Session.Workbook, workbook); i++)
                {
                    await Task.Delay(10);
                    global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }

                ReferenceEquals(window.Session.Workbook, workbook).Should().BeFalse();
                overlay.IsVisible.Should().BeFalse();
                finished = true;
            });
            return finished;
        }, CancellationToken.None);

    [Fact]
    public Task SaveAsRailEntry_ShowsSaveAsPage_AndBrowseOpensTheDialogRoute() =>
        Session.Dispatch(async () =>
        {
            var finished = false;
            await WithWindowAsync([], async (window, overlay) =>
            {
                var requested = new List<string?>();
                window.LiveBackstageSaveAsOverride = folder =>
                {
                    requested.Add(folder);
                    return Task.FromResult(false);
                };

                // Excel: File > Save As shows a page first; it must not launch the picker.
                overlay.TryActivateEntry("freex.backstage.pane.saveas").Should().BeTrue();
                Settle(window);
                overlay.CurrentEntryId.Should().Be("freex.backstage.pane.saveas");
                requested.Should().BeEmpty();

                var content = overlay.CurrentPaneContent!;
                FindById<Button>(content, FreeXBackstageSaveAsPanePlanner.BrowseAutomationId)
                    .RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 20 && requested.Count == 0; i++)
                {
                    await Task.Delay(10);
                    global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }

                requested.Should().Equal([null]);
                overlay.IsVisible.Should().BeTrue("a cancelled Save As stays on the page, as in Excel");
                finished = true;
            });
            return finished;
        }, CancellationToken.None);

    private static void Settle(MainWindow window)
    {
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static bool WithWindow(
        IReadOnlyList<FreeXBackstageTemplateEntry> templates,
        Action<MainWindow, AvaloniaBackstageFrame> assertions)
    {
        WithWindowAsync(templates, (window, overlay) =>
        {
            assertions(window, overlay);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        return true;
    }

    private static async Task WithWindowAsync(
        IReadOnlyList<FreeXBackstageTemplateEntry> templates,
        Func<MainWindow, AvaloniaBackstageFrame, Task> assertions)
    {
        var originalProduct = AppProduct.Current;
        var productDirectory = "FreeXBackstageNewPaneTest_" + Guid.NewGuid().ToString("N");
        AppProduct.Current = new AppProductIdentity(productDirectory, "BACKSTAGE_NEW_PANE_TEST", productDirectory);
        var window = new MainWindow([]);
        try
        {
            window.LiveBackstagePersonalTemplatesProvider = () => templates;
            window.Show();
            Settle(window);
            window.ShowBackstageOverlayForTest();
            var overlay = (AvaloniaBackstageFrame)typeof(MainWindow)
                .GetField("_backstageOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(window)!;
            await assertions(window, overlay);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
            AppProduct.Current = originalProduct;
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                productDirectory);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static IEnumerable<Control> FindAll(Control root, string automationId) =>
        root.GetLogicalDescendants().OfType<Control>()
            .Concat(root.GetVisualDescendants().OfType<Control>())
            .Where(control => AutomationProperties.GetAutomationId(control) == automationId);

    private static T FindById<T>(Control root, string automationId)
        where T : Control =>
        FindAll(root, automationId).OfType<T>().First();
}
