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
            var parent = Environment.GetEnvironmentVariable("FREEX_EXTERNAL_TMP");
            if (string.IsNullOrWhiteSpace(parent))
                parent = OperatingSystem.IsMacOS() ? "/Volumes/MacMini Work/Tmp" : System.IO.Path.GetTempPath();
            if (!Directory.Exists(parent))
                throw new InvalidOperationException("The configured scratch root is unavailable; set FREEX_EXTERNAL_TMP to an owned external directory.");
            Path = System.IO.Path.Combine(parent, "bookmark-lifetime-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string WriteWorkbook()
        {
            var workbook = WorkbookFactory.Create();
            var sheet = workbook.GetSheet("Sheet1")!;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("synthetic-bookmark"));
            var path = System.IO.Path.Combine(Path, "SyntheticBookmark.fxl");
            using var stream = File.Create(path);
            new NativeJsonAdapter().Save(workbook, stream);
            return path;
        }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
