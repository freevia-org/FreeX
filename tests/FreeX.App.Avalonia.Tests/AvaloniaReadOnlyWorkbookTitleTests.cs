using System.Reflection;

using Avalonia.Headless;
using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaReadOnlyWorkbookTitleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task OpenPolicyAndNewDocument_UpdateTheWindowTitle()
    {
        return Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var workbook = window.Session.Workbook;
                workbook.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
                window.ReadOnlyRecommendedPromptOverrideForTest = _ => UserMessageResult.Yes;
                window.Session.MarkDirtyFromHost();

                window.ApplyWorkbookReadOnlyOpenPolicyForTest(workbook);
                window.Title.Should().EndWith(" [Read-Only] * - FreeX");

                var replacement = new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true);
                window.ReplaceSession(replacement);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Created new workbook."]);
                window.Title.Should().EndWith(" - FreeX");
                window.Title.Should().NotContain("[Read-Only]");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task NewWindow_InheritsReadOnlyTitle()
    {
        return Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            MainWindow? sibling = null;
            try
            {
                window.Session.Workbook.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
                window.ReadOnlyRecommendedPromptOverrideForTest = _ => UserMessageResult.Yes;
                window.ApplyWorkbookReadOnlyOpenPolicyForTest(window.Session.Workbook);

                typeof(MainWindow).GetMethod("NewWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);
                sibling = MainWindow.WindowRegistryForTest.Windows.Single(
                    w => !ReferenceEquals(w, window) && w.DocumentId == window.DocumentId);

                window.Title.Should().Contain(" [Read-Only]");
                sibling.Title.Should().Contain(" [Read-Only]");
                sibling.Title.Should().EndWith(" - FreeX");
            }
            finally
            {
                if (sibling is not null)
                {
                    sibling.AllowCloseWithoutDirtyPromptForParityCapture();
                    sibling.Close();
                }
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
