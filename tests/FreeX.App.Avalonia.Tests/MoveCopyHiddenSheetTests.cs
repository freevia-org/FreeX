using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MoveCopyHiddenSheetTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task Dialog_UsesWorkbookIndicesWithHiddenSheets(bool moveToEnd, bool copy) =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var workbook = window.Session.Workbook;
            var first = window.Session.ActiveSheet;
            var hidden = workbook.AddSheet("Hidden");
            var b = workbook.AddSheet("B");
            var veryHidden = workbook.AddSheet("VeryHidden");
            var c = workbook.AddSheet("C");
            hidden.IsHidden = true;
            veryHidden.IsHidden = true;
            veryHidden.IsVeryHidden = true;
            var original = workbook.Sheets.Select(sheet => sheet.Id).ToArray();
            var source = moveToEnd ? b : c;
            window.Session.SelectSheet(source.Id);
            window.Show();
            try
            {
                var open = (Task)typeof(MainWindow)
                    .GetMethod("ShowMoveOrCopySheetDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null)!;
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                Window? dialog;
                do
                {
                    dialog = window.OwnedWindows.FirstOrDefault(w => w.IsVisible &&
                        AutomationProperties.GetAutomationId(w) == "MoveCopySheetDialog");
                    if (dialog is not null)
                        break;
                    await Task.Delay(25);
                } while (DateTimeOffset.UtcNow < deadline);
                dialog.Should().NotBeNull();
                var list = dialog!.GetVisualDescendants().OfType<ListBox>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == "MoveCopySheetBeforeSheetList");
                list.ItemsSource!.Cast<string>().Take(workbook.Sheets.Count)
                    .Should().Equal(first.Name, hidden.Name, b.Name, veryHidden.Name, c.Name);
                list.SelectedIndex.Should().Be(moveToEnd ? 2 : 4, "the default is the source's workbook index");
                list.SelectedIndex = moveToEnd ? workbook.Sheets.Count : 2;
                dialog.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = copy;
                var ok = dialog.GetVisualDescendants().OfType<Button>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == "MoveCopySheetOkButton");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, ok));
                await open.WaitAsync(TimeSpan.FromSeconds(5));

                if (copy)
                {
                    workbook.Sheets.Count.Should().Be(original.Length + 1);
                    var copied = workbook.Sheets[2];
                    original.Should().NotContain(copied.Id);
                    workbook.Sheets.Where(sheet => sheet.Id != copied.Id).Select(sheet => sheet.Id)
                        .Should().Equal(original);
                }
                else
                {
                    var expected = moveToEnd
                        ? new[] { first.Id, hidden.Id, veryHidden.Id, c.Id, b.Id }
                        : new[] { first.Id, hidden.Id, c.Id, b.Id, veryHidden.Id };
                    workbook.Sheets.Select(sheet => sheet.Id).Should().Equal(expected);
                }

                window.Session.UndoLastEdit().Success.Should().BeTrue();
                workbook.Sheets.Select(sheet => sheet.Id).Should().Equal(original);
                hidden.IsHidden.Should().BeTrue();
                veryHidden.IsVeryHidden.Should().BeTrue();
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
}
