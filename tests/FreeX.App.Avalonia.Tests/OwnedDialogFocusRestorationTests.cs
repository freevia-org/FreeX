extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Xunit.Abstractions;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class OwnedDialogFocusRestorationTests
{
    private readonly ITestOutputHelper _output;
    public OwnedDialogFocusRestorationTests(ITestOutputHelper output) => _output = output;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task Close_PreservesAnExplicitOwnerFieldFocusedAfterModalCompletion() => Session.Dispatch(() =>
    {
        InstallBothImplementations();
        var prior = new TextBox();
        var corrected = new TextBox();
        var owner = new Window { Content = new StackPanel { Children = { prior, corrected } }, Width = 400, Height = 300 };
        var child = new Window { Content = new Button { Content = "OK" }, Width = 200, Height = 120 };
        try
        {
            owner.Show();
            owner.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            TopLevel.GetTopLevel(prior).Should().BeSameAs(owner);
            prior.Focus().Should().BeTrue();
            var completion = child.ShowDialog(owner);
            child.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            // Register after ShowDialog's modal-completion handler: real validation continuations
            // can make an explicit focus decision before the queued generic restoration runs.
            child.Closed += (_, _) => corrected.Focus().Should().BeTrue();
            child.Close();
            completion.IsCompletedSuccessfully.Should().BeTrue();
            owner.FocusManager!.GetFocusedElement().Should().BeSameAs(corrected);

            Dispatcher.UIThread.RunJobs();

            _output.WriteLine($"After jobs: ownerActive={owner.IsActive}; priorFocused={prior.IsFocused}; correctedFocused={corrected.IsFocused}; correctedRoot={ReferenceEquals(TopLevel.GetTopLevel(corrected), owner)}");
            owner.FocusManager.GetFocusedElement().Should().BeSameAs(corrected,
                "generic close restoration must preserve the owner's explicit later field choice");
            return true;
        }
        finally
        {
            child.Close();
            owner.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData("closing-child")]
    [InlineData("outside-owner")]
    [InlineData("hidden")]
    [InlineData("disabled")]
    [InlineData("unfocusable")]
    [InlineData("detached")]
    public Task Close_RestoresPriorFieldWhenTheCurrentFocusIsUnusable(string state) => Session.Dispatch(() =>
    {
        InstallBothImplementations();
        var prior = new TextBox();
        var unusable = new TextBox();
        var panel = new StackPanel { Children = { prior, unusable } };
        var owner = new Window { Content = panel, Width = 400, Height = 300 };
        var outsideBox = new TextBox();
        var outside = new Window { Content = outsideBox, Width = 200, Height = 120 };
        var child = new Window { Content = new Button { Content = "OK" }, Width = 200, Height = 120 };
        try
        {
            owner.Show();
            owner.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            TopLevel.GetTopLevel(prior).Should().BeSameAs(owner);
            prior.Focus().Should().BeTrue();
            var completion = child.ShowDialog(owner);
            child.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            child.Closed += (_, _) =>
            {
                if (state == "closing-child")
                    return;
                if (state == "outside-owner")
                {
                    outside.Show();
                    outsideBox.Focus().Should().BeTrue();
                    return;
                }
                unusable.Focus().Should().BeTrue();
                switch (state)
                {
                    case "hidden": unusable.IsVisible = false; break;
                    case "disabled": unusable.IsEnabled = false; break;
                    case "unfocusable": unusable.Focusable = false; break;
                    case "detached": panel.Children.Remove(unusable); break;
                    default: throw new InvalidOperationException(state);
                }
            };
            child.Close();
            completion.IsCompletedSuccessfully.Should().BeTrue();

            Dispatcher.UIThread.RunJobs();

            owner.FocusManager!.GetFocusedElement().Should().BeSameAs(prior,
                "{0} is not a valid explicit owner focus destination", state);
            return true;
        }
        finally
        {
            child.Close();
            outside.Close();
            owner.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, CancellationToken.None);

    private static void InstallBothImplementations()
    {
        // Both applications install once for their lifetime. Do not reset the shared static
        // registration or add per-test class handlers; Install itself is idempotent.
        OwnedDialogKeyboard.Install();
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", throwOnError: true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
    }
}
