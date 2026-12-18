using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class TextEntryPickListLifetimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task DismissedPickList_RemovesTemporaryArrow_AndCanReopen()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                var sheet = window.Session.Workbook.AddSheet("PickListLifetime");
                window.Session.SelectSheet(sheet.Id);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("North"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("South"));
                window.Session.SelectCell(new CellAddress(sheet.Id, 3, 1));
                window.RebuildSheetGridForTest();

                var open = typeof(MainWindow).GetMethod("OpenTextEntryPickListDropdown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var active = typeof(MainWindow).GetField("_activeDataValidationDropdown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                ((bool)open.Invoke(window, null)!).Should().BeTrue();
                var dropdown = (ComboBox)active.GetValue(window)!;
                var overlay = (Canvas)dropdown.Parent!;
                overlay.Children.Should().Contain(dropdown);
                dropdown.IsDropDownOpen.Should().BeTrue();

                dropdown.IsDropDownOpen = false;
                overlay.Children.Should().NotContain(dropdown);
                active.GetValue(window).Should().BeNull();
                sheet.GetValue(3, 1).Should().BeOfType<BlankValue>();

                ((bool)open.Invoke(window, null)!).Should().BeTrue();
                var reopened = (ComboBox)active.GetValue(window)!;
                reopened.Should().NotBeSameAs(dropdown);
                reopened.SelectedItem = "South";
                sheet.GetValue(3, 1).Should().Be(new TextValue("South"));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
