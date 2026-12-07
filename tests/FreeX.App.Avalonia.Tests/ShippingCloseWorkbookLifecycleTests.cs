extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using FreeX.App.Services;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping CloseWorkbookAsync consumer and Window.Closing guard. No native
/// Command-W, desktop shutdown, real file/profile, or last-window application-lifetime claim.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingCloseWorkbookLifecycleTests
{
    [Fact]
    public Task Close_CleanIndependentDocument_ClosesOnlyItsWindowWithoutCreatingABlankReplacement() =>
        Fixture.Run(async fixture =>
        {
            var first = Owner(fixture);
            var firstSession = Session(first);
            var second = new ShippingMainWindow([]);
            try
            {
                second.Show();
                await Fixture.DrainAsync();
                var secondSession = Session(second);
                secondSession.CommitCellText("SURVIVING-SYNTHETIC-WORKBOOK").Success.Should().BeTrue();
                secondSession.MarkSavedFromHost();
                var secondWorkbook = secondSession.Workbook;
                var secondValue = secondSession.ActiveSheet.GetValue(secondSession.ActiveCell);
                var secondUndo = secondSession.UndoStackDepth;
                var secondVersion = secondSession.UndoStackVersion;
                secondWorkbook.Should().NotBeSameAs(firstSession.Workbook);

                await StartClose(first).WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();

                first.IsVisible.Should().BeFalse("File Close closes this view, as the WPF Window.Close route does");
                Windows().Should().NotContain(first).And.Contain(second);
                Session(first).Should().BeSameAs(firstSession, "Close must not replace the document with a new blank workbook");
                second.IsVisible.Should().BeTrue();
                Session(second).Should().BeSameAs(secondSession);
                secondSession.Workbook.Should().BeSameAs(secondWorkbook);
                secondSession.ActiveSheet.GetValue(secondSession.ActiveCell).Should().Be(secondValue);
                secondSession.UndoStackDepth.Should().Be(secondUndo);
                secondSession.UndoStackVersion.Should().Be(secondVersion);
                secondSession.IsDirty.Should().BeFalse();
                first.OwnedWindows.Should().BeEmpty();
            }
            finally
            {
                CloseForCleanup(second);
                await Fixture.DrainAsync();
            }
        }, "en-US");

    [Fact]
    public Task Close_DirtyCancelThenDiscard_PreservesDocumentUntilTheGuardActuallyClosesTheWindow() =>
        Fixture.Run(async fixture =>
        {
            var window = Owner(fixture);
            fixture.Session.CommitCellText("DIRTY-SYNTHETIC-CLOSE").Success.Should().BeTrue();
            var before = fixture.Capture();
            var requests = new List<Task>();
            try
            {
                requests.Add(StartClose(window));
                await Fixture.DrainAsync();
                var prompt = window.OwnedWindows.Should().ContainSingle().Which;
                prompt.Owner.Should().BeSameAs(window);
                window.IsVisible.Should().BeTrue();

                // Repeated close requests must reuse the existing prompt, not create another one.
                requests.Add(StartClose(window));
                await Fixture.DrainAsync();
                window.OwnedWindows.Should().ContainSingle().Which.Should().BeSameAs(prompt);
                Fixture.Click(prompt, "DirtyWorkbookCancelButton");
                await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();
                window.IsVisible.Should().BeTrue();
                Windows().Should().Contain(window);
                Session(window).Should().BeSameAs(fixture.Session);
                fixture.AssertModelUnchanged(before);
                window.OwnedWindows.Should().BeEmpty();

                requests.Add(StartClose(window));
                await Fixture.DrainAsync();
                prompt = window.OwnedWindows.Should().ContainSingle().Which;
                prompt.Owner.Should().BeSameAs(window);
                fixture.AssertModelUnchanged(before);
                Fixture.Click(prompt, "DirtyWorkbookDiscardButton");
                await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
                await Fixture.DrainAsync();

                window.IsVisible.Should().BeFalse("Discard accepts the window close, not replacement with a blank workbook");
                Windows().Should().NotContain(window);
                Session(window).Should().BeSameAs(fixture.Session);
                // The last closed view retires its command history; workbook contents remain intact.
                fixture.ModelSignature().Should().Be(before.Model);
            }
            finally
            {
                foreach (var prompt in window.OwnedWindows.ToArray()) prompt.Close();
                await Fixture.DrainAsync();
                await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(5));
            }
        }, "en-US");

    [Fact]
    public Task Close_DirtySharedDocument_ClosesThisViewWithoutPromptAndPreservesSurvivingSibling() =>
        Fixture.Run(async fixture =>
        {
            var first = Owner(fixture);
            var beforeWindows = Windows();
            first.GetType().GetMethod("NewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(first, null);
            await Fixture.DrainAsync();
            var sibling = Windows().Except(beforeWindows).Should().ContainSingle().Which;
            Task? request = null;
            try
            {
                var siblingSession = Session(sibling);
                siblingSession.Workbook.Should().BeSameAs(fixture.Session.Workbook);
                fixture.Session.CommitCellText("DIRTY-SHARED-SYNTHETIC-CLOSE").Success.Should().BeTrue();
                siblingSession.IsDirty.Should().BeTrue();
                var before = fixture.Capture();
                var siblingVersion = siblingSession.UndoStackVersion;

                request = StartClose(first);
                await Fixture.DrainAsync();

                first.OwnedWindows.Should().BeEmpty("another view retains the shared document and its dirty state");
                await request.WaitAsync(TimeSpan.FromSeconds(5));
                first.IsVisible.Should().BeFalse();
                Windows().Should().NotContain(first).And.Contain(sibling);
                sibling.IsVisible.Should().BeTrue();
                sibling.OwnedWindows.Should().BeEmpty();
                Session(sibling).Should().BeSameAs(siblingSession);
                siblingSession.IsDirty.Should().BeTrue();
                siblingSession.UndoStackVersion.Should().Be(siblingVersion);
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                // Baseline can leave its unanswered dirty prompt and async request alive.
                foreach (var prompt in first.OwnedWindows.ToArray()) prompt.Close();
                await Fixture.DrainAsync();
                if (request is not null) await request.WaitAsync(TimeSpan.FromSeconds(5));
                CloseForCleanup(sibling);
                await Fixture.DrainAsync();
            }
        }, "en-US");

    private static ShippingMainWindow Owner(Fixture fixture) =>
        (ShippingMainWindow)TopLevel.GetTopLevel(fixture.FormulaBox)!;
    private static WorkbookSession Session(ShippingMainWindow window) =>
        (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static Task StartClose(ShippingMainWindow window) =>
        (Task)typeof(ShippingMainWindow).GetMethod("CloseWorkbookAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
    private static ShippingMainWindow[] Windows()
    {
        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return ((System.Collections.IEnumerable)registry.GetType()
            .GetProperty("Windows", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(registry)!)
            .Cast<ShippingMainWindow>().ToArray();
    }
    private static void CloseForCleanup(ShippingMainWindow window)
    {
        foreach (var prompt in window.OwnedWindows.ToArray()) prompt.Close();
        window.AllowCloseWithoutDirtyPromptForParityCapture();
        if (window.IsVisible) window.Close();
    }
}

file static class ShippingCloseWorkbookWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
