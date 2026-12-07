extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using FreeX.App.Services;
using FreeX.Core.Model;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShippingNewWorkbookSiblingLifecycleTests
{
    [Fact]
    public Task New_DirtyDocumentWithSurvivingSibling_ReplacesOnlyThisViewWithoutPrompt()
        => Fixture.Run(async fixture =>
        {
            var first = (ShippingMainWindow)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            var runtime = Read<FreeXOptionsRuntimeSession>(first, "_optionsRuntimeSession");
            var options = runtime.LiveOptions.Clone();
            options.DefaultSheetCount = 3;
            options.DefaultFontName = "Arial";
            options.DefaultFontSize = 14;
            options.UserName = "synthetic-new-sibling-author";
            // Sibling construction eagerly reloads QAT options. Persist only to this fixture's owned store.
            runtime.SaveAndAdopt(options).Succeeded.Should().BeTrue();
            var beforeWindows = Windows();
            first.GetType().GetMethod("NewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(first, null);
            await Fixture.DrainAsync();
            var sibling = Windows().Except(beforeWindows).Should().ContainSingle().Which;
            Task? pendingNew = null;
            try
            {
                var siblingSession = Read<WorkbookSession>(sibling, "_session");
                siblingSession.Workbook.Should().BeSameAs(fixture.Session.Workbook);
                fixture.Session.CommitCellText("SURVIVING-DIRTY-SYNTHETIC-DOCUMENT").Success.Should().BeTrue();
                var before = fixture.Capture();
                var oldWorkbook = fixture.Session.Workbook;
                var siblingVersion = siblingSession.UndoStackVersion;
                siblingSession.IsDirty.Should().BeTrue();

                Read<FreeXOptionsRuntimeSession>(sibling, "_optionsRuntimeSession").Should().BeSameAs(runtime);
                runtime.LiveOptions.DefaultSheetCount.Should().Be(3);
                runtime.LiveOptions.DefaultFontName.Should().Be("Arial");
                runtime.LiveOptions.DefaultFontSize.Should().Be(14);
                runtime.LiveOptions.UserName.Should().Be("synthetic-new-sibling-author");

                pendingNew = (Task)first.GetType().GetMethod("CreateNewWorkbookAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(first, null)!;
                await Fixture.DrainAsync();

                first.OwnedWindows.Should().BeEmpty("New replaces only this view; the dirty document survives in its sibling, as in WPF");
                await pendingNew.WaitAsync(TimeSpan.FromSeconds(5));
                var created = Read<WorkbookSession>(first, "_session");
                first.IsVisible.Should().BeTrue();
                sibling.IsVisible.Should().BeTrue();
                Windows().Should().Contain(first).And.Contain(sibling);
                created.Should().NotBeSameAs(fixture.Session);
                created.Workbook.Should().NotBeSameAs(oldWorkbook);
                created.Workbook.SheetCount.Should().Be(3);
                created.Workbook.GetStyle(StyleId.Default).FontName.Should().Be("Arial");
                created.Workbook.GetStyle(StyleId.Default).FontSize.Should().Be(14);
                created.Workbook.FileSharing!.UserName.Should().Be("synthetic-new-sibling-author");
                created.IsDirty.Should().BeFalse();
                created.CurrentFilePath.Should().BeNull();
                created.UndoStackDepth.Should().Be(0);
                Read<WorkbookSession>(sibling, "_session").Should().BeSameAs(siblingSession);
                siblingSession.Workbook.Should().BeSameAs(oldWorkbook);
                siblingSession.IsDirty.Should().BeTrue();
                siblingSession.UndoStackVersion.Should().Be(siblingVersion);
                fixture.AssertModelUnchanged(before);
                sibling.OwnedWindows.Should().BeEmpty();
            }
            finally
            {
                // Baseline can leave its unanswered dirty prompt and New continuation alive.
                foreach (var prompt in first.OwnedWindows.ToArray()) prompt.Close();
                await Fixture.DrainAsync();
                if (pendingNew is not null) await pendingNew.WaitAsync(TimeSpan.FromSeconds(5));
                sibling.AllowCloseWithoutDirtyPromptForParityCapture();
                if (sibling.IsVisible) sibling.Close();
                await Fixture.DrainAsync();
            }
        }, "en-US");

    private static T Read<T>(ShippingMainWindow window, string name) =>
        (T)typeof(ShippingMainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static ShippingMainWindow[] Windows()
    {
        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        return ((System.Collections.IEnumerable)registry.GetType()
            .GetProperty("Windows", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(registry)!)
            .Cast<ShippingMainWindow>().ToArray();
    }
}

file static class ShippingNewWorkbookSiblingWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
