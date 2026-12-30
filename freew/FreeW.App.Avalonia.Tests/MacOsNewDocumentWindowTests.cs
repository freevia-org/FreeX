using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsNewDocumentWindowTests
{
    [Fact]
    public async Task New_blank_document_shows_a_distinct_window_without_replacing_the_original()
    {
        using var temp = new TestTemporaryDirectory("FreeW.NewWindow-");
        var store = ApplicationOptionsStore<FreeWOptions>.ForPath(Path.Combine(temp.Path, "settings.json"));
        var ran = await HeadlessUiThread.RunAsync(async () =>
        {
            var original = new MainWindow([], new FreeWOptions(), store,
                printService: new NoOpPrintService(), suppressStartupRecoveryOffer: true);
            MainWindow? created = null;
            try
            {
                original.Show();
                var originalContent = original.Content;
                var originalTitle = original.Title;

                created = original.OpenBlankMacOsDocumentWindow();

                Assert.NotSame(original, created);
                Assert.True(original.IsVisible);
                Assert.True(created.IsVisible);
                Assert.Same(originalContent, original.Content);
                Assert.Equal(originalTitle, original.Title);
            }
            finally
            {
                try
                {
                    if (created is not null)
                        await CloseAsync(created);
                }
                finally
                {
                    await CloseAsync(original);
                }
            }
        });
        Assert.True(ran);
    }

    private static async Task CloseAsync(MainWindow window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class NoOpPrintService : IPlatformPrintService
    {
        public bool IsSupported => false;

        public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(PrinterDiscoveryStatus.Unavailable, [], null));

        public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrintSubmissionResult(PrintSubmissionStatus.Unavailable, selection.PrinterName));
    }
}
