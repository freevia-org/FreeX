using System.Threading;
using System.Threading.Tasks;

using Avalonia.Headless;

using FluentAssertions;

using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Regression coverage for R83-services-doc-recovery-props-5-1 (src/FreeX.App.Avalonia/MainWindow.cs).
/// Before the fix, <c>ApplyWorkbookReadOnlyOpenPolicy</c> (see
/// R75_ProtectionSelectionAndReadOnlyPromptTests) set <c>_isWorkbookReadOnly</c> on open but nothing
/// ever consulted it again: <c>SaveCurrentWorkbookAsync</c> resolved straight to the existing path via
/// <c>_session.CanSaveCurrentSource</c> and would have silently overwritten the very file the user had
/// just told FreeX to treat as read-only -- the identical gap the WPF host had. <c>ResolveExistingSaveTarget</c>
/// now withholds the existing-path target whenever the session is marked read-only, which makes
/// <c>SaveCurrentWorkbookAsync</c> fall through to the Save-As dialog instead.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R83_ReadOnlyWorkbookSaveEnforcementTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ResolveExistingSaveTarget_ReadOnlySession_ReturnsNull_EvenWithAResolvableExistingPath()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Session.MarkSaved(Path.GetFullPath(Path.Combine("fake", "Budget.xlsx")));
                window.SetWorkbookReadOnlyForTest(true);

                var target = window.ResolveExistingSaveTargetForTest();

                target.Should().BeNull(
                    "a session marked read-only by ApplyWorkbookReadOnlyOpenPolicy must never " +
                    "resolve back to its own path -- Save must fall through to Save-As instead of " +
                    "silently overwriting the protected file");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReplacingReadOnlyWorkbook_ResetsSavePolicyAndAllowsNewOpenPolicy()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var original = window.Session.Workbook;
                original.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
                window.ReadOnlyRecommendedPromptOverrideForTest = _ => UserMessageResult.Yes;
                window.ApplyWorkbookReadOnlyOpenPolicyForTest(original);
                window.IsWorkbookReadOnlyForTest.Should().BeTrue();

                // Reassigning the same session must preserve the current document's policy.
                window.ReplaceSession(window.Session);
                window.IsWorkbookReadOnlyForTest.Should().BeTrue();

                var replacement = new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true);
                window.ReplaceSession(replacement);
                window.IsWorkbookReadOnlyForTest.Should().BeFalse();
                var path = Path.GetFullPath(Path.Combine("fake", "New.xlsx"));
                window.Session.MarkSaved(path);
                window.ResolveExistingSaveTargetForTest()!.Path.Should().Be(path);

                // A subsequently opened document still applies its own read-only policy.
                var next = new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: true);
                next.Workbook.FileSharing = new WorkbookFileSharingModel { ReadOnlyRecommended = true };
                window.ReplaceSession(next);
                window.ApplyWorkbookReadOnlyOpenPolicyForTest(next.Workbook);
                window.IsWorkbookReadOnlyForTest.Should().BeTrue();
                window.ResolveExistingSaveTargetForTest().Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ResolveExistingSaveTarget_EditableSession_StillResolvesTheExistingPath()
    {
        // Sibling/no-regression case: an ordinary (non-read-only) session with a resolvable existing
        // path must keep resolving to it, exactly as before this fix -- only the read-only session's
        // behavior changed.
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var path = Path.GetFullPath(Path.Combine("fake", "Budget.xlsx"));
                window.Session.MarkSaved(path);
                window.SetWorkbookReadOnlyForTest(false);

                var target = window.ResolveExistingSaveTargetForTest();

                target.Should().NotBeNull(
                    "an editable session with a resolvable existing path must still Save-over it directly");
                target!.Path.Should().Be(path);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();

                window.Close();
            }
        }, CancellationToken.None);
    }
}
