using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FindReplaceTabMnemonicTests
{
    [Fact]
    public async Task EnglishAltKeys_SelectTheTabAndFocusItsSearchBox()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        await session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                await window.ShowReplaceDialogForTestAsync();
                var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "FindReplaceDialog");
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(c => AutomationProperties.GetAutomationId(c) == id);
                var tabs = Find<TabControl>("FindReplaceTabs");

                dialog.KeyPress(Key.D, RawInputModifiers.Alt, PhysicalKey.D, null);
                dialog.KeyRelease(Key.D, RawInputModifiers.Alt, PhysicalKey.D, null);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
                tabs.SelectedIndex.Should().Be(0);
                Find<TextBox>("FindReplaceFindBox").IsFocused.Should().BeTrue();

                dialog.KeyPress(Key.P, RawInputModifiers.Alt, PhysicalKey.P, null);
                dialog.KeyRelease(Key.P, RawInputModifiers.Alt, PhysicalKey.P, null);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Input);
                tabs.SelectedIndex.Should().Be(1);
                Find<TextBox>("FindReplaceReplaceFindBox").IsFocused.Should().BeTrue();
                dialog.Close();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible) owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible) window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
