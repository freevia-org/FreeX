extern alias ProductionAvalonia;

using System.Reflection;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeX.App.Services;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;
using Fixture = FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Actual shipping print-fallback save consumer with a controlled public storage provider.
/// Byte transport/lease/outcome proof only: no native NSSavePanel, CUPS job or sandbox-grant claim.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingPrintReadyPdfSaveTests
{
    // The consumer receives already rendered bytes. PDF render validity is covered separately.
    private static readonly byte[] DocumentBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n% synthetic print payload\n%%EOF\n");
    private static readonly byte[] OriginalBytes = Encoding.ASCII.GetBytes("original synthetic destination");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PrintReadySave_NewOrExistingTarget_PublishesExactBytesBeforeDisposingItem(bool existing) =>
        WithPicker(async (fixture, window, provider, file, target) =>
        {
            if (existing) await File.WriteAllBytesAsync(target, OriginalBytes);
            var before = fixture.Capture();
            var result = await SaveAsync(window, CancellationToken.None);
            result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.Succeeded);
            result.Path.Should().Be(target);
            (await File.ReadAllBytesAsync(target)).Should().Equal(DocumentBytes);
            file.DisposeCount.Should().Be(1);
            file.BytesAtDispose.Should().NotBeNull().And.Equal(DocumentBytes,
                "the selected item lease must remain alive through atomic publication");
            provider.SaveCalls.Should().Be(1);
            provider.LastOptions!.ShowOverwritePrompt.Should().BeTrue();
            fixture.AssertModelUnchanged(before);
            Directory.GetFiles(Path.GetDirectoryName(target)!).Should().ContainSingle().Which.Should().Be(target);
        });

    [Fact]
    public Task PrintReadySave_PickerCancel_DoesNotMutateExistingFileOrWorkbook() =>
        WithPicker(async (fixture, window, provider, file, target) =>
        {
            await File.WriteAllBytesAsync(target, OriginalBytes);
            provider.Cancel = true;
            var before = fixture.Capture();
            var result = await SaveAsync(window, CancellationToken.None);
            result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.Canceled);
            (await File.ReadAllBytesAsync(target)).Should().Equal(OriginalBytes);
            provider.SaveCalls.Should().Be(1);
            file.DisposeCount.Should().Be(0, "no item was handed to the consumer");
            fixture.AssertModelUnchanged(before);
            Directory.GetFiles(Path.GetDirectoryName(target)!).Should().ContainSingle().Which.Should().Be(target);
        });

    [Fact]
    public Task PrintReadySave_PreCanceledToken_PreservesDestinationAndExistingFailureContract() =>
        WithPicker(async (fixture, window, provider, file, target) =>
        {
            await File.WriteAllBytesAsync(target, OriginalBytes);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var before = fixture.Capture();
            var result = await SaveAsync(window, cancellation.Token);
            // Existing consumer catches write cancellation as a failed fallback; changing this
            // result contract is separate from selecting the platform atomic transaction.
            result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.Failed);
            result.Exception.Should().BeAssignableTo<OperationCanceledException>();
            (await File.ReadAllBytesAsync(target)).Should().Equal(OriginalBytes);
            file.DisposeCount.Should().Be(1);
            file.BytesAtDispose.Should().NotBeNull().And.Equal(OriginalBytes);
            fixture.AssertModelUnchanged(before);
            Directory.GetFiles(Path.GetDirectoryName(target)!).Should().ContainSingle().Which.Should().Be(target);
        });

    [Fact]
    public void PrintReadySave_UsesReviewedPlatformTransactionWithinThePickedItemLifetime()
    {
        var source = File.ReadAllText(TestWorkspaceFileLocator.FindFileFromBaseDirectory(
            "src", "FreeX.App.Avalonia", "MainWindow.Print.cs"));
        var start = source.IndexOf("private async Task<WorkbookPrintFallbackResult> SavePrintReadyPdfAsync(", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        var method = source[start..(end + "\n    }".Length)];
        method.Should().Contain("AtomicExportExecutorFactory.Create()");
        method.Should().Contain(".ExecuteAsync");
        method.Should().NotContain("AtomicFileWriter.", "plain sibling staging bypasses item-only native grants");
        method.IndexOf("using (storageFile)", StringComparison.Ordinal).Should()
            .BeLessThan(method.IndexOf("AtomicExportExecutorFactory.Create()", StringComparison.Ordinal));
    }

    private static async Task WithPicker(
        Func<Fixture, ShippingMainWindow, ControlledProvider, PickedFile, string, Task> test)
    {
        using var files = new TestTemporaryDirectory("freex-print-ready-save-");
        var target = Path.Combine(files.Path, "Synthetic-Print-Ready.pdf");
        var file = new PickedFile(target);
        var storageFile = CreateStorageProxy<IStorageFile>(file.Invoke);
        var provider = new ControlledProvider(storageFile);
        var storageProvider = CreateStorageProxy<IStorageProvider>(provider.Invoke);
        await Fixture.Run(async fixture =>
        {
            var window = (ShippingMainWindow)typeof(Fixture)
                .GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture)!;
            window.StorageProvider.Should().BeSameAs(storageProvider);
            await test(fixture, window, provider, file, target);
        }, "en-US", configureServices: () => ScopedStorageProviderFactoryOverride.Enter(
            new ControlledFactory(storageProvider)));
    }

    private static Task<WorkbookPrintFallbackResult> SaveAsync(ShippingMainWindow window, CancellationToken token) =>
        (Task<WorkbookPrintFallbackResult>)typeof(ShippingMainWindow)
            .GetMethod("SavePrintReadyPdfAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [DocumentBytes, token, null])!;

    private static T CreateStorageProxy<T>(Func<MethodInfo, object?[]?, object?> dispatch) where T : class
    {
        var proxy = DispatchProxy.Create<T, StorageDispatchProxy>();
        ((StorageDispatchProxy)(object)proxy).Dispatch = dispatch;
        return proxy;
    }

    // DispatchProxy emits the complete interface implementation from the actual pinned metadata,
    // including its compile-time-only NotClientImplementable markers. Test states do not claim
    // to be framework implementations and no package/vendor/interface guard is modified.
    public class StorageDispatchProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Dispatch { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Dispatch(targetMethod ?? throw new InvalidOperationException("Missing storage interface member."), args);
    }

    private sealed class ControlledFactory(IStorageProvider provider) : IStorageProviderFactory
    {
        public IStorageProvider CreateProvider(TopLevel topLevel) => provider;
    }

    private sealed class ControlledProvider(IStorageFile file)
    {
        public object? Invoke(MethodInfo method, object?[]? args) => method.Name switch
        {
            "get_CanSave" => CanSave,
            "get_CanOpen" => CanOpen,
            "get_CanPickFolder" => CanPickFolder,
            nameof(SaveFilePickerAsync) => SaveFilePickerAsync((FilePickerSaveOptions)args![0]!),
            nameof(SaveFilePickerWithResultAsync) => SaveFilePickerWithResultAsync((FilePickerSaveOptions)args![0]!),
            nameof(OpenFilePickerAsync) => OpenFilePickerAsync((FilePickerOpenOptions)args![0]!),
            nameof(OpenFolderPickerAsync) => OpenFolderPickerAsync((FolderPickerOpenOptions)args![0]!),
            nameof(OpenFileBookmarkAsync) => OpenFileBookmarkAsync((string)args![0]!),
            nameof(OpenFolderBookmarkAsync) => OpenFolderBookmarkAsync((string)args![0]!),
            nameof(TryGetFileFromPathAsync) => TryGetFileFromPathAsync((Uri)args![0]!),
            nameof(TryGetFolderFromPathAsync) => TryGetFolderFromPathAsync((Uri)args![0]!),
            nameof(TryGetWellKnownFolderAsync) => TryGetWellKnownFolderAsync((WellKnownFolder)args![0]!),
            _ => throw new NotSupportedException("Unexpected controlled storage provider member: " + method.Name),
        };

        public bool Cancel { get; set; }
        public int SaveCalls { get; private set; }
        public FilePickerSaveOptions? LastOptions { get; private set; }
        public bool CanSave => true;
        public bool CanOpen => false;
        public bool CanPickFolder => false;
        public Task<IStorageFile?> SaveFilePickerAsync(FilePickerSaveOptions options)
        {
            SaveCalls++;
            LastOptions = options;
            return Task.FromResult<IStorageFile?>(Cancel ? null : file);
        }
        public async Task<SaveFilePickerResult> SaveFilePickerWithResultAsync(FilePickerSaveOptions options) =>
            new() { File = await SaveFilePickerAsync(options) };
        public Task<IReadOnlyList<IStorageFile>> OpenFilePickerAsync(FilePickerOpenOptions options) => Task.FromResult<IReadOnlyList<IStorageFile>>([]);
        public Task<IReadOnlyList<IStorageFolder>> OpenFolderPickerAsync(FolderPickerOpenOptions options) => Task.FromResult<IReadOnlyList<IStorageFolder>>([]);
        public Task<IStorageBookmarkFile?> OpenFileBookmarkAsync(string bookmark) => Task.FromResult<IStorageBookmarkFile?>(null);
        public Task<IStorageBookmarkFolder?> OpenFolderBookmarkAsync(string bookmark) => Task.FromResult<IStorageBookmarkFolder?>(null);
        public Task<IStorageFile?> TryGetFileFromPathAsync(Uri filePath) => Task.FromResult<IStorageFile?>(null);
        public Task<IStorageFolder?> TryGetFolderFromPathAsync(Uri folderPath) => Task.FromResult<IStorageFolder?>(null);
        public Task<IStorageFolder?> TryGetWellKnownFolderAsync(WellKnownFolder folder) => Task.FromResult<IStorageFolder?>(null);
    }

    private sealed class PickedFile(string path)
    {
        public object? Invoke(MethodInfo method, object?[]? args)
        {
            if (method.Name == nameof(Dispose))
            {
                Dispose();
                return null;
            }
            return method.Name switch
            {
                "get_Name" => Name,
                "get_Path" => Path,
                "get_CanBookmark" => CanBookmark,
                nameof(GetBasicPropertiesAsync) => GetBasicPropertiesAsync(),
                nameof(SaveBookmarkAsync) => SaveBookmarkAsync(),
                nameof(GetParentAsync) => GetParentAsync(),
                nameof(OpenReadAsync) => OpenReadAsync(),
                nameof(OpenWriteAsync) => OpenWriteAsync(),
                nameof(DeleteAsync) => DeleteAsync(),
                nameof(MoveAsync) => MoveAsync((IStorageFolder)args![0]!),
                _ => throw new NotSupportedException("Unexpected controlled storage item member: " + method.Name),
            };
        }

        public string Name => System.IO.Path.GetFileName(path);
        public Uri Path => new(System.IO.Path.GetFullPath(path));
        public bool CanBookmark => false;
        public int DisposeCount { get; private set; }
        public byte[]? BytesAtDispose { get; private set; }
        public void Dispose()
        {
            DisposeCount++;
            BytesAtDispose = File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        public Task<StorageItemProperties> GetBasicPropertiesAsync() => Task.FromResult(new StorageItemProperties());
        public Task<string?> SaveBookmarkAsync() => Task.FromResult<string?>(null);
        public Task<IStorageFolder?> GetParentAsync() => Task.FromResult<IStorageFolder?>(null);
        public Task<Stream> OpenReadAsync() => throw new NotSupportedException();
        public Task<Stream> OpenWriteAsync() => throw new NotSupportedException("The consumer must use atomic staging, not truncate the selected file.");
        public Task DeleteAsync() => throw new NotSupportedException();
        public Task<IStorageItem?> MoveAsync(IStorageFolder destination) => throw new NotSupportedException();
    }
}
