namespace Free.Shared.AppServices.Tests;

public sealed class AtomicExportTransactionTests
{
    [Fact]
    public async Task StreamProvider_FlushesAndClosesSeparateOutputBeforePublication()
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path);
        var result = await new AtomicExportExecutor(factory).ExecuteAsync(target, (output, _) =>
        {
            File.ReadAllText(target).Should().Be("original");
            output.Write("replacement"u8);
            return ValueTask.FromResult(7);
        });

        result.Status.Should().Be(OperationStatus.Completed);
        result.Value.Should().Be(7);
        result.Path.Should().Be(Path.GetFullPath(target));
        factory.Extension.Should().Be(".tmp");
        factory.Last!.DurablyFlushed.Should().BeTrue();
        factory.Last!.ClosedBeforePublish.Should().BeTrue();
        factory.Last!.DisposeCount.Should().Be(1);
        File.ReadAllText(target).Should().Be("replacement");
        Directory.Exists(factory.Last!.Directory).Should().BeFalse();
    }

    [Theory]
    [InlineData(".pdf")]
    [InlineData(".XPS")]
    [InlineData("")]
    public async Task PathProvider_PreservesExtensionAndStartsWithoutAFile(string extension)
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path, extension);
        var factory = new RecordingFactory(root.Path);
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.Exists(path).Should().BeFalse();
            Path.GetExtension(path).Should().Be(string.IsNullOrEmpty(extension) ? ".tmp" : extension);
            Path.GetDirectoryName(path).Should().NotBe(Path.GetDirectoryName(target));
            File.ReadAllText(target).Should().Be("original");
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult("artifact");
        });

        result.Succeeded.Should().BeTrue();
        result.Value.Should().Be("artifact");
        factory.Last!.ClosedBeforePublish.Should().BeTrue();
        factory.Last!.DisposeCount.Should().Be(1);
        File.ReadAllText(target).Should().Be("complete");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RendererFailure_PreservesOriginalAndDisposesProvider(bool pathRenderer)
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path);
        var executor = new AtomicExportExecutor(factory);
        var result = pathRenderer
            ? await executor.ExecutePathAsync<int>(target, (path, _) =>
            {
                File.WriteAllText(path, "partial");
                throw new IOException("render failed");
            })
            : await executor.ExecuteAsync<int>(target, (output, _) =>
            {
                output.Write("partial"u8);
                throw new IOException("render failed");
            });

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.Rendering);
        File.ReadAllText(target).Should().Be("original");
        factory.Last!.PublishCount.Should().Be(0);
        factory.Last!.DisposeCount.Should().Be(1);
        Directory.Exists(factory.Last!.Directory).Should().BeFalse();
    }

    [Fact]
    public async Task CancellationWhileWaitingForCoordination_IsCheckedBeforePublication()
    {
        using var root = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path) { BeforeValidation = cancellation.Cancel };
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        }, cancellation.Token);

        result.Status.Should().Be(OperationStatus.Cancelled);
        result.Exception.Should().BeOfType<OperationCanceledException>();
        factory.Last!.PublishCount.Should().Be(0);
        File.ReadAllText(target).Should().Be("original");
        Directory.Exists(factory.Last!.Directory).Should().BeFalse();
    }

    [Fact]
    public async Task ProviderCannotStageOverTheLiveDestination()
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path) { OverridePath = target };
        var called = false;
        var result = await new AtomicExportExecutor(factory).ExecuteAsync(target, (_, _) =>
        {
            called = true;
            return ValueTask.FromResult(0);
        });

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.TemporaryFileCreation);
        called.Should().BeFalse();
        File.ReadAllText(target).Should().Be("original");
    }

    [Fact]
    public async Task ProviderMustHonorThePathRendererExtension()
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path) { WrongExtension = true };
        var called = false;
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (_, _) =>
        {
            called = true;
            return ValueTask.FromResult(0);
        });

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.TemporaryFileCreation);
        called.Should().BeFalse();
        File.ReadAllText(target).Should().Be("original");
    }

    [Fact]
    public async Task MissingExternalOutput_FailsDuringFlushWithoutPublication()
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path);
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (_, _) => ValueTask.FromResult(1));

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.Flushing);
        factory.Last!.PublishCount.Should().Be(0);
        File.ReadAllText(target).Should().Be("original");
    }

    [Fact]
    public async Task PublicationFailure_MapsStageAndDoesNotDeleteProviderRecoveryData()
    {
        using var root = new TestTemporaryDirectory();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path) { RetainOnFailure = true };
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        });

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.ReplacingDestination);
        File.ReadAllText(factory.Last!.TemporaryPath).Should().Be("complete");
        File.ReadAllText(target).Should().Be("original");
        factory.Last!.DisposeCount.Should().Be(1);
    }

    [Theory]
    [InlineData(0, OperationStatus.Completed)]
    [InlineData(1, OperationStatus.Failed)]
    [InlineData(2, OperationStatus.Cancelled)]
    public async Task DisposeFailure_DoesNotReplaceTheOperationOutcome(int behavior, OperationStatus expected)
    {
        using var root = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var target = Target(root.Path);
        var factory = new RecordingFactory(root.Path)
        {
            ThrowOnDispose = true,
            BeforeValidation = behavior == 2 ? cancellation.Cancel : null
        };
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            if (behavior == 1) throw new InvalidDataException("original rendering failure");
            return ValueTask.FromResult(1);
        }, cancellation.Token);

        result.Status.Should().Be(expected);
        factory.Last!.DisposeCount.Should().Be(1);
        File.ReadAllText(target).Should().Be(behavior == 0 ? "complete" : "original");
        if (behavior == 1) result.Exception.Should().BeOfType<InvalidDataException>();
        if (behavior == 2) result.Exception.Should().BeOfType<OperationCanceledException>();
    }

    private static string Target(string root, string extension = ".pdf")
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "selected-parent")).FullName, "synthetic" + extension);
        File.WriteAllText(path, "original");
        return path;
    }

    private sealed class RecordingFactory(string root) : IAtomicExportTransactionFactory
    {
        public string? Extension { get; private set; }
        public RecordingTransaction? Last { get; private set; }
        public Action? BeforeValidation { get; init; }
        public string? OverridePath { get; init; }
        public bool WrongExtension { get; init; }
        public bool RetainOnFailure { get; init; }
        public bool ThrowOnDispose { get; init; }
        public IAtomicExportTransaction Create(string destinationPath, string temporaryExtension)
        {
            Extension = temporaryExtension;
            return Last = new RecordingTransaction(root, destinationPath, WrongExtension ? ".wrong" : temporaryExtension)
            {
                BeforeValidation = BeforeValidation, OverridePath = OverridePath, RetainOnFailure = RetainOnFailure,
                ThrowOnDispose = ThrowOnDispose
            };
        }
    }

    private sealed class RecordingTransaction : IAtomicExportTransaction
    {
        private readonly string _target;
        private readonly string _staged;
        private readonly TestTemporaryDirectory _temporaryDirectory;
        public RecordingTransaction(string root, string target, string extension)
        {
            _target = target;
            _temporaryDirectory = new TestTemporaryDirectory("atomic-export-os-replacement-", root);
            Directory = _temporaryDirectory.Path;
            _staged = Path.Combine(Directory, "document" + extension);
        }
        public string Directory { get; }
        public string? OverridePath { get; init; }
        public string TemporaryPath => OverridePath ?? _staged;
        public Action? BeforeValidation { get; init; }
        public bool RetainOnFailure { get; init; }
        public bool ThrowOnDispose { get; init; }
        public bool DurablyFlushed { get; private set; }
        public bool ClosedBeforePublish { get; private set; }
        public int PublishCount { get; private set; }
        public int DisposeCount { get; private set; }
        public Stream OpenWrite(bool useAsync) => new ObservedFileStream(TemporaryPath, () => DurablyFlushed = true);
        public void Commit(Action validateDestination)
        {
            BeforeValidation?.Invoke();
            validateDestination();
            using (File.Open(_staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                ClosedBeforePublish = true;
            PublishCount++;
            if (RetainOnFailure) throw new IOException("uncertain replacement; provider keeps its data");
            File.Replace(_staged, _target, null);
        }
        public void Dispose()
        {
            DisposeCount++;
            if (!RetainOnFailure) _temporaryDirectory.Dispose();
            if (ThrowOnDispose) throw new IOException("synthetic cleanup failure");
        }
    }

    private sealed class ObservedFileStream(string path, Action flushed)
        : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
    {
        public override void Flush(bool flushToDisk)
        {
            if (flushToDisk) flushed();
            base.Flush(flushToDisk);
        }
    }
}
