using System.IO;
using System.Threading;
using Avalonia.Native.UnitTests;
using Avalonia.Platform.Storage;
using Free.Shared.IO;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Packaged Native managed-provider regressions, using the existing signed friend
/// gateway. All cases run on every OS; none establishes a real macOS permission grant.
/// FREEX_EXTERNAL_TMP can select an owned scratch root; no native helper dylib is required.
/// </summary>
public sealed class NativeStorageBookmarkLifetimeTests
{
    [Theory]
    [InlineData("success")]
    [InlineData("failure")]
    [InlineData("cancel")]
    public async Task ReopenedBookmark_HoldsGrantAcrossRealWorkbookWorkflow_AndReleases(string outcome)
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        using var gateway = new FreeXStorageBookmarkGateway(path);
        using var cancellation = new CancellationTokenSource();
        var adapter = new ObservingAdapter(gateway, outcome == "failure");
        var workflow = new WorkbookFileWorkflow([adapter]);
        workflow.TryResolveOpenTarget(path, out var target, out var message).Should().BeTrue(message);
        Workbook? applied = null;
        var activeAtPreparation = false;
        var result = await workflow.OpenAsync(new WorkbookOpenWorkflowRequest(
            target!,
            (context, _) => { applied = context.Result.Workbook; return Task.CompletedTask; },
            SuppressRecentFiles: true,
            PrepareAsync: async (_, _) =>
            {
                var file = Assert.IsAssignableFrom<IStorageBookmarkFile>(
                    await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
                activeAtPreparation = gateway.IsScopeActive;
                if (outcome == "cancel")
                    cancellation.Cancel(); // After acquisition, before any worker/read is started.
                return new WorkbookFileWorkflowPreparation(file);
            },
            CancellationToken: cancellation.Token));

        result.Outcome.Should().Be(outcome switch
        {
            "success" => WorkbookFileOperationOutcome.Succeeded,
            "failure" => WorkbookFileOperationOutcome.Failed,
            _ => WorkbookFileOperationOutcome.Canceled
        });
        File.ReadAllBytes(path).Should().Equal(original, "opening must not truncate or rewrite its source");
        if (outcome == "success")
            Marker(applied!).Should().Be(new TextValue("synthetic-bookmark"));
        else
            applied.Should().BeNull("failed or canceled work must not publish a workbook");
        adapter.LoadCalls.Should().Be(outcome == "cancel" ? 0 : 1);
        if (outcome != "cancel")
        {
            Marker(adapter.Loaded!).Should().Be(new TextValue("synthetic-bookmark"));
            adapter.ActiveDuringRead.Should().BeTrue("the real adapter reads a raw FileStream while the bookmark item is retained");
        }
        activeAtPreparation.Should().BeTrue("a resolved bookmark item must already own its access lifetime");
        gateway.NativeOpenCalls.Should().Be(1);
        gateway.NativeCloseCalls.Should().Be(1);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ItemAndStream_NestedLifetimeSurvivesEitherDisposalOrder_AndDoubleDispose(bool itemFirst)
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        using var gateway = new FreeXStorageBookmarkGateway(path);
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        var activeOnReturn = gateway.IsScopeActive;
        using var stream = await item.OpenReadAsync();
        Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
        if (itemFirst)
        {
            item.Dispose();
            item.Dispose();
            gateway.IsScopeActive.Should().BeTrue("the live stream independently retains the nested scope");
            stream.Dispose();
        }
        else
        {
            stream.Dispose();
            gateway.IsScopeActive.Should().BeTrue("the live bookmark item must outlast its nested stream");
            item.Dispose();
        }
        stream.Dispose();
        item.Dispose();
        File.ReadAllBytes(path).Should().Equal(original);
        activeOnReturn.Should().BeTrue();
        gateway.NativeOpenCalls.Should().Be(1, "nested ownership should share the native start call");
        gateway.NativeCloseCalls.Should().Be(1);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task MissingPathAndWrongItemKind_ReleaseUntransferredGrant_WithoutTargetMutation()
    {
        using var scratch = new Scratch();
        var wrongKind = Path.Combine(scratch.Path, "folder");
        Directory.CreateDirectory(wrongKind);
        var sentinel = Path.Combine(wrongKind, "sentinel.txt");
        File.WriteAllText(sentinel, "synthetic-sentinel");
        var observations = new List<(bool ReturnedNull, int Opens, int Closes, int Active)>();
        foreach (var path in new[] { Path.Combine(scratch.Path, "missing.fxl"), wrongKind })
        {
            using var gateway = new FreeXStorageBookmarkGateway(path);
            using var item = await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark);
            item?.Dispose();
            observations.Add((item is null, gateway.NativeOpenCalls, gateway.NativeCloseCalls, gateway.NativeActiveScopes));
        }
        File.ReadAllText(sentinel).Should().Be("synthetic-sentinel");
        File.Exists(Path.Combine(scratch.Path, "missing.fxl")).Should().BeFalse();
        observations.Should().HaveCount(2).And.OnlyContain(x => x.ReturnedNull && x.Active == 0);
        observations.Should().OnlyContain(x => x.Opens == 1 && x.Closes == 1,
            "scope acquisition precedes existence/type probes, and an unsuccessful lookup must release it");
    }

