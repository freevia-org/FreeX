using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using FreeX.App.Avalonia.Ribbon;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaWordArtInsertTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void InsertTab_OffersIllustrationsAndWordArtWithUniqueKeyTips()
    {
        var tab = AvaloniaRibbonComposition.BuildDefinition().Tabs.Single(candidate => candidate.Id == "InsertTab");

        tab.Groups.Single(group => group.Id == "InsertIllustrationsGroup").Controls
            .Select(control => control.CommandId.Value).Should().Contain(["Pictures", "Shapes", "Icons"]);
        tab.Groups.Single(group => group.Id == "InsertTextGroup").Controls
            .Select(control => control.CommandId.Value).Should().ContainInOrder("Text Box", "WordArt");
        var keyTips = tab.Groups.SelectMany(group => group.Controls)
            .Select(control => control.KeyTip).Where(tip => !string.IsNullOrEmpty(tip)).ToArray();
        keyTips.Should().OnlyHaveUniqueItems();
        keyTips.Should().NotContain(tip => keyTips.Any(other => other != tip && other!.StartsWith(tip!, StringComparison.Ordinal)));
    }

    [Fact]
    public Task WordArt_InsertsStyledTextOnGroupedSheetsAndUndoesTogether() => Run(async window =>
    {
        var session = window.Session;
        var first = session.ActiveSheet;
        var second = session.Workbook.AddSheet("Second");
        session.SelectAllVisibleSheets();
        var workflow = window.InsertWordArtForTestAsync();
        try
        {
            await Drain();
            var dialog = Dialog(window, "InsertWordArtDialog");
            Find<TextBox>(dialog, "WordArtTextBox").Text = "Quarterly results";
            Find<ComboBox>(dialog, "WordArtStylePicker").SelectedIndex = 1;
            await Drain();
            Find<TextBlock>(dialog, "WordArtPreview").Text.Should().Be("Quarterly results");
            Click(dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault));
            await workflow;
        }
        finally
        {
            CloseOwned(window);
            await workflow;
        }

        foreach (var sheet in new[] { first, second })
        {
            var shape = sheet.DrawingShapes.Should().ContainSingle().Subject;
            shape.IsWordArt.Should().BeTrue();
            shape.ShapeText.Should().Be("Quarterly results");
            shape.ShapeTextColor.Should().Be(new CellColor(237, 86, 59));
        }

        session.UndoLastEdit().Success.Should().BeTrue();
        first.DrawingShapes.Should().BeEmpty();
        second.DrawingShapes.Should().BeEmpty();
    });

    [Fact]
    public Task WordArt_CancelOrBlankTextInsertsNothing() => Run(async window =>
    {
        foreach (var accept in new[] { false, true })
        {
            var workflow = window.InsertWordArtForTestAsync();
            await Drain();
            var dialog = Dialog(window, "InsertWordArtDialog");
            if (accept)
                Find<TextBox>(dialog, "WordArtTextBox").Text = "   ";
            Click(dialog.GetVisualDescendants().OfType<Button>().Single(button => accept ? button.IsDefault : button.IsCancel));
            await workflow;
        }

        window.Session.ActiveSheet.DrawingShapes.Should().BeEmpty();
        window.Session.CanUndo.Should().BeFalse();
    });

    private static Window Dialog(MainWindow owner, string id) =>
        owner.OwnedWindows.Single(window => AutomationProperties.GetAutomationId(window) == id);

    private static T Find<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CloseOwned(MainWindow window)
    {
        foreach (var dialog in window.OwnedWindows.ToArray())
            dialog.Close();
    }

    private static async Task Drain()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        await Task.Delay(10);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    private static Task Run(Func<MainWindow, Task> test) => Headless.Dispatch(async () =>
    {
        var window = new MainWindow([], null!, new FreeXOptionsRuntimeSession(load: static () => new AppOptions(), save: static _ => true));
        window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: false));
        try
        {
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            await test(window);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }

        return true;
    }, CancellationToken.None);
}
