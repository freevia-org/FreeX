using System.Reflection;
using System.Windows;
using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FreeX.App.Presentation.PivotUI;
using Microsoft.Extensions.Logging.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class MainWindowOutlineCommandLifecycleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HideShowDetail_SelectedColumnsStayScopedAndUseMutationLifecycle(bool collapse)
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SeedColumnGroups(collapse);
            harness.SelectWholeColumns(2, 4);
            var before = harness.CaptureLifecycle();

            harness.Invoke(collapse ? "CollapseGroupBtn_Click" : "ExpandGroupBtn_Click", null, new RoutedEventArgs());

            var expectedHidden = collapse
                ? new uint[] { 2, 3, 4 }
                : new uint[] { 7, 8, 9 };
            harness.CurrentSheet.GroupHiddenCols.Should().BeEquivalentTo(expectedHidden);
            harness.AssertLifecycleAdvanced(before);

            harness.Undo().Should().BeTrue();
            var expectedAfterUndo = collapse
                ? Array.Empty<uint>()
                : new uint[] { 2, 3, 4, 7, 8, 9 };
            harness.CurrentSheet.GroupHiddenCols.Should().BeEquivalentTo(expectedAfterUndo);
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OutlineGutterToggle_UsesMutationLifecycle(bool collapse)
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SeedRowGroups(collapse);
            var before = harness.CaptureLifecycle();
            var request = new GridOutlineGroupToggleRequest(
                GridOutlineGroupAxis.Rows,
                Level: 1,
                Start: 2,
                End: 4,
                Collapse: collapse);

            harness.Invoke("OnOutlineGroupToggleRequested", request);

            var expectedHidden = collapse
                ? new uint[] { 2, 3, 4 }
                : new uint[] { 7, 8, 9 };
            harness.CurrentSheet.GroupHiddenRows.Should().BeEquivalentTo(expectedHidden);
            harness.AssertLifecycleAdvanced(before);

            harness.Undo().Should().BeTrue();
            var expectedAfterUndo = collapse
                ? Array.Empty<uint>()
                : new uint[] { 2, 3, 4, 7, 8, 9 };
            harness.CurrentSheet.GroupHiddenRows.Should().BeEquivalentTo(expectedAfterUndo);
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    // Production call site for the numbered "Show Outline Level N" gutter button click: GridView
    // raises OutlineLevelButtonRequested (wired in MainWindow.xaml.cs), and MainWindow.OutlineCommands
    // handles it via OnOutlineLevelButtonRequested. Before this fix the WPF host had no handler and
    // no hit-test to reach it at all, so this test exercises the same
    // WorkbookSession.ShowRowOutlineLevel command sequence the Avalonia shell already used.
    [Fact]
    public void OutlineLevelButtonRequested_UsesMutationLifecycle()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SeedRowGroups(collapse: false);
            var before = harness.CaptureLifecycle();
            var request = new GridOutlineLevelButtonRequest(GridOutlineGroupAxis.Rows, Level: 1);

            harness.Invoke("OnOutlineLevelButtonRequested", request);

            // Showing level 1 (the only level present) expands every group sheet-wide.
            harness.CurrentSheet.GroupHiddenRows.Should().BeEmpty();
            harness.AssertLifecycleAdvanced(before);

            harness.Undo().Should().BeTrue();
            harness.CurrentSheet.GroupHiddenRows.Should().BeEquivalentTo(new uint[] { 2, 3, 4, 7, 8, 9 });
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    [Fact]
    public void PivotRowLabelExpandCollapseRequested_UsesMutationLifecycleAndUndo()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var pivot = harness.SeedTwoLevelPivot();
            var adornment = PivotGridAdornmentPlanner
                .BuildRowLabelAdornments(harness.CurrentWorkbook, harness.CurrentSheet)
                .First(item => item.ShowExpandCollapseButton);
            var sourceItemIndex = adornment.ItemIndices!.Single();
            var before = harness.CaptureLifecycle();

            harness.Invoke("OnPivotRowLabelExpandCollapseRequested", adornment.Cell, false);

            pivot.RowFields[0].ItemStates.Should().Contain(state =>
                state.ItemIndex == sourceItemIndex && state.Expanded == false);
            harness.AssertLifecycleAdvanced(before, expectRepeatable: false);

            harness.Undo().Should().BeTrue();
            (pivot.RowFields[0].ItemStates ?? []).Should().NotContain(state =>
                state.ItemIndex == sourceItemIndex && state.Expanded == false);
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    [Fact]
    public void PivotColumnLabelExpandCollapseRequested_UsesMutationLifecycleAndUndo()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var pivot = harness.SeedTwoLevelColumnPivot();
            var adornment = PivotGridAdornmentPlanner
                .BuildColumnLabelAdornments(harness.CurrentWorkbook, harness.CurrentSheet)
                .First(item => item.ShowExpandCollapseButton);
            var sourceItemIndex = adornment.ItemIndices!.Single();
            var before = harness.CaptureLifecycle();

            harness.Invoke("OnPivotColumnLabelExpandCollapseRequested", adornment.Cell, false);

            pivot.ColumnFields[0].ItemStates.Should().Contain(state =>
                state.ItemIndex == sourceItemIndex && state.Expanded == false);
            harness.AssertLifecycleAdvanced(before, expectRepeatable: false);

            harness.Undo().Should().BeTrue();
            (pivot.ColumnFields[0].ItemStates ?? []).Should().NotContain(state =>
                state.ItemIndex == sourceItemIndex && state.Expanded == false);
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PivotFieldContextAction_CollapsesTheWholeRowOrColumnFieldAndUndoRestoresIt(bool columnField)
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var pivot = columnField ? harness.SeedTwoLevelColumnPivot() : harness.SeedTwoLevelPivot();
            var address = columnField
                ? PivotGridAdornmentPlanner.BuildColumnLabelAdornments(harness.CurrentWorkbook, harness.CurrentSheet)
                    .First(item => item.ShowExpandCollapseButton).Cell
                : PivotGridAdornmentPlanner.BuildRowLabelAdornments(harness.CurrentWorkbook, harness.CurrentSheet)
                    .First(item => item.ShowExpandCollapseButton).Cell;
            var target = PivotGridAdornmentPlanner.FindExpandCollapseTarget(
                harness.CurrentWorkbook, harness.CurrentSheet, address);
            target.Should().NotBeNull();
            target!.Value.Axis.Should().Be(columnField ? PivotFieldAxis.Column : PivotFieldAxis.Row);
            var field = columnField ? pivot.ColumnFields[0] : pivot.RowFields[0];
            var itemCount = harness.CurrentWorkbook.PivotCaches.Single(cache => cache.CacheId == pivot.CacheId)
                .Fields[field.SourceFieldIndex].SharedItems!.Count;
            var before = harness.CaptureLifecycle();

            harness.Invoke(
                "TryExecutePivotFieldExpandCollapseAction",
                WorksheetContextMenuAction.CollapseEntirePivotField,
                address);

            var updatedField = columnField ? pivot.ColumnFields[0] : pivot.RowFields[0];
            updatedField.ItemStates.Should().HaveCount(itemCount);
            updatedField.ItemStates.Should().OnlyContain(state => state.Expanded == false);
            harness.AssertLifecycleAdvanced(before, expectRepeatable: false);

            harness.Undo().Should().BeTrue();
            (columnField ? pivot.ColumnFields[0] : pivot.RowFields[0]).ItemStates.Should().BeNull();
            harness.Sibling.RefreshCount.Should().Be(2);
        });
    }

    private readonly record struct LifecycleSnapshot(int DirtyGeneration, ulong NavigationRevision);

    private sealed class MainWindowHarness : IDisposable
    {
        private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly MainWindow _window;
        private readonly WorkbookWindowRegistry _registry;
        private readonly CommandBus _commandBus;
        private readonly FieldInfo _currentSheetIdField;
        private readonly FieldInfo _navigationRevisionField;

        private MainWindowHarness(
            MainWindow window,
            WorkbookWindowRegistry registry,
            CommandBus commandBus)
        {
            _window = window;
            _registry = registry;
            _commandBus = commandBus;
            _currentSheetIdField = GetField("_currentSheetId");
            _navigationRevisionField = GetField("_navigationCacheRevision");
            Sibling = new TestWorkbookWindow { DocumentId = CurrentWorkbook.Id };
            _registry.Register(Sibling);
        }

        public TestWorkbookWindow Sibling { get; }

        public Sheet CurrentSheet
        {
            get
            {
                var sheetId = (SheetId)_currentSheetIdField.GetValue(_window)!;
                return CurrentWorkbook.GetSheet(sheetId)
                       ?? throw new InvalidOperationException("Current sheet was not found.");
            }
        }

        public Workbook CurrentWorkbook => _window.Session.Workbook;

        public static MainWindowHarness Create()
        {
            var workbook = new Workbook("Book1");
            workbook.AddSheet("Sheet1");
            var workbookRef = new WorkbookRef { Current = workbook };
            var registry = new WorkbookWindowRegistry();
            var documentState = new WorkbookDocumentState();
            var commandBus = new CommandBus(_ => new TestCommandContext(workbookRef.Current));
            var window = new MainWindow(
                NullLogger<MainWindow>.Instance,
                new ViewportService(),
                commandBus,
                new RecalcEngine(new DependencyGraph(), new FormulaEvaluator()),
                [],
                workbookRef,
                workbook,
                NullUserMessageService.Instance,
                documentState,
                windowRegistry: registry)
            {
                WindowState = WindowState.Normal,
                Width = 1280,
                Height = 720
            };

            window.Show();
            window.UpdateLayout();
            PumpDispatcher();
            return new MainWindowHarness(window, registry, commandBus);
        }

        public void SeedColumnGroups(bool collapse)
        {
            foreach (var col in new uint[] { 2, 3, 4, 7, 8, 9 })
                CurrentSheet.ColOutlineLevels[col] = 1;

            if (collapse)
                return;

            CurrentSheet.GroupHiddenCols.UnionWith([2u, 3u, 4u, 7u, 8u, 9u]);
            CurrentSheet.CollapsedAnchorCols.UnionWith([5u, 10u]);
        }

        public void SeedRowGroups(bool collapse)
        {
            foreach (var row in new uint[] { 2, 3, 4, 7, 8, 9 })
                CurrentSheet.RowOutlineLevels[row] = 1;

            if (collapse)
                return;

            CurrentSheet.GroupHiddenRows.UnionWith([2u, 3u, 4u, 7u, 8u, 9u]);
            CurrentSheet.CollapsedAnchorRows.UnionWith([5u, 10u]);
        }

        public PivotTableModel SeedTwoLevelPivot()
        {
            var sheet = CurrentSheet;
            sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
            sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Quarter"));
            sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
            SetPivotSourceRow(sheet, 2, "East", "Q1", 10);
            SetPivotSourceRow(sheet, 3, "East", "Q2", 15);
            SetPivotSourceRow(sheet, 4, "West", "Q1", 20);
            SetPivotSourceRow(sheet, 5, "West", "Q2", 25);

            var cache = new PivotCacheModel { CacheId = 1 };
            cache.Fields.Add(new PivotCacheFieldModel(
                "Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
            cache.Fields.Add(new PivotCacheFieldModel(
                "Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
            cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
            CurrentWorkbook.PivotCaches.Add(cache);

            var pivot = new PivotTableModel
            {
                Name = "PT1",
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
            PivotTableRefreshService.Refresh(CurrentWorkbook, sheet, pivot);
            return pivot;
        }

        public PivotTableModel SeedTwoLevelColumnPivot()
        {
            var sheet = CurrentSheet;
            sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
            sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Quarter"));
            sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
            SetPivotSourceRow(sheet, 2, "East", "Q1", 10);
            SetPivotSourceRow(sheet, 3, "East", "Q2", 15);
            SetPivotSourceRow(sheet, 4, "West", "Q1", 20);
            SetPivotSourceRow(sheet, 5, "West", "Q2", 25);

            var cache = new PivotCacheModel { CacheId = 1 };
            cache.Fields.Add(new PivotCacheFieldModel(
                "Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
            cache.Fields.Add(new PivotCacheFieldModel(
                "Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
            cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
            CurrentWorkbook.PivotCaches.Add(cache);

            var pivot = new PivotTableModel
            {
                Name = "PTColumns",
                CacheId = 1,
                SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C5", sheet.Id)),
                TargetRange = new GridRange(CellAddress.Parse("E2", sheet.Id), CellAddress.Parse("N12", sheet.Id)),
                ShowExpandCollapseButtons = true,
            };
            pivot.ColumnFields.Add(new PivotFieldModel(0));
            pivot.ColumnFields.Add(new PivotFieldModel(1));
            pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
            sheet.PivotTables.Add(pivot);
            PivotTableRefreshService.Refresh(CurrentWorkbook, sheet, pivot);
            return pivot;
        }

        private static void SetPivotSourceRow(Sheet sheet, uint row, string region, string quarter, double amount)
        {
            sheet.SetCell(CellAddress.Parse($"A{row}", sheet.Id), new TextValue(region));
            sheet.SetCell(CellAddress.Parse($"B{row}", sheet.Id), new TextValue(quarter));
            sheet.SetCell(CellAddress.Parse($"C{row}", sheet.Id), new NumberValue(amount));
        }

        public void SelectWholeColumns(uint startCol, uint endCol)
        {
            var sheetId = CurrentSheet.Id;
            _window.SheetGrid.SelectedRange = new GridRange(
                new CellAddress(sheetId, 1, startCol),
                new CellAddress(sheetId, CellAddress.MaxRow, endCol));
        }

        public LifecycleSnapshot CaptureLifecycle() =>
            new(_window.Session.DirtyGeneration, NavigationRevision);

        public void AssertLifecycleAdvanced(LifecycleSnapshot before, bool expectRepeatable = true)
        {
            _window.Session.IsDirty.Should().BeTrue();
            _window.Session.DirtyGeneration.Should().Be(before.DirtyGeneration + 1);
            NavigationRevision.Should().BeGreaterThan(before.NavigationRevision);
            Sibling.RefreshCount.Should().Be(1);
            _commandBus.GetUndoStackDepth(CurrentWorkbook.Id).Should().Be(1);
            _commandBus.CanRepeat(CurrentWorkbook.Id).Should().Be(expectRepeatable);
        }

        public void Invoke(string methodName, params object?[] arguments)
        {
            var method = typeof(MainWindow).GetMethod(methodName, PrivateInstance)
                         ?? throw new MissingMethodException(nameof(MainWindow), methodName);
            method.Invoke(_window, arguments);
            PumpDispatcher();
        }

        public bool Undo()
        {
            var result = _window.ExecuteUndo();
            PumpDispatcher();
            return result;
        }

        private ulong NavigationRevision => (ulong)_navigationRevisionField.GetValue(_window)!;

        private static FieldInfo GetField(string fieldName) =>
            typeof(MainWindow).GetField(fieldName, PrivateInstance)
            ?? throw new MissingFieldException(nameof(MainWindow), fieldName);

        public void Dispose()
        {
            _registry.Unregister(Sibling);
            MainWindowTestCleanup.CloseWithoutSavePrompt(_window);
            PumpDispatcher();
        }
    }

    // r446: delegates to the one fixed implementation -- see DispatcherTestPump.
    private static void PumpDispatcher() => DispatcherTestPump.PumpDispatcher();
}
