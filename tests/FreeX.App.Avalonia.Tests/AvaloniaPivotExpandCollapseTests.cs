using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPivotExpandCollapseTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task RealPointerClick_CollapsesAndExpandsPivotRowGroup()
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateShownWindow(out var sheet, out var pivot);
            try
            {
                Refresh(window);
                await DrainInputAsync();
                var workbook = window.Session.Workbook;
                var parentAdornment = PivotGridAdornmentPlanner
                    .BuildRowLabelAdornments(workbook, sheet)
                    .First(adornment => adornment.ShowExpandCollapseButton);
                var sourceItemIndex = parentAdornment.ItemIndices!.Single();

                ClickAdornment(window, parentAdornment.Cell);
                await DrainInputAsync();

                pivot.RowFields[0].ItemStates.Should().Contain(state =>
                    state.ItemIndex == sourceItemIndex && state.Expanded == false);
                FindAdornment(window, parentAdornment.Cell)
                    .Should().NotBeNull("the collapsed parent still exposes its expand control");
                FindAdornment(window, parentAdornment.Cell)!
                    .Should().Be("Expand pivot item");

                ClickAdornment(window, parentAdornment.Cell);
                await DrainInputAsync();

                pivot.RowFields[0].ItemStates.Should().Contain(state =>
                    state.ItemIndex == sourceItemIndex && state.Expanded == true);
                FindAdornment(window, parentAdornment.Cell)!
                    .Should().Be("Collapse pivot item");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RealPointerClick_CollapsesAndExpandsPivotColumnGroup()
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateShownColumnWindow(out var sheet, out var pivot);
            try
            {
                Refresh(window);
                await DrainInputAsync();
                var workbook = window.Session.Workbook;
                var parentAdornment = PivotGridAdornmentPlanner
                    .BuildColumnLabelAdornments(workbook, sheet)
                    .First(adornment => adornment.ShowExpandCollapseButton);
                var sourceItemIndex = parentAdornment.ItemIndices!.Single();

                ClickAdornment(window, parentAdornment.Cell);
                await DrainInputAsync();

                pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
                    state.ItemIndex == sourceItemIndex && state.Expanded == false);
                FindAdornment(window, parentAdornment.Cell)
                    .Should().Be("Expand pivot item");
                // The collapsed item has no child caption under it (the header cell is styled but blank).
                (window.Session.ActiveSheet.GetCell(parentAdornment.Cell.Row + 1, parentAdornment.Cell.Col)?.Value
                    ?? BlankValue.Instance).Should().BeOfType<BlankValue>();

                ClickAdornment(window, parentAdornment.Cell);
                await DrainInputAsync();

                pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
                    state.ItemIndex == sourceItemIndex && state.Expanded == true);
                FindAdornment(window, parentAdornment.Cell)
                    .Should().Be("Collapse pivot item");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static MainWindow CreateShownColumnWindow(out Sheet sheet, out PivotTableModel pivot)
    {
        var window = new MainWindow([]);
        sheet = window.Session.Workbook.AddSheet("ColumnPivotExpandFixture");
        window.Session.SelectSheet(sheet.Id);
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Quarter"));
        sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
        SetRow(sheet, 2, "East", "Q1", 10);
        SetRow(sheet, 3, "East", "Q2", 15);
        SetRow(sheet, 4, "West", "Q1", 20);
        SetRow(sheet, 5, "West", "Q2", 25);

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel(
            "Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        window.Session.Workbook.PivotCaches.Add(cache);

        pivot = new PivotTableModel
        {
            Name = "ColumnPivotExpandFixture",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C5", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("E2", sheet.Id), CellAddress.Parse("N12", sheet.Id)),
            ShowExpandCollapseButtons = true,
        };
        pivot.ColumnFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(window.Session.Workbook, sheet, pivot);

        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        Refresh(window);
        return window;
    }

    private static MainWindow CreateShownWindow(out Sheet sheet, out PivotTableModel pivot)
    {
        var window = new MainWindow([]);
        sheet = window.Session.Workbook.AddSheet("PivotExpandFixture");
        window.Session.SelectSheet(sheet.Id);
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Quarter"));
        sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
        SetRow(sheet, 2, "East", "Q1", 10);
        SetRow(sheet, 3, "East", "Q2", 15);
        SetRow(sheet, 4, "West", "Q1", 20);
        SetRow(sheet, 5, "West", "Q2", 25);

        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel(
            "Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        window.Session.Workbook.PivotCaches.Add(cache);

        pivot = new PivotTableModel
        {
            Name = "PivotExpandFixture",
            CacheId = 1,
            SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C5", sheet.Id)),
            TargetRange = new GridRange(CellAddress.Parse("E2", sheet.Id), CellAddress.Parse("I12", sheet.Id)),
            ReportLayout = PivotReportLayout.Compact,
            ShowExpandCollapseButtons = true,
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(window.Session.Workbook, sheet, pivot);

        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        Refresh(window);
        return window;
    }

    private static void SetRow(Sheet sheet, uint row, string region, string quarter, double amount)
    {
        sheet.SetCell(CellAddress.Parse($"A{row}", sheet.Id), new TextValue(region));
        sheet.SetCell(CellAddress.Parse($"B{row}", sheet.Id), new TextValue(quarter));
        sheet.SetCell(CellAddress.Parse($"C{row}", sheet.Id), new NumberValue(amount));
    }

    private static void Refresh(MainWindow window) =>
        typeof(MainWindow)
            .GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, ["Ready"]);

    private static string? FindAdornment(MainWindow window, CellAddress address)
    {
        var automationId = $"PivotExpandCollapse_{address.Row}_{address.Col}";
        return window.GetVisualDescendants()
            .OfType<Border>()
            .Where(control => AutomationProperties.GetAutomationId(control) == automationId)
            .Select(AutomationProperties.GetName)
            .FirstOrDefault();
    }

    private static void ClickAdornment(MainWindow window, CellAddress address)
    {
        var automationId = $"PivotExpandCollapse_{address.Row}_{address.Col}";
        var hitTarget = window.GetVisualDescendants()
            .OfType<Border>()
            .Single(control => AutomationProperties.GetAutomationId(control) == automationId);
        hitTarget.Bounds.Width.Should().BeGreaterThan(0);
        hitTarget.Bounds.Height.Should().BeGreaterThan(0);
        var translatedPoint = hitTarget.TranslatePoint(
            new Point(hitTarget.Bounds.Width / 2, hitTarget.Bounds.Height / 2), window);
        translatedPoint.Should().NotBeNull();
        var point = translatedPoint!.Value;
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }

    private static async Task DrainInputAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
