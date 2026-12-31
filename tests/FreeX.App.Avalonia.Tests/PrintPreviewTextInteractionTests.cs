using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewTextInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(CellGradientFillType.Linear)]
    [InlineData(CellGradientFillType.Path)]
    public Task PreviewPaintsWorksheetCellGradient(CellGradientFillType type) => Run(async (window, _) =>
    {
        var sheet = window.Session.ActiveSheet;
        var cell = Cell.FromValue(new TextValue("Gradient"));
        cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
        {
            GradientFill = new CellGradientFill
            {
                Type = type, Degree = 90, Left = .2, Right = .4,
                Stops = [new(0, new CellColor(255, 0, 0)), new(1, new CellColor(0, 0, 255))]
            }
        });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
        var dialog = await OpenPreviewAsync(window);
        var gradients = dialog.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Rectangle>()
            .Select(rect => rect.Fill).OfType<IGradientBrush>()
            .Where(brush => brush.GradientStops.Any(stop => stop.Color == Color.FromRgb(255, 0, 0)));
        var gradient = gradients.Should().ContainSingle().Subject;
        if (type == CellGradientFillType.Linear)
            gradient.Should().BeOfType<LinearGradientBrush>();
        else
            gradient.Should().BeOfType<RadialGradientBrush>();
    });

    [Fact]
    public Task PreviewPaintsWorksheetCellHatch() => Run(async (window, _) =>
    {
        var sheet = window.Session.ActiveSheet;
        var cell = Cell.FromValue(new TextValue("Pattern"));
        cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
        {
            FillColor = new CellColor(10, 20, 30), FillPatternStyle = CellFillPatternStyle.LightTrellis,
            FillPatternColor = new CellColor(200, 150, 100)
        });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
        var dialog = await OpenPreviewAsync(window);
        var hatch = dialog.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Rectangle>()
            .Select(rect => rect.Fill).OfType<DrawingBrush>()
            .Where(brush => brush.Drawing is DrawingGroup group && group.Children.OfType<GeometryDrawing>()
                .Any(drawing => drawing.Pen?.Brush is ISolidColorBrush pen && pen.Color == Color.FromRgb(200, 150, 100)));
        hatch.Should().ContainSingle();
    });

    [Theory]
    [InlineData(RawInputModifiers.Meta)]
    [InlineData(RawInputModifiers.Control)]
    public Task ModalPreviewToolbarFocus_SelectsAndCopiesPageText(RawInputModifiers modifier) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Beta"));
            var dialog = await OpenPreviewAsync(window);
            var canvas = dialog.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Single();
            Find<Button>(dialog, "PrintPreviewZoomInButton").Focus();
            canvas.HasSelection.Should().BeFalse();
            dialog.KeyPress(Key.A, modifier, PhysicalKey.A, null);
            dialog.KeyRelease(Key.A, modifier, PhysicalKey.A, null);
            canvas.HasSelection.Should().BeTrue();
            dialog.KeyPress(Key.C, modifier, PhysicalKey.C, null);
            dialog.KeyRelease(Key.C, modifier, PhysicalKey.C, null);
            await DrainAsync();
            clipboard.Text.Should().Contain("Alpha").And.Contain("Beta");
        });

    [Theory]
    [InlineData(false, RawInputModifiers.Meta)]
    [InlineData(true, RawInputModifiers.Control)]
    public Task SelectAllCopiesTheFocusedPreviewPage(bool backstage, RawInputModifiers modifier) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Beta"));
            Window host;
            if (backstage)
            {
                typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);
                await DrainAsync();
                host = window;
            }
            else
                host = await OpenPreviewAsync(window);

            var canvas = host.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().First();
            canvas.Focus();
            host.KeyPress(Key.A, modifier, PhysicalKey.A, null);
            host.KeyRelease(Key.A, modifier, PhysicalKey.A, null);
            canvas.HasSelection.Should().BeTrue();
            host.KeyPress(Key.C, modifier, PhysicalKey.C, null);
            host.KeyRelease(Key.C, modifier, PhysicalKey.C, null);
            await DrainAsync();
            clipboard.Text.Should().Contain("Alpha").And.Contain("Beta");
            sheet.GetValue(new CellAddress(sheet.Id, 1, 1)).Should().Be(new TextValue("Alpha"));
        });

    [Fact]
    public Task FindNavigatesPrintedPagesHighlightsMatchesAndSupportsCopy() =>
        Run(async (window, clipboard) =>
        {
            var workbook = window.Session.Workbook;
            var first = window.Session.ActiveSheet;
            first.SetCell(new CellAddress(first.Id, 1, 1), new TextValue("Needle needle"));
            var second = workbook.AddSheet("Second");
            second.SetCell(new CellAddress(second.Id, 1, 1), new TextValue("Second sheet"));
            second.SetCell(new CellAddress(second.Id, 38, 1), new TextValue("lower NEEDLE"));

            var dialog = await OpenPreviewAsync(window);
            await PrintPreviewToolbarTestSupport.ExpandPageRowAsync(dialog);
            Find<ComboBox>(dialog, "PrintPreviewSettingsPrintWhatBox").SelectedIndex = (int)PrintWhat.EntireWorkbook;
            await DrainAsync();
            var query = Find<TextBox>(dialog, "PrintPreviewFindBox");
            var status = Find<TextBlock>(dialog, "PrintPreviewFindStatus");
            AutomationProperties.GetLiveSetting(status).Should().Be(
                OperatingSystem.IsMacOS() ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);
            var next = Find<Button>(dialog, "PrintPreviewFindNextButton");
            var previous = Find<Button>(dialog, "PrintPreviewFindPreviousButton");
            var copy = Find<Button>(dialog, "PrintPreviewCopyButton");
            next.IsEnabled.Should().BeFalse();
            copy.IsEnabled.Should().BeFalse();

            dialog.KeyPress(Key.F, RawInputModifiers.Meta, PhysicalKey.F, null);
            dialog.KeyRelease(Key.F, RawInputModifiers.Meta, PhysicalKey.F, null);
            query.IsFocused.Should().BeTrue();
            query.Text = "needle";
            await DrainAsync();
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            dialog.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            SelectedRun(dialog).SelectedText.Should().Be("Needle");
            Find<TextBox>(dialog, PrintPreviewDialogPlanner.PageNumberBoxAutomationId).Text.Should().Be("1");

            Click(next);
            SelectedRun(dialog).SelectedText.Should().Be("needle");
            Click(next);
            await DrainAsync();
            SelectedRun(dialog).SelectedText.Should().Be("NEEDLE");
            Find<TextBox>(dialog, PrintPreviewDialogPlanner.PageNumberBoxAutomationId).Text.Should().Be("2");
            var pageScroll = Find<Border>(dialog, PrintPreviewDialogPlanner.PageHostAutomationId)
                .Child.Should().BeOfType<ScrollViewer>().Subject;
            pageScroll.Offset.Y.Should().BeGreaterThan(0, "the matching text starts below the visible portion of page two");
            Click(copy);
            clipboard.Text.Should().Be("NEEDLE");

            Click(previous);
            await DrainAsync();
            SelectedRun(dialog).SelectedText.Should().Be("needle");
            Find<TextBox>(dialog, PrintPreviewDialogPlanner.PageNumberBoxAutomationId).Text.Should().Be("1");
            query.Text = "missing text";
            await DrainAsync();
            Click(next);
            status.Text.Should().Be(UiText.Get("MainLoc_NoMatchesFound"));
            copy.IsEnabled.Should().BeFalse();
            query.Text = "needle";
            await DrainAsync();
            status.Text.Should().BeEmpty();
        });

    [Fact]
    public Task FindAndCopyAcrossRichTextFormatting() => Run(async (window, clipboard) =>
    {
        var sheet = window.Session.ActiveSheet;
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Hello world"));
        sheet.RichTextRuns[address] =
        [
            new CellTextRun("Hello ", true, null, null, null, null, null, null),
            new CellTextRun("world", null, true, null, null, null, null, null)
        ];

        var dialog = await OpenPreviewAsync(window);
        Find<TextBox>(dialog, "PrintPreviewFindBox").Text = "lo wor";
        await DrainAsync();
        Click(Find<Button>(dialog, "PrintPreviewFindNextButton"));
        await DrainAsync();
        var copy = Find<Button>(dialog, "PrintPreviewCopyButton");
        copy.IsEnabled.Should().BeTrue();
        Click(copy);
        clipboard.Text.Should().Be("lo wor");
    });

    [Fact]
    public Task FindAndCopyAcrossPlainTextLines() => Run(async (window, clipboard) =>
    {
        var sheet = window.Session.ActiveSheet;
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("Hello world"));
        cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { WrapText = true });
        sheet.SetCell(address, cell);
        sheet.ColumnWidths[1] = 4;
        var dialog = await OpenPreviewAsync(window);
        Find<TextBox>(dialog, "PrintPreviewFindBox").Text = "lo wor";
        await DrainAsync();
        Click(Find<Button>(dialog, "PrintPreviewFindNextButton"));
        await DrainAsync();
        var copy = Find<Button>(dialog, "PrintPreviewCopyButton");
        copy.IsEnabled.Should().BeTrue();
        Click(copy);
        clipboard.Text.Should().Be("lo wor");
    });

    [Fact]
    public Task FindOptionsDropDownListsTheWpfRowsAndMatchCaseChangesTheSearch() =>
        Run(async (window, _) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Needle needle"));
            var dialog = await OpenPreviewAsync(window);
            await PrintPreviewToolbarTestSupport.ExpandPageRowAsync(dialog);
            var query = Find<TextBox>(dialog, "PrintPreviewFindBox");
            var optionsButton = Find<Button>(dialog, "PrintPreviewFindOptionsButton");

            optionsButton.ContextMenu.Should().NotBeNull();
            var menu = optionsButton.ContextMenu!;
            var rows = menu.ItemsSource.Should().BeAssignableTo<IEnumerable<MenuItem>>().Subject.ToArray();
            rows.Select(row => row.Header).Should().Equal(
                "Match _whole word only", "Match _case", "Match _diacritic", "Match _kashida", "Match _alef hamza");
            rows.Should().OnlyContain(row => row.ToggleType == MenuItemToggleType.CheckBox && !row.IsChecked && row.IsEnabled);
            rows.Select(row => AutomationProperties.GetAutomationId(row)).Should().Equal(
                PrintPreviewSurfacePlanner.CreateFindOptionPlans().Select(plan => plan.AutomationId));
            optionsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await DrainAsync();
            menu.IsOpen.Should().BeTrue();
            menu.Close();

            query.Focus();
            query.Text = "needle";
            await DrainAsync();
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            dialog.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            SelectedRun(dialog).SelectedText.Should().Be("Needle", "match case is off by default");

            rows[1].IsChecked = true;
            rows[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            await DrainAsync();
            dialog.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Should().OnlyContain(run => run.SelectionStart == run.SelectionEnd, "changing an option drops the previous hit");
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            dialog.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            var run = SelectedRun(dialog);
            run.SelectedText.Should().Be("needle");
            run.SelectionStart.Should().Be(7);
        });

    [Fact]
    public Task BackstagePreviewShortcuts_FindAndCopyWithoutEditingWorksheet() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(address, new TextValue("Preview needle"));
            typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            await DrainAsync();

            var query = Find<TextBox>(window, "BackstagePrintFindBox");
            var canvas = window.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().First();
            canvas.Focus();
            window.KeyPress(Key.F, RawInputModifiers.Meta, PhysicalKey.F, null);
            window.KeyRelease(Key.F, RawInputModifiers.Meta, PhysicalKey.F, null);
            query.IsFocused.Should().BeTrue();
            query.Text = "needle";
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await DrainAsync();
            canvas.HasSelection.Should().BeTrue();

            canvas.Focus();
            window.KeyPress(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            window.KeyRelease(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            await DrainAsync();
            clipboard.Text.Should().Be("needle");
            sheet.GetValue(address).Should().Be(new TextValue("Preview needle"));
        });

    [Fact]
    public Task BackstagePreviewReleasesResourcesOnDetachAndRebuildsOnAttach() =>
        Run(async (window, _) =>
        {
            typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            await DrainAsync();
            var workspace = Find<Grid>(window, "BackstagePrintWorkspace");
            var parent = workspace.Parent.Should().BeOfType<StackPanel>().Subject;
            var canvas = workspace.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().First();
            var resource = new TrackingDisposable();
            canvas.Own(resource);
            var index = parent.Children.IndexOf(workspace);
            parent.Children.Remove(workspace);
            await DrainAsync();
            resource.Disposed.Should().BeTrue();
            parent.Children.Insert(index, workspace);
            await DrainAsync();
            workspace.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Should()
                .NotContain(canvas);
        });

    private sealed class TrackingDisposable : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public Task BackstageFindAcrossRunsClearsSelectionAndStatusWhenQueryChanges() =>
        Run(async (window, _) =>
        {
            var sheet = window.Session.ActiveSheet;
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(address, new TextValue("Hello world"));
            sheet.RichTextRuns[address] =
            [
                new CellTextRun("Hello ", true, null, null, null, null, null, null),
                new CellTextRun("world", null, true, null, null, null, null, null)
            ];
            typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            await DrainAsync();
            var query = Find<TextBox>(window, "BackstagePrintFindBox");
            var status = Find<TextBlock>(window, "BackstagePrintFindStatus");
            var copy = Find<Button>(window, "BackstagePrintCopyButton");
            void FindNext()
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            }
            query.Focus();
            query.Text = "lo wor";
            await DrainAsync();
            FindNext();
            await DrainAsync();
            window.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Single(c => c.HasSelection)
                .GetSelectedText().Should().Be("lo wor");
            copy.IsEnabled.Should().BeTrue();
            query.Text = "absent";
            await DrainAsync();
            copy.IsEnabled.Should().BeFalse();
            FindNext();
            status.Text.Should().Be(UiText.Get("MainLoc_NoMatchesFound"));
            query.Text = "world";
            await DrainAsync();
            status.Text.Should().BeEmpty();
            FindNext();
            await DrainAsync();
            window.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Single(c => c.HasSelection)
                .GetSelectedText().Should().Be("world");
        });

    [Fact]
    public Task BackstageFindShortcutsNavigateForwardAndBackward() =>
        Run(async (window, _) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("needle first"));
            sheet.SetCell(new CellAddress(sheet.Id, 100, 1), new TextValue("needle second"));
            typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            await DrainAsync();
            var query = Find<TextBox>(window, "BackstagePrintFindBox");
            query.Focus();
            query.Text = "needle";
            await DrainAsync();
            void Press(Key key, RawInputModifiers modifiers, PhysicalKey physical)
            {
                window.KeyPress(key, modifiers, physical, null);
                window.KeyRelease(key, modifiers, physical, null);
            }
            PrintPreviewTextCanvas Selected() => window.GetVisualDescendants()
                .OfType<PrintPreviewTextCanvas>().Single(canvas => canvas.HasSelection);

            Press(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter);
            await DrainAsync();
            var first = Selected();
            Press(Key.F3, RawInputModifiers.None, PhysicalKey.F3);
            await DrainAsync();
            var second = Selected();
            second.Should().NotBeSameAs(first);
            Press(Key.F3, RawInputModifiers.Shift, PhysicalKey.F3);
            await DrainAsync();
            Selected().Should().BeSameAs(first);
        });

    [Fact]
    public Task BackstageFindAcrossPagesClearsPreviousSelectionBeforeCopy() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("needle first"));
            sheet.SetCell(new CellAddress(sheet.Id, 100, 1), new TextValue("needle second"));
            typeof(MainWindow).GetMethod("ShowBackstagePrintPane", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            await DrainAsync();

            var query = Find<TextBox>(window, "BackstagePrintFindBox");
            query.Focus();
            query.Text = "needle";
            await DrainAsync();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await DrainAsync();
            var first = window.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Single(canvas => canvas.HasSelection);

            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await DrainAsync();
            first.HasSelection.Should().BeFalse();
            var selected = window.GetVisualDescendants().OfType<PrintPreviewTextCanvas>().Single(canvas => canvas.HasSelection);
            selected.GetSelectedText().Should().Be("needle");
            selected.Focus();
            window.KeyPress(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            window.KeyRelease(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            await DrainAsync();
            clipboard.Text.Should().Be("needle");
        });

    [Fact]
    public Task PointerSelectionAcrossPrintedCellsCopiesOnlyTheSelectedText() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Beta"));
            var dialog = await OpenPreviewAsync(window);
            var runs = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
            var alpha = runs.Single(run => run.Text == "Alpha");
            var beta = runs.Single(run => run.Text == "Beta");
            var start = PointAt(alpha, 2, dialog);
            var end = PointAt(beta, 2, dialog);

            dialog.MouseMove(start, RawInputModifiers.None);
            dialog.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
            dialog.MouseMove(end, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
            alpha.SelectedText.Should().Be("pha");
            beta.SelectedText.Should().Be("Be");

            dialog.KeyPress(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            dialog.KeyRelease(Key.C, RawInputModifiers.Meta, PhysicalKey.C, null);
            clipboard.Text.Should().Be("pha\tBe");
        });

    [Fact]
    public Task KeyboardSelectionMovesBetweenPrintedRowsAndReverses() =>
        Run(async (window, _) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Bravo"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Charlie"));
            var dialog = await OpenPreviewAsync(window);
            var runs = dialog.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
            var alpha = runs.Single(run => run.Text == "Alpha");
            var bravo = runs.Single(run => run.Text == "Bravo");
            var charlie = runs.Single(run => run.Text == "Charlie");
            var start = PointAt(alpha, 2, dialog);
            dialog.MouseMove(start, RawInputModifiers.None);
            dialog.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(start, MouseButton.Left, RawInputModifiers.None);

            void Press(Key key, PhysicalKey physical)
            {
                dialog.KeyPress(key, RawInputModifiers.Shift, physical, null);
                dialog.KeyRelease(key, RawInputModifiers.Shift, physical, null);
            }

            Press(Key.Down, PhysicalKey.ArrowDown);
            alpha.SelectedText.Should().Be("pha");
            bravo.SelectedText.Should().Be("Br");
            Press(Key.Down, PhysicalKey.ArrowDown);
            charlie.SelectedText.Should().Be("Ch");
            Press(Key.Up, PhysicalKey.ArrowUp);
            bravo.SelectedText.Should().Be("Br");
            charlie.SelectionStart.Should().Be(charlie.SelectionEnd);
        });

    [Fact]
    public Task KeyboardSelectionTraversesWrappedLinesWithinOneRun() =>
        Run(async (_, _) =>
        {
            var canvas = new PrintPreviewTextCanvas { Background = Brushes.White };
            var run = new SelectableTextBlock
            {
                Text = "alpha beta gamma delta epsilon",
                Width = 85,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap
            };
            Canvas.SetLeft(run, 10);
            Canvas.SetTop(run, 10);
            canvas.Children.Add(run);
            canvas.RegisterText(0, run);
            var dialog = new Window { Width = 200, Height = 200, Content = canvas };
            try
            {
                dialog.Show();
                await DrainAsync();
                run.TextLayout.TextLines.Count.Should().BeGreaterThan(2);
                var caret = run.TextLayout.HitTestTextPosition(2);
                var start = run.TranslatePoint(new Point(caret.X + 0.25, caret.Y + caret.Height / 2), dialog)!.Value;
                dialog.MouseMove(start, RawInputModifiers.None);
                dialog.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                dialog.MouseUp(start, MouseButton.Left, RawInputModifiers.None);

                void Press(Key key, PhysicalKey physical)
                {
                    dialog.KeyPress(key, RawInputModifiers.Shift, physical, null);
                    dialog.KeyRelease(key, RawInputModifiers.Shift, physical, null);
                }

                Press(Key.Down, PhysicalKey.ArrowDown);
                var firstEnd = run.SelectionEnd;
                firstEnd.Should().BeGreaterThan(run.TextLayout.TextLines[1].FirstTextSourceIndex);
                Press(Key.Down, PhysicalKey.ArrowDown);
                run.SelectionEnd.Should().BeGreaterThan(firstEnd);
                Press(Key.Up, PhysicalKey.ArrowUp);
                run.SelectionEnd.Should().Be(firstEnd);
                var secondLine = run.TextLayout.TextLines[1];
                Press(Key.Home, PhysicalKey.Home);
                run.SelectionEnd.Should().Be(secondLine.FirstTextSourceIndex);
                Press(Key.End, PhysicalKey.End);
                run.SelectionEnd.Should().Be(secondLine.FirstTextSourceIndex + secondLine.Length - secondLine.NewLineLength);
            }
            finally
            {
                dialog.Close();
            }
        });

    private static Task Run(Func<MainWindow, TestClipboard, Task> test) =>
        Session.Dispatch(async () =>
        {
            var clipboard = new TestClipboard();
            var window = new MainWindow(
                [], WorkbookShareSheetServiceFactory.Create("Share"), WorkbookFileAccessServiceFactory.Create(),
                new CupsPrintService(isSupportedOverride: false), clipboard);
            try
            {
                window.Show();
                window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true));
                await test(window, clipboard);
            }
            finally
            {
                foreach (var dialog in window.OwnedWindows.ToArray())
                    dialog.Close();

                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    private static async Task<Window> OpenPreviewAsync(MainWindow window)
    {
        var show = typeof(MainWindow).GetMethod("ShowPrintPreviewDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        _ = (Task)show.Invoke(window, [null, null, null])!;
        await DrainAsync();
        return window.OwnedWindows.Should().ContainSingle().Which;
    }

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static T Find<T>(Control root, string id) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static SelectableTextBlock SelectedRun(Window dialog) =>
        dialog.GetVisualDescendants().OfType<SelectableTextBlock>().Should()
            .ContainSingle(run => run.SelectionStart != run.SelectionEnd).Which;

    private static Point PointAt(SelectableTextBlock run, int offset, Window dialog)
    {
        var caret = run.TextLayout.HitTestTextPosition(offset);
        var point = new Point(caret.X + 0.25, run.Bounds.Height / 2);
        return run.TranslatePoint(point, dialog)!.Value;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class TestClipboard : IPlatformClipboard
    {
        public string? Text { get; private set; }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardReadResult<PlatformClipboardContent>.Empty());

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default)
        {
            Text = content.Text;
            return ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        }

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(PlatformClipboardWriteResult.Success());
    }
}
