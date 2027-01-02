using System.Reflection;
using System.Threading;
using Avalonia.Headless;
using Free.Shared.Ribbon.Avalonia;
using FreeX.Core.Model;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ValidationInputMessageParityTests
{
    [Fact]
    public async Task LongValidationListRemainsAvailableInTheWorksheetDropdown()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var target = new CellAddress(sheet.Id, 1, 2);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("First"));
                sheet.SetCell(new CellAddress(sheet.Id, 32767, 1), new TextValue("Last"));
                sheet.SetCell(target, new TextValue("Last"));
                sheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(target, target), Type = DvType.List,
                    Formula1 = "=$A$1:$A$32768", ShowDropdown = true
                });
                window.Session.SelectCell(target);
                Assert.True(DataValidationDropdownPlanner.TryPlan(window.Session.Workbook, sheet, target,
                    new(0, 0, 64, 20), out var plan));
                var dropdown = (global::Avalonia.Controls.ComboBox)typeof(MainWindow)
                    .GetMethod("CreateDataValidationDropdown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [plan, 16d, 20d])!;
                Assert.Equal(32767, dropdown.Items.Count);
                Assert.Equal("Last", dropdown.SelectedItem);
                Assert.Equal("Last", dropdown.Items[32766]);
                Assert.NotNull(dropdown.SelectionBoxItemTemplate);
                var selectionVisual = Assert.IsType<global::Avalonia.Controls.Border>(dropdown.SelectionBoxItemTemplate.Build("Last"));
                Assert.Equal(0, selectionVisual.Width);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ValidationStatusFollowsActiveCellWithinASelection()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var b1 = new CellAddress(sheet.Id, 1, 2);
                var range = new GridRange(a1, b1);
                sheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(b1, b1), ShowInputMessage = true,
                    PromptTitle = "Input", PromptMessage = "Use a number"
                });
                var refresh = typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                window.Session.SelectRanges(range, [range], b1);
                refresh.Invoke(window, ["Ready"]);
                Assert.Equal("Input: Use a number", window.StatusTextForTest.Text);
                window.Session.SelectRanges(range, [range], a1);
                refresh.Invoke(window, ["Ready"]);
                Assert.Equal(UiText.Get("MainLoc_Ready"), window.StatusTextForTest.Text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectionShowsValidationPromptInStatusAndPreservesTransientMessages()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                var a1 = new CellAddress(sheet.Id, 1, 1);
                var b1 = new CellAddress(sheet.Id, 1, 2);
                sheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(a1, a1),
                    ShowInputMessage = true,
                    PromptTitle = "Input",
                    PromptMessage = "Use a number"
                });
                var refresh = typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                window.Session.SelectCell(a1);
                refresh.Invoke(window, ["Ready"]);
                Assert.Equal("Input: Use a number", window.StatusTextForTest.Text);

                // Some shell refreshes reuse the displayed status text.
                var displayedPrompt = window.StatusTextForTest.Text!;
                window.Session.SelectCell(b1);
                refresh.Invoke(window, [displayedPrompt]);
                Assert.Equal(UiText.Get("MainLoc_Ready"), window.StatusTextForTest.Text);

                window.Session.SelectCell(a1);
                refresh.Invoke(window, ["Ready"]);
                refresh.Invoke(window, ["Operation completed"]);
                Assert.Equal("Operation completed", window.StatusTextForTest.Text);

                window.Session.SelectCell(b1);
                refresh.Invoke(window, ["Ready"]);
                Assert.Equal(UiText.Get("MainLoc_Ready"), window.StatusTextForTest.Text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
