extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Exercises the shipping pickers and their application/model effects, without capture substitutes.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingSlicerTimelineDialogBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BlankFieldAndCaption_KeepTheShippingPickerOpenWithoutMutation(bool timeline) => Run(async fixture =>
    {
        var dialog = await fixture.OpenAsync(timeline);
        var prefix = Prefix(timeline);
        var field = Find<ComboBox>(dialog, prefix + "FieldList");
        var caption = Find<TextBox>(dialog, prefix + "CaptionBox");
        field.Text = " ";
        caption.Text = "New control";

        Click(dialog, prefix + "OkButton");
        await DrainAsync();
        await AssertRejectedAsync(fixture, dialog, timeline,
            UiText.Get(timeline ? "PivotSlicerTimeline_SelectDateFieldToConnect" : "PivotSlicerTimeline_SelectFieldToConnect"));

        field.Text = timeline ? "Date" : "Region";
        caption.Text = " ";
        Click(dialog, prefix + "OkButton");
        await DrainAsync();
        await AssertRejectedAsync(fixture, dialog, timeline,
            UiText.Get(timeline ? "PivotSlicerTimeline_EnterTimelineCaption" : "PivotSlicerTimeline_EnterSlicerCaption"));
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(caption);

        Click(dialog, prefix + "CancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task UnknownSourceField_ReportsCommandRejectionWithoutClosingOrMutation(bool timeline) => Run(async fixture =>
    {
        var dialog = await fixture.OpenAsync(timeline);
        var prefix = Prefix(timeline);
        Find<ComboBox>(dialog, prefix + "FieldList").Text = "Missing field";
        Find<TextBox>(dialog, prefix + "CaptionBox").Text = "Rejected control";

        Click(dialog, prefix + "OkButton");
        await DrainAsync();
        dialog.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        var warning = Find<TextBlock>(dialog, prefix + "WarningText");
        warning.IsVisible.Should().BeTrue();
        warning.Text.Should().NotBeNullOrWhiteSpace();
        fixture.AssertUnchanged();

        Click(dialog, prefix + "CancelButton");
        await fixture.AwaitClosedAsync();
        fixture.AssertUnchanged();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Cancel_WithValidInputs_DoesNotInsertOrAddHistory(bool timeline) => Run(async fixture =>
    {
        var dialog = await fixture.OpenAsync(timeline);
        var prefix = Prefix(timeline);
        Find<ComboBox>(dialog, prefix + "FieldList").Text = timeline ? "Date" : "Region";
        Find<TextBox>(dialog, prefix + "CaptionBox").Text = "Cancelled control";

        Click(dialog, prefix + "CancelButton");
        await fixture.AwaitClosedAsync();

        dialog.IsVisible.Should().BeFalse();
        fixture.AssertUnchanged();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Accept_InsertsConnectedModel_AndUndoRedoRestoresTheMutation(bool timeline) => Run(async fixture =>
    {
        var dialog = await fixture.OpenAsync(timeline);
        var prefix = Prefix(timeline);
        Find<ComboBox>(dialog, prefix + "FieldList").Text = timeline ? " Date " : " Region ";
        Find<TextBox>(dialog, prefix + "CaptionBox").Text = " Accepted control ";

        Click(dialog, prefix + "OkButton");
        await fixture.AwaitClosedAsync();

        dialog.IsVisible.Should().BeFalse();
        fixture.AssertInserted(timeline, "Accepted control");
        fixture.WorkbookSession.UndoStackDepth.Should().Be(fixture.InitialUndoDepth + 1);
        fixture.WorkbookSession.UndoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertUnchanged();
        fixture.WorkbookSession.RedoLastEdit().Success.Should().BeTrue();
        await DrainAsync();
        fixture.AssertInserted(timeline, "Accepted control");
    });

    [Fact]
    public Task Slicer_InsideAStructuredTable_ConnectsToTheTableColumn() => Run(async fixture =>
    {
        var session = fixture.WorkbookSession;
        var sheet = session.ActiveSheet;
        var table = new StructuredTableModel
        {
            Id = 41,
            Name = "PickerTable",
            DisplayName = "PickerTable",
            Range = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C3", sheet.Id)),
            HasAutoFilter = true,
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Region"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Date"));
        table.Columns.Add(new StructuredTableColumnModel(3, "Amount"));
        sheet.StructuredTables.Add(table);
        session.SelectCell(CellAddress.Parse("A2", sheet.Id));

        var dialog = await fixture.OpenAsync(timeline: false);
        Find<ComboBox>(dialog, "InsertSlicerFieldList").Text = "Region";
        Find<TextBox>(dialog, "InsertSlicerCaptionBox").Text = "Table region";
        Click(dialog, "InsertSlicerOkButton");
        await fixture.AwaitClosedAsync();

        var slicer = session.Workbook.Slicers.Single(item => item.Name == "Table region");
        slicer.SourceTableId.Should().Be(41);
        slicer.SourceTableColumnId.Should().Be(1);
        slicer.SourcePivotTableName.Should().BeNullOrEmpty();
        session.UndoLastEdit().Success.Should().BeTrue();
        fixture.AssertUnchanged();
    });

    [Fact]
    public Task Timeline_NonDateRejectionCanBeCorrectedInTheSameShippingPicker() => Run(async fixture =>
    {
        var dialog = await fixture.OpenAsync(timeline: true);
        Find<ComboBox>(dialog, "InsertTimelineFieldList").Text = "Region";
        Find<TextBox>(dialog, "InsertTimelineCaptionBox").Text = "Corrected timeline";

        Click(dialog, "InsertTimelineOkButton");
        await DrainAsync();
        await AssertRejectedAsync(fixture, dialog, timeline: true, "Timeline source field must contain dates.");

        Find<ComboBox>(dialog, "InsertTimelineFieldList").Text = "Date";
        Click(dialog, "InsertTimelineOkButton");
        await fixture.AwaitClosedAsync();

        dialog.IsVisible.Should().BeFalse();
        fixture.AssertInserted(timeline: true, "Corrected timeline");
        fixture.WorkbookSession.UndoStackDepth.Should().Be(fixture.InitialUndoDepth + 1);
    });

    private static async Task AssertRejectedAsync(PickerFixture fixture, Window dialog, bool timeline, string expectedMessage)
    {
        dialog.IsVisible.Should().BeTrue();
        fixture.PendingOpener!.IsCompleted.Should().BeFalse();
        var warning = Find<TextBlock>(dialog, Prefix(timeline) + "WarningText");
        warning.IsVisible.Should().BeTrue();
        warning.Text.Should().Be(expectedMessage);
        fixture.AssertUnchanged();
        if (dialog.OwnedWindows.OfType<Free.Shared.Shell.Avalonia.AvaloniaUserMessageDialog>().SingleOrDefault() is { } modal)
        {
            modal.Owner.Should().BeSameAs(dialog);
            modal.Title.Should().Be(dialog.Title);
            modal.MessageIcon.Should().Be(UserMessageIcon.Warning);
            modal.MessageButtons.Should().Be(UserMessageButtons.Ok);
            modal.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should().Contain(expectedMessage);
            modal.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await DrainAsync();
            dialog.OwnedWindows.Should().BeEmpty();
            fixture.AssertUnchanged();
        }
    }

    private static Task Run(Func<PickerFixture, Task> test) => Headless.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("freex-shipping-pivot-picker-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        PickerFixture? fixture = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));

            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new PickerFixture(window);
            await test(fixture);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        foreach (var dialog in window.OwnedWindows.ToArray())
                            dialog.Close();
                        await DrainAsync();
                        if (fixture?.PendingOpener is { } pending)
                            await pending;
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                        var windows = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        ((IEnumerable)windows.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(windows)!)
                            .Cast<ShippingMainWindow>().Should().NotContain(window);
                    }
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed class PickerFixture
    {
        private readonly ShippingMainWindow _window;
        private readonly SlicerModel[] _initialSlicers;
        private readonly TimelineModel[] _initialTimelines;
        private readonly PivotTableModel _pivot;

        public PickerFixture(ShippingMainWindow window)
        {
            _window = window;
            WorkbookSession = (WorkbookSession)typeof(ShippingMainWindow)
                .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var sheet = WorkbookSession.Workbook.AddSheet("PickerSource");
            sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
            sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Date"));
            sheet.SetCell(CellAddress.Parse("C1", sheet.Id), new TextValue("Amount"));
            sheet.SetCell(CellAddress.Parse("A2", sheet.Id), new TextValue("North"));
            sheet.SetCell(CellAddress.Parse("B2", sheet.Id), DateTimeValue.FromDateTime(new DateTime(2026, 1, 5)));
            sheet.SetCell(CellAddress.Parse("C2", sheet.Id), new NumberValue(10));
            sheet.SetCell(CellAddress.Parse("A3", sheet.Id), new TextValue("South"));
            sheet.SetCell(CellAddress.Parse("B3", sheet.Id), DateTimeValue.FromDateTime(new DateTime(2026, 2, 2)));
            sheet.SetCell(CellAddress.Parse("C3", sheet.Id), new NumberValue(30));
            _pivot = new PivotTableModel
            {
                Name = "PickerPivot",
                CacheId = 1,
                SourceRange = new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C3", sheet.Id)),
                TargetRange = new GridRange(CellAddress.Parse("E3", sheet.Id), CellAddress.Parse("G8", sheet.Id)),
            };
            _pivot.RowFields.Add(new PivotFieldModel(0));
            _pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
            sheet.PivotTables.Add(_pivot);
            WorkbookSession.SelectSheet(sheet.Id);
            WorkbookSession.SelectCell(CellAddress.Parse("E3", sheet.Id));
            _initialSlicers = WorkbookSession.Workbook.Slicers.ToArray();
            _initialTimelines = WorkbookSession.Workbook.Timelines.ToArray();
            InitialUndoDepth = WorkbookSession.UndoStackDepth;
        }

        public WorkbookSession WorkbookSession { get; }
        public int InitialUndoDepth { get; }
        public Task? PendingOpener { get; private set; }

        public async Task<Window> OpenAsync(bool timeline)
        {
            PendingOpener = (Task)typeof(ShippingMainWindow)
                .GetMethod(timeline ? "ShowInsertTimelineDialogAsync" : "ShowInsertSlicerDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, null)!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be(Prefix(timeline) + "Dialog");
            dialog.Owner.Should().BeSameAs(_window);
            return dialog;
        }

        public async Task AwaitClosedAsync()
        {
            await PendingOpener!;
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty();
        }

        public void AssertUnchanged()
        {
            WorkbookSession.Workbook.Slicers.Should().Equal(_initialSlicers);
            WorkbookSession.Workbook.Timelines.Should().Equal(_initialTimelines);
            WorkbookSession.UndoStackDepth.Should().Be(InitialUndoDepth);
        }

        public void AssertInserted(bool timeline, string expectedName)
        {
            if (timeline)
            {
                WorkbookSession.Workbook.Slicers.Should().Equal(_initialSlicers);
                WorkbookSession.Workbook.Timelines.Should().HaveCount(_initialTimelines.Length + 1);
                var inserted = WorkbookSession.Workbook.Timelines.Single(item => item.Name == expectedName);
                inserted.SourcePivotTableName.Should().Be(_pivot.Name);
                inserted.SourceFieldName.Should().Be("Date");
                inserted.StartDate.Should().Be("2026-01-05");
                inserted.EndDate.Should().Be("2026-02-02");
                inserted.DrawingAnchor.Should().NotBeNull();
            }
            else
            {
                WorkbookSession.Workbook.Timelines.Should().Equal(_initialTimelines);
                WorkbookSession.Workbook.Slicers.Should().HaveCount(_initialSlicers.Length + 1);
                var inserted = WorkbookSession.Workbook.Slicers.Single(item => item.Name == expectedName);
                inserted.SourcePivotTableName.Should().Be(_pivot.Name);
                inserted.SourceFieldName.Should().Be("Region");
                inserted.DrawingAnchor.Should().NotBeNull();
            }
        }
    }

    private static string Prefix(bool timeline) => timeline ? "InsertTimeline" : "InsertSlicer";

    private static T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static void Click(Window dialog, string id) =>
        Find<Button>(dialog, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class ShippingPivotPickerWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
