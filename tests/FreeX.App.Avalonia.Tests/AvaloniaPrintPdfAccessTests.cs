using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Headless;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPrintPdfAccessTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrintPdf_StaysInSelectedAccessScopeUntilPublicationOrCancellation(bool canceled)
    {
        await Headless.Dispatch(async () =>
        {
            using var directory = new TestTemporaryDirectory("freex-print-access-");
            var target = Path.Combine(directory.Path, "print.pdf");
            var selected = CreateProxy<IStorageFile>(method => method.Name switch
            {
                "get_Path" => new Uri(target),
                "get_Name" => Path.GetFileName(target),
                "get_CanBookmark" => true,
                "Dispose" => null,
                _ => throw new NotSupportedException(method.Name)
            });
            var provider = CreateProxy<IStorageProvider>(method => method.Name switch
            {
                "get_CanSave" => true,
                "get_CanOpen" or "get_CanPickFolder" => false,
                "SaveFilePickerAsync" => Task.FromResult<IStorageFile?>(selected),
                _ => throw new NotSupportedException(method.Name)
            });
            using var providerScope = ScopedStorageProviderFactoryOverride.Enter(new ProviderFactory(provider));
            var access = new RecordingAccess(selected, target);
            var window = new MainWindow([], WorkbookShareSheetServiceFactory.Create("Test"), access,
                new CupsPrintService(isSupportedOverride: false));
            try
            {
                window.Show();
                using var cancellation = new CancellationTokenSource();
                if (canceled) cancellation.Cancel();
                var save = typeof(MainWindow).GetMethod("SavePrintReadyPdfAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                byte[] bytes = [37, 80, 68, 70];
                var result = await (Task<WorkbookPrintFallbackResult>)save.Invoke(
                    window, [bytes, cancellation.Token, null])!;
                access.IdentityCreated.Should().BeTrue();
                access.Started.Should().BeTrue();
                access.Disposed.Should().BeTrue();
                access.FileExistedAtDispose.Should().Be(!canceled);
                if (canceled)
                    result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.Failed);
                else
                {
                    result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.Succeeded);
                    (await File.ReadAllBytesAsync(target)).Should().Equal(bytes);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private sealed class RecordingAccess(IStorageItem selected, string path) : IWorkbookFileAccessService
    {
        public bool IdentityCreated { get; private set; }
        public bool Started { get; private set; }
        public bool Disposed { get; private set; }
        public bool FileExistedAtDispose { get; private set; }

        public Task<WorkbookFileAccessIdentity> CreateIdentityAsync(string localPath,
            IStorageItem? storageItem = null, WorkbookFileAccessIdentity? existingIdentity = null)
        {
            localPath.Should().Be(path);
            storageItem.Should().BeSameAs(selected);
            IdentityCreated = true;
            return Task.FromResult(CreateIdentity(localPath));
        }

        public WorkbookFileAccessIdentity CreateIdentity(string localPath,
            WorkbookFileAccessIdentity? existingIdentity = null) =>
            WorkbookFileAccessIdentity.FromLocalPath(localPath);

        public Task<WorkbookFileAccessScope> BeginAccessAsync(IStorageProvider provider,
            WorkbookFileAccessIdentity? identity)
        {
            identity!.LocalPath.Should().Be(path);
            IdentityCreated.Should().BeTrue();
            Started = true;
            return Task.FromResult(WorkbookFileAccessScope.FromDisposable(new MemoryStream(), () =>
            {
                FileExistedAtDispose = File.Exists(path);
                Disposed = true;
            }));
        }
    }

    private sealed class ProviderFactory(IStorageProvider provider) : IStorageProviderFactory
    {
        public IStorageProvider CreateProvider(TopLevel topLevel) => provider;
    }

    private static T CreateProxy<T>(Func<MethodInfo, object?> dispatch) where T : class
    {
        var proxy = DispatchProxy.Create<T, StorageProxy>();
        ((StorageProxy)(object)proxy).Dispatch = dispatch;
        return proxy;
    }

    public class StorageProxy : DispatchProxy
    {
        public Func<MethodInfo, object?> Dispatch { get; set; } = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Dispatch(targetMethod ?? throw new InvalidOperationException());
    }
}
