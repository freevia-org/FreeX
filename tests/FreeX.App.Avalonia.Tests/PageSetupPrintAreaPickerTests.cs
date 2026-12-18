using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using FluentAssertions;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PageSetupPrintAreaPickerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task EnterKeepsAllSelectedAreasAndEscapeRestoresOriginal()
    {
        await Session.Dispatch(() =>
        {
            using var workbookSession = new WorkbookSessionFactory().CreateNew(viewportHeight: 720, viewportWidth: 1120);
            var window = new MainWindow([], workbookSession);
            var dialog = new Window();
            var target = new TextBox { Text = "A1" };
            var picker = new Button();
            dialog.Content = new StackPanel { Children = { target, picker } };
            try
            {
                window.Show();
                dialog.Show();
                SetPrivateField(window, "_isDialogRangeInteractionProbe", true);
                typeof(MainWindow).GetMethod("AttachDialogRangePicker", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [dialog, picker, target, "range.page-setup.print-area"]);
                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var sheet = window.Session.ActiveSheet;
                var first = GridRange.Parse("B2:C3", sheet.Id);
                var second = GridRange.Parse("F8:G9", sheet.Id);
                window.Session.SelectRanges(first, [first, second]);
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                target.Text.Should().Be("$B$2:$C$3,$F$8:$G$9");

                picker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Session.SelectRange(GridRange.Parse("D4:E5", sheet.Id));
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                target.Text.Should().Be("$B$2:$C$3,$F$8:$G$9");
            }
            finally
            {
                dialog.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public void PrintAreaFormatterSupportsR1C1()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet");
        var areas = new[] { GridRange.Parse("B2:C3", sheet.Id), GridRange.Parse("F8:G9", sheet.Id) };
        var formatted = DialogRangeSelectionFormatter.FormatPrintAreas(areas, true);
        formatted.Should().Be("R2C2:R3C3,R8C6:R9C7");
        PageSetupDialogModel.TryParsePrintAreas(formatted, sheet.Id, out var parsed).Should().BeTrue();
        parsed.Should().Equal(areas);
    }

    private static void SetPrivateField(MainWindow window, string name, bool value)
    {
        var type = typeof(MainWindow);
        if (type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) is { } field)
            field.SetValue(window, value);
        else
            type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(window, value);
    }
}
