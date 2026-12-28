using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using FluentAssertions;
using Free.Shared.Ribbon;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class NumberFormatRibbonSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task GalleryChoicesApplyTheirCodeAndRemainSelectedAfterRefresh()
    {
        await Session.Dispatch(() =>
        {
            // Wide enough to keep Number expanded in the headless font, which is wider than the real one.
            var window = new MainWindow([]) { Width = 1700 };
            window.Show();
            try
            {
                var ribbon = (Control)typeof(MainWindow).GetField("_ribbonControl", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                var combo = ribbon.GetLogicalDescendants().OfType<ComboBox>().First(box => Equals(box.Tag, "Number Format"));
                var choices = HomeNumberFormatGalleryPlanner.Choices;
                for (var index = 1; index < choices.Count - 1; index++)
                {
                    var choice = choices[index];
                    combo.SelectedIndex = index;
                    var expected = HomeNumberFormatDropdownPlanner.ResolveDefaultOptionCode(HomeNumberFormatDropdownPlanner.FindByValueOrLegacyLabel(choice.Value)!);
                    window.Session.SelectedRangeStartNumberFormat.Should().Be(expected);
                    combo.SelectedItem.Should().Be(choice);
                    combo.Text.Should().Be(choice.Label);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
