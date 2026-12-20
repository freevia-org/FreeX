using Avalonia.Headless;
using Avalonia.Threading;
using Free.Shared.IO;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class EncryptedStartupTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private readonly TestTemporaryDirectory _directory = new("FreeW.EncryptedStartup-");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task Encrypted_startup_defers_until_owner_is_shown_and_retries_password()
    {
        var path = Path.Combine(_directory.Path, "protected.docx");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Protected startup body"));
        document.EncryptionPassword = "correct password";
        using (var stream = File.Create(path))
            new DocxFileAdapter().Save(document, stream);

        await Session.Dispatch(async () =>
        {
            var requests = new List<DocumentPasswordRequest>();
            var prompted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var persistence = new DocumentPersistenceWorkflow
            {
                RequestPasswordAsync = request =>
                {
                    requests.Add(request);
                    prompted.TrySetResult();
                    return Task.FromResult<string?>(request.PreviousPasswordWasIncorrect ? "correct password" : "wrong");
                },
            };
            var window = new MainWindow([path], null,
                Free.Shared.AppServices.InMemoryApplicationOptionsStore<FreeW.App.Presentation.Options.FreeWOptions>.ForProductFile(
                    Free.Shared.AppServices.PlatformApplicationDataPathProvider.LocalInstance),
                documentPersistence: persistence, suppressStartupRecoveryOffer: true);
            try
            {
                requests.Should().BeEmpty();
                window.StartupOpenFailedForTests.Should().BeFalse();
                window.Show();
                await prompted.Task.WaitAsync(TimeSpan.FromSeconds(60));
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                window.Editor.Document.PlainText.Should().Contain("Protected startup body");
                requests.Select(request => request.PreviousPasswordWasIncorrect).Should().Equal(false, true);
            }
            finally { window.Close(); }
            return true;
        }, CancellationToken.None);
    }
}
