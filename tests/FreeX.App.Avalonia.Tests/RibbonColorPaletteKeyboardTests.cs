using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RibbonColorPaletteKeyboardTests
{
    [Fact]
    public Task ArrowKeysNavigatePaletteRowsAndActions() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(() =>
            {
                var target = new Button { Content = "Palette" };
                var window = new Window { Width = 500, Height = 400, Content = target };
                var recent = new RecentColorsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
                var flyout = RibbonColorPaletteFlyout.Create(WorkbookTheme.Office, recent, "Automatic",
                    () => { }, (_, _) => { }, "More", () => Task.FromResult<CellColor?>(null));
                try
                {
                    window.Show();
                    flyout.ShowAt(target);
                    Dispatcher.UIThread.RunJobs();
                    var root = (StackPanel)((Border)flyout.Content!).Child!;
                    var theme = root.Children.OfType<Grid>().First();
                    Button Swatch(int col, int row) => theme.Children.OfType<Button>()
                        .Single(button => Grid.GetColumn(button) == col && Grid.GetRow(button) == row);
                    void Press(Button button, Key key)
                    {
                        button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
                        Dispatcher.UIThread.RunJobs();
                    }

                    Swatch(0, 0).IsFocused.Should().BeTrue();
                    Press(Swatch(0, 0), Key.Right);
                    Swatch(1, 0).IsFocused.Should().BeTrue();
                    Press(Swatch(1, 0), Key.Down);
                    Swatch(1, 1).IsFocused.Should().BeTrue();
                    Press(Swatch(1, 1), Key.Up);
                    var lastRow = theme.Children.OfType<Button>().Max(Grid.GetRow);
                    var lastTheme = Swatch(1, lastRow);
                    lastTheme.Focus();
                    var standard = root.Children.OfType<Grid>().Last().Children.OfType<Button>().ToArray();
                    Press(lastTheme, Key.Down);
                    standard[1].IsFocused.Should().BeTrue();
                    Press(standard[1], Key.Down);
                    root.Children.OfType<Button>().Last().IsFocused.Should().BeTrue();
                    Press(root.Children.OfType<Button>().Last(), Key.Up);
                    standard[1].IsFocused.Should().BeTrue();
                    Press(standard[1], Key.Up);
                    lastTheme.IsFocused.Should().BeTrue();
                    Press(lastTheme, Key.Home);
                    var top = root.Children.OfType<Button>().First();
                    top.IsFocused.Should().BeTrue();
                    Press(top, Key.End);
                    root.Children.OfType<Button>().Last().IsFocused.Should().BeTrue();
                }
                finally
                {
                    flyout.Hide();
                    window.Close();
                }
                return true;
            }, CancellationToken.None);
}