    [Fact]
    public async Task FolderBookmark_RetainsGrantAcrossEnumeration_AndReleasesOnce()
    {
        using var scratch = new Scratch();
        var path = Path.Combine(scratch.Path, "folder");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "sentinel.txt"), "synthetic-sentinel");
        using var gateway = new FreeXStorageBookmarkGateway(path);
        using var folder = Assert.IsAssignableFrom<IStorageBookmarkFolder>(
            await gateway.Provider.OpenFolderBookmarkAsync(gateway.Bookmark));
        var activeOnReturn = gateway.IsScopeActive;
        var names = new List<string>();
        await foreach (var item in folder.GetItemsAsync())
        {
            names.Add(item.Name);
            item.Dispose();
        }
        var activeAfterEnumeration = gateway.IsScopeActive;
        folder.Dispose();
        folder.Dispose();
        names.Should().Equal("sentinel.txt");
        File.ReadAllText(Path.Combine(path, "sentinel.txt")).Should().Be("synthetic-sentinel");
        activeOnReturn.Should().BeTrue();
        activeAfterEnumeration.Should().BeTrue();
        gateway.NativeOpenCalls.Should().Be(1);
        gateway.NativeCloseCalls.Should().Be(1);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task FailedStreamOpen_ReleasesItsNestedGrant_WhenBookmarkItemIsDisposed()
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var sentinel = Path.Combine(scratch.Path, "sentinel.txt");
        File.WriteAllText(sentinel, "synthetic-sentinel");
        using var gateway = new FreeXStorageBookmarkGateway(path);
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        // Deliberate fixture-only race: the previously existing file is now a directory.
        File.Delete(path);
        Directory.CreateDirectory(path);
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpectedStream = await item.OpenReadAsync();
        });
        (error is IOException or UnauthorizedAccessException).Should().BeTrue();
        item.Dispose();
        item.Dispose();
        Directory.Exists(path).Should().BeTrue();
        File.ReadAllText(sentinel).Should().Be("synthetic-sentinel");
        gateway.NativeOpenCalls.Should().Be(1);
        gateway.NativeCloseCalls.Should().Be(1, "failed stream creation must not lose an acquired nested lifetime");
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task AcquisitionBeforeExistenceProbe_IsObservedByLabelledSyntheticMaterializationCallback()
    {
        using var scratch = new Scratch();
        var path = Path.Combine(scratch.Path, "scope-visible.txt");
        File.Exists(path).Should().BeFalse();
        var callbackRan = false;
        // This simulates visibility ordering only; creating a file is not a macOS permission grant.
        using var gateway = new FreeXStorageBookmarkGateway(path, onScopeOpen: () =>
        {
            File.Exists(path).Should().BeFalse();
            callbackRan = true;
            File.WriteAllText(path, "synthetic-visible-after-acquire");
        });
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        callbackRan.Should().BeTrue();
        File.ReadAllText(path).Should().Be("synthetic-visible-after-acquire");
        gateway.IsScopeActive.Should().BeTrue();
        item.Dispose();
        gateway.NativeOpenCalls.Should().Be(1);
        gateway.NativeCloseCalls.Should().Be(1);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task NonGrantControls_SandboxDisabledReadsRealWorkbook_AndInvalidBookmarkDoesNotResolve()
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        using var gateway = new FreeXStorageBookmarkGateway(path, sandboxEnabled: false);
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        using (var stream = await item.OpenReadAsync())
            Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
        var resolvesBeforeInvalid = gateway.NativeResolveCalls;
        (await gateway.Provider.OpenFileBookmarkAsync("not-a-bookmark")).Should().BeNull();
        item.Dispose();
        File.ReadAllBytes(path).Should().Equal(original);
        gateway.NativeResolveCalls.Should().Be(resolvesBeforeInvalid);
        gateway.NativeOpenCalls.Should().Be(0);
        gateway.NativeCloseCalls.Should().Be(0);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task ExactNoncanonicalNativeUri_SurvivesNestedReadSaveReleaseAndFinalClose()
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        var canonical = new Uri(path).AbsoluteUri;
        var exactNativeKey = canonical.Insert(canonical.LastIndexOf('/') + 1, "./");
        new Uri(exactNativeKey).AbsoluteUri.Should().NotBe(exactNativeKey,
            "the fixture must distinguish the native key from .NET URI reserialization");
        using var gateway = new FreeXStorageBookmarkGateway(path, nativeResolvedUri: exactNativeKey);
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        using (var stream = await item.OpenReadAsync())
            Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
        (await item.SaveBookmarkAsync()).Should().NotBeNullOrWhiteSpace();
        await item.ReleaseBookmarkAsync();
        item.Dispose();
        File.ReadAllBytes(path).Should().Equal(original);
        gateway.NativeOpenUris.Should().Equal(exactNativeKey);
        gateway.NativeCloseUris.Should().Equal(exactNativeKey);
        gateway.NativeReleaseUris.Should().NotBeEmpty().And.OnlyContain(uri => uri == exactNativeKey);
        gateway.NativeSaveUris.Skip(1).Should().Equal(exactNativeKey);
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task FolderChild_OutlivesParentAndEnumerator_AndBookmarksTheChildTarget()
    {
        using var scratch = new Scratch();
        var directory = Path.Combine(scratch.Path, "folder");
        Directory.CreateDirectory(directory);
        var path = scratch.WriteWorkbook(directory);
        var original = File.ReadAllBytes(path);
        using var gateway = new FreeXStorageBookmarkGateway(directory);
        using var folder = Assert.IsAssignableFrom<IStorageBookmarkFolder>(
            await gateway.Provider.OpenFolderBookmarkAsync(gateway.Bookmark));
        IStorageFile child;
        await using (var enumerator = folder.GetItemsAsync().GetAsyncEnumerator())
        {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            child = Assert.IsAssignableFrom<IStorageFile>(enumerator.Current);
        }
        using (child)
        {
            folder.Dispose();
            var activeAfterOwnersEnded = gateway.IsScopeActive;
            using (var stream = await child.OpenReadAsync())
                Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
            (await child.SaveBookmarkAsync()).Should().NotBeNullOrWhiteSpace();
            var target = gateway.NativeSaveUris.Last();
            child.Dispose();
            File.ReadAllBytes(path).Should().Equal(original);
            target.Should().Be(child.Path.AbsoluteUri, "saving a child bookmark must not bookmark its scope-owning folder");
            target.Should().NotBe(folder.Path.AbsoluteUri);
            activeAfterOwnersEnded.Should().BeTrue("the child independently owns its folder grant");
            gateway.NativeOpenCalls.Should().Be(1);
            gateway.NativeCloseCalls.Should().Be(1);
            gateway.NativeActiveScopes.Should().Be(0);
        }
    }

    [Fact]
    public async Task ProviderShutdown_WithLiveItemAndStream_ClosesOnceAndLateDisposalMakesNoNativeCalls()
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        using var gateway = new FreeXStorageBookmarkGateway(path);
        using var item = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await gateway.Provider.OpenFileBookmarkAsync(gateway.Bookmark));
        using var stream = await item.OpenReadAsync();
        Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
        gateway.Dispose();
        var shutdownCalls = (gateway.NativeOpenCalls, gateway.NativeCloseCalls, gateway.NativeReleaseUris.Count);
        var activeAtShutdown = gateway.NativeActiveScopes;
        var streamError = Record.Exception(stream.Dispose);
        var itemError = Record.Exception(item.Dispose);
        var secondDisposeError = Record.Exception(gateway.Dispose);
        IDisposable? unexpectedScope = null;
        var acquireError = Record.Exception(() => { unexpectedScope = gateway.AcquireRecordedScope(); });
        var unexpectedScopeDisposeError = Record.Exception(() => unexpectedScope?.Dispose());
        File.ReadAllBytes(path).Should().Equal(original);
        streamError.Should().BeNull();
        itemError.Should().BeNull();
        secondDisposeError.Should().BeNull();
        unexpectedScopeDisposeError.Should().BeNull();
        acquireError.Should().BeOfType<ObjectDisposedException>();
        activeAtShutdown.Should().Be(0);
        shutdownCalls.Should().Be((1, 1, 1));
        (gateway.NativeOpenCalls, gateway.NativeCloseCalls, gateway.NativeReleaseUris.Count).Should().Be(shutdownCalls);
        gateway.NativeDisposeCalls.Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentAcquisition_ThrowingFirstStartDoesNotPublishOwnership_AndRetryIsBalanced()
    {
        using var scratch = new Scratch();
        var path = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(path);
        using var releaseFirst = new ManualResetEventSlim();
        var firstEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAttempted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var gateway = new FreeXStorageBookmarkGateway(path, scopeOpenBehavior: call =>
        {
            if (call != 1) return true;
            firstEntered.TrySetResult(true);
            if (!releaseFirst.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("The coordinated acquisition was not released.");
            throw new IOException("synthetic-acquisition-failure");
        });
        Task<(IDisposable? Lease, Exception? Error)> Attempt(Action? started = null) => Task.Factory.StartNew(() =>
        {
            started?.Invoke();
            try { return (Lease: gateway.AcquireRecordedScope(), Error: (Exception?)null); }
            catch (Exception error) { return (Lease: (IDisposable?)null, Error: error); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var first = Attempt();
        Task<(IDisposable? Lease, Exception? Error)>? second = null;
        (IDisposable? Lease, Exception? Error)[]? attempts = null;
        var disposalErrors = new List<Exception>();
        var activeDuringRetryRead = false;
        try
        {
            try
            {
                await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(30));
                second = Attempt(() => secondAttempted.TrySetResult(true));
                await secondAttempted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
            finally { releaseFirst.Set(); }
            attempts = await Task.WhenAll(first, second!).WaitAsync(TimeSpan.FromSeconds(10));
            // Final ownership/count assertions decide correctness; timeouts only guard deadlock.
            // A published pre-start counter stays poisoned after the injected exception even if
            // the second caller reaches the API just after the first native call throws.
            activeDuringRetryRead = gateway.IsScopeActive;
            using var rawFile = File.OpenRead(path);
            Marker(new NativeJsonAdapter().Load(rawFile)).Should().Be(new TextValue("synthetic-bookmark"));
        }
        finally
        {
            releaseFirst.Set();
            attempts ??= await (second is null ? Task.WhenAll(first) : Task.WhenAll(first, second))
                .WaitAsync(TimeSpan.FromSeconds(10));
            foreach (var attempt in attempts)
            {
                var error = Record.Exception(() => attempt.Lease?.Dispose());
                if (error is not null) disposalErrors.Add(error);
            }
        }
        File.ReadAllBytes(path).Should().Equal(original);
        var completed = attempts ?? throw new InvalidOperationException("Coordinated attempts were not reaped.");
        completed.Should().HaveCount(2);
        completed[0].Error.Should().BeOfType<IOException>().Which.Message.Should().Be("synthetic-acquisition-failure");
        completed[0].Lease.Should().BeNull();
        completed[1].Error.Should().BeNull();
        completed[1].Lease.Should().NotBeNull();
        disposalErrors.Should().BeEmpty();
        activeDuringRetryRead.Should().BeTrue();
        gateway.NativeOpenCalls.Should().Be(2, "failed acquisition must not let a concurrent retry borrow an unpublished grant");
        gateway.NativeCloseCalls.Should().Be(1, "only the successful retry owns a native grant");
        gateway.NativeActiveScopes.Should().Be(0);
    }

    [Fact]
    public async Task MovedFile_OutlivesSourceAndDestinationItems_AndRetainsDestinationGrantAndBookmarkTarget()
    {
        using var scratch = new Scratch();
        var sourcePath = scratch.WriteWorkbook();
        var original = File.ReadAllBytes(sourcePath);
        var destinationPath = Path.Combine(scratch.Path, "destination");
        Directory.CreateDirectory(destinationPath);
        var movedPath = Path.Combine(destinationPath, Path.GetFileName(sourcePath));
        using var sourceGateway = new FreeXStorageBookmarkGateway(sourcePath);
        using var destinationGateway = new FreeXStorageBookmarkGateway(destinationPath);
        using var source = Assert.IsAssignableFrom<IStorageBookmarkFile>(
            await sourceGateway.Provider.OpenFileBookmarkAsync(sourceGateway.Bookmark));
        using var destination = Assert.IsAssignableFrom<IStorageBookmarkFolder>(
            await destinationGateway.Provider.OpenFolderBookmarkAsync(destinationGateway.Bookmark));
        using var moved = Assert.IsAssignableFrom<IStorageFile>(await source.MoveAsync(destination));
        source.Dispose();
        destination.Dispose();
        var destinationActiveAfterParentsEnded = destinationGateway.IsScopeActive;
        File.Exists(sourcePath).Should().BeFalse("the real move must remove the original directory entry");
        moved.TryGetLocalPath().Should().Be(movedPath);
        File.ReadAllBytes(movedPath).Should().Equal(original);
        using (var raw = File.OpenRead(movedPath))
            Marker(new NativeJsonAdapter().Load(raw)).Should().Be(new TextValue("synthetic-bookmark"));
        using (var stream = await moved.OpenReadAsync())
            Marker(new NativeJsonAdapter().Load(stream)).Should().Be(new TextValue("synthetic-bookmark"));
        (await moved.SaveBookmarkAsync()).Should().NotBeNullOrWhiteSpace();
        var savedTarget = destinationGateway.NativeSaveUris.Last();
        moved.Dispose();
        File.ReadAllBytes(movedPath).Should().Equal(original, "reading and bookmarking must not rewrite the moved workbook");
        destinationActiveAfterParentsEnded.Should().BeTrue("the moved item must independently retain its destination folder grant");
        savedTarget.Should().Be(moved.Path.AbsoluteUri);
        savedTarget.Should().NotBe(destination.Path.AbsoluteUri);
        destinationGateway.NativeSaveUris.Should().HaveCount(2, "the destination provider owns the moved child's bookmark creation");
        sourceGateway.NativeSaveUris.Should().HaveCount(1, "only the source's initial bookmark belongs to its provider");
        sourceGateway.NativeOpenCalls.Should().Be(1);
        sourceGateway.NativeCloseCalls.Should().Be(1);
        sourceGateway.NativeActiveScopes.Should().Be(0);
        destinationGateway.NativeOpenCalls.Should().Be(1);
        destinationGateway.NativeCloseCalls.Should().Be(1, "destination folder and moved child share one balanced native grant");
        destinationGateway.NativeActiveScopes.Should().Be(0);
    }

    private static ScalarValue Marker(Workbook workbook) => workbook.GetSheet("Sheet1")!.GetValue(1, 1);

    private sealed class ObservingAdapter(FreeXStorageBookmarkGateway gateway, bool failAfterRead) : IFileAdapter
    {
        private readonly NativeJsonAdapter _inner = new();
        public string Extension => _inner.Extension;
        public string FormatName => _inner.FormatName;
        public IReadOnlyList<FileFormatDescriptor> Formats => ((IFileAdapter)_inner).Formats;
        public int LoadCalls { get; private set; }
        public bool ActiveDuringRead { get; private set; }
        public Workbook? Loaded { get; private set; }

        public Workbook Load(Stream stream)
        {
            LoadCalls++;
            ActiveDuringRead = gateway.IsScopeActive;
            Loaded = _inner.Load(stream);
            ActiveDuringRead &= gateway.IsScopeActive;
            if (failAfterRead)
                throw new InvalidDataException("Synthetic adapter failure after a complete real workbook read.");
            return Loaded;
        }

        public void Save(Workbook workbook, Stream stream) => _inner.Save(workbook, stream);
    }

    private sealed class Scratch : IDisposable
    {
        public Scratch()
        {
            // FREEX_EXTERNAL_TMP lets a developer keep scratch files on an owned external volume; when it
            // is unset (CI runners, other machines) the scratch root is the system temp directory.
            var parent = Environment.GetEnvironmentVariable("FREEX_EXTERNAL_TMP");
            if (string.IsNullOrWhiteSpace(parent))
                parent = System.IO.Path.GetTempPath();
            else if (!Directory.Exists(parent))
                throw new InvalidOperationException("FREEX_EXTERNAL_TMP is set but the directory does not exist; point it at an owned external directory or unset it.");
            _temporaryDirectory = new TestTemporaryDirectory("bookmark-lifetime-", parent);
            Path = _temporaryDirectory.Path;
        }

        private readonly TestTemporaryDirectory _temporaryDirectory;

        public string Path { get; }

        public string WriteWorkbook(string? directory = null)
        {
            var workbook = WorkbookFactory.Create();
            var sheet = workbook.GetSheet("Sheet1")!;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("synthetic-bookmark"));
            var path = System.IO.Path.Combine(directory ?? Path, "SyntheticBookmark.fxl");
            using var stream = File.Create(path);
            new NativeJsonAdapter().Save(workbook, stream);
            return path;
        }

        public void Dispose() => _temporaryDirectory.Dispose();
    }
}
