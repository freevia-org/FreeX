using System.Threading;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class SpellCheckPendingEditTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpellCheck_CommitsPendingTextBeforeReview(bool inline)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var address = window.Session.ActiveCell;
                if (inline)
                    window.BeginInlineCellEditForTest(address, "teh", 3);
                else
                    window.BeginFormulaEditForTest(address, "teh");

                var review = window.ShowSpellingDialogForTestAsync();
                window.Session.ActiveSheet.GetValue(address).Should().Be(new TextValue("teh"));
                window.Session.FormulaEditAddress.Should().BeNull();
                var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "SpellCheckDialog");
                review.IsCompleted.Should().BeFalse();
                dialog.Close();
                await review;
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SpellCheck_LeavesFormulaPointModeActive()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var address = window.Session.ActiveCell;
                window.BeginFormulaEditForTest(address, "=");
                var review = window.ShowSpellingDialogForTestAsync();
                review.IsCompleted.Should().BeTrue();
                await review;
                window.Session.FormulaEditAddress.Should().Be(address);
                window.FormulaBoxTextForTest.Should().Be("=");
                window.OwnedWindows.Should().BeEmpty();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }
            return true;
        }, CancellationToken.None);
    }
}
