using Free.Shared.AppServices;
using FreeX.App.Avalonia;

namespace FreeX.App.Avalonia.Tests;

public sealed class MacOsAtomicExportTransactionTests
{
    [Fact]
    public async Task PathExport_UsesSameItemTransactionAndPreservesSuffix()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "synthetic.pdf");
        File.WriteAllText(target, "before");
        var backend = new RecordingBackend(root.Path);
        var factory = new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory(backend));
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            Path.GetExtension(path).Should().Be(".pdf");
            Path.GetDirectoryName(path).Should().Be(backend.Directory.Path);
            File.Exists(path).Should().BeFalse();
            File.ReadAllText(target).Should().Be("before");
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        });

        result.Succeeded.Should().BeTrue();
        backend.ReplaceExisting.Should().BeTrue();
        backend.PublishCount.Should().Be(1);
        backend.Directory.DisposeCount.Should().Be(1);
        backend.Directory.Preserved.Should().BeFalse();
        File.ReadAllText(target).Should().Be("complete");
    }

    [Fact]
    public async Task WaitingCancellation_IsRecheckedInsideNativeCoordination()
    {
        using var root = new TestTemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var target = Path.Combine(root.Path, "synthetic.pdf");
        File.WriteAllText(target, "before");
        var backend = new RecordingBackend(root.Path) { BeforeAccess = cancellation.Cancel };
        var factory = new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory(backend));
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        }, cancellation.Token);

        result.Status.Should().Be(OperationStatus.Cancelled);
        backend.PublishCount.Should().Be(0);
        backend.Directory.Preserved.Should().BeFalse();
        Directory.Exists(backend.Directory.Path).Should().BeFalse();
        File.ReadAllText(target).Should().Be("before");
    }

    [Fact]
    public async Task UncertainNativeFailure_RetainsOriginalAndDraftInOSDirectory()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "synthetic.pdf");
        File.WriteAllText(target, "before");
        var backend = new RecordingBackend(root.Path) { FailAfterMovingOriginal = true };
        var factory = new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory(backend));
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        });

        result.Status.Should().Be(OperationStatus.Failed);
        result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.ReplacingDestination);
        result.Error!.Detail.Message.Should().Contain(backend.Directory.Path);
        backend.Directory.Preserved.Should().BeTrue();
        backend.Directory.DisposeCount.Should().Be(1);
        File.ReadAllText(Path.Combine(backend.Directory.Path, "original.pdf")).Should().Be("before");
        File.ReadAllText(Path.Combine(backend.Directory.Path, "document.pdf")).Should().Be("complete");
    }

    [Fact]
    public async Task NewTargetAppearingDuringCoordination_IsNotOverwritten()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "new.pdf");
        var backend = new RecordingBackend(root.Path) { BeforeAccess = () => File.WriteAllText(target, "external") };
        var factory = new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory(backend));
        var result = await new AtomicExportExecutor(factory).ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        });

        result.Status.Should().Be(OperationStatus.Failed);
        backend.ReplaceExisting.Should().BeFalse();
        File.ReadAllText(target).Should().Be("external");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeDirectoryDisposeFailure_DoesNotReplaceSuccessOrPublicationFailure(bool publicationFails)
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "synthetic.pdf");
        File.WriteAllText(target, "before");
        var backend = new RecordingBackend(root.Path) { FailAfterMovingOriginal = publicationFails };
        backend.Directory.ThrowOnDispose = true;
        var executor = new AtomicExportExecutor(new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory(backend)));
        var result = await executor.ExecutePathAsync(target, (path, _) =>
        {
            File.WriteAllText(path, "complete");
            return ValueTask.FromResult(1);
        });

        result.Status.Should().Be(publicationFails ? OperationStatus.Failed : OperationStatus.Completed);
        backend.Directory.DisposeCount.Should().Be(1);
        if (publicationFails)
        {
            result.Error!.Detail.Stage.Should().Be(AtomicExportFailureStage.ReplacingDestination);
            File.ReadAllText(Path.Combine(backend.Directory.Path, "original.pdf")).Should().Be("before");
            File.ReadAllText(Path.Combine(backend.Directory.Path, "document.pdf")).Should().Be("complete");
        }
        else File.ReadAllText(target).Should().Be("complete");
    }

    [Fact]
    public void SaveTransactionCleanup_IsBestEffortIndependentlyOfExportExecutor()
    {
        using var root = new TestTemporaryDirectory();
        var backend = new RecordingBackend(root.Path);
        backend.Directory.ThrowOnDispose = true;
        var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(Path.Combine(root.Path, "synthetic.pdf"));
        var dispose = () => transaction.Dispose();
        dispose.Should().NotThrow();
        transaction.Dispose();
        backend.Directory.DisposeCount.Should().Be(1);
    }

    [Theory]
    [InlineData(".pdf")]
    [InlineData(".XPS")]
    public void SaveFactory_ExtensionOverloadPreservesRequestedSuffix(string extension)
    {
        using var root = new TestTemporaryDirectory();
        var backend = new RecordingBackend(root.Path);
        using var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(Path.Combine(root.Path, "target" + extension), extension);
        Path.GetExtension(transaction.TemporaryPath).Should().Be(extension);
    }

    [Theory]
    [InlineData("../.pdf")]
    [InlineData(".pdf/escape")]
    [InlineData("pdf")]
    [InlineData(".one.pdf")]
    public void SaveFactory_RejectsSuffixThatIsNotASingleExtensionBeforeObtainingScope(string extension)
    {
        using var root = new TestTemporaryDirectory();
        var backend = new RecordingBackend(root.Path);
        var create = () => new MacOsWorkbookSaveTransactionFactory(backend).Create(Path.Combine(root.Path, "target.pdf"), extension);
        create.Should().Throw<ArgumentException>();
        backend.CreateCount.Should().Be(0);
    }

    [Fact]
    public async Task NativeFoundationPathExport_OnMac_PublishesNewFileAndPreservesExistingMode()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "synthetic.pdf");
        var factory = new CapturingFactory(new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory()));
        try
        {
            var executor = new AtomicExportExecutor(factory);
            var first = await executor.ExecutePathAsync(target, (path, _) =>
            {
                File.Exists(target).Should().BeFalse();
                File.Exists(path).Should().BeFalse();
                Path.GetExtension(path).Should().Be(".pdf");
                File.WriteAllText(path, "first synthetic export");
                return ValueTask.FromResult(1);
            });
            first.Succeeded.Should().BeTrue(first.Exception?.Message ?? "native Foundation first publication");
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            var second = await executor.ExecutePathAsync(target, (path, _) =>
            {
                File.ReadAllText(target).Should().Be("first synthetic export");
                File.WriteAllText(path, "second synthetic export");
                return ValueTask.FromResult(2);
            });
            second.Succeeded.Should().BeTrue(second.Exception?.Message ?? "native Foundation replacement");
            File.ReadAllText(target).Should().Be("second synthetic export");
            File.GetUnixFileMode(target).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            factory.Directories.Should().OnlyContain(path => !Directory.Exists(path));
        }
        finally
        {
            // These exact OS directories contain only this fixture's synthetic data.
            foreach (var directory in factory.Directories)
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class CapturingFactory(IAtomicExportTransactionFactory inner) : IAtomicExportTransactionFactory
    {
        public List<string> Directories { get; } = [];
        public IAtomicExportTransaction Create(string destinationPath, string temporaryExtension)
        {
            var transaction = inner.Create(destinationPath, temporaryExtension);
            Directories.Add(Path.GetDirectoryName(transaction.TemporaryPath)!);
            return transaction;
        }
    }

    private sealed class RecordingBackend : IMacOsAtomicSaveBackend
    {
        public RecordingBackend(string root) => Directory = new RecordingDirectory(
            new TestTemporaryDirectory("macos-atomic-export-os-replacement-", root));
        public RecordingDirectory Directory { get; }
        public Action? BeforeAccess { get; init; }
        public bool FailAfterMovingOriginal { get; init; }
        public bool ReplaceExisting { get; private set; }
        public int CreateCount { get; private set; }
        public int PublishCount { get; private set; }
        public IMacOsReplacementDirectory CreateReplacementDirectory(string destinationPath) { CreateCount++; return Directory; }
        public void CoordinateReplacement(string destinationPath, Action publish) { BeforeAccess?.Invoke(); publish(); }
        public void Publish(string stagedPath, string destinationPath, bool replaceExisting)
        {
            PublishCount++; ReplaceExisting = replaceExisting;
            if (FailAfterMovingOriginal)
            {
                File.Move(destinationPath, Path.Combine(Directory.Path, "original.pdf"));
                throw new IOException("uncertain native replacement");
            }
            if (replaceExisting) File.Replace(stagedPath, destinationPath, null);
            else File.Move(stagedPath, destinationPath);
        }
    }

    private sealed class RecordingDirectory(TestTemporaryDirectory temporaryDirectory) : IMacOsReplacementDirectory
    {
        public string Path { get; } = temporaryDirectory.Path;
        public bool Preserved { get; private set; }
        public int DisposeCount { get; private set; }
        public bool ThrowOnDispose { get; set; }
        public void PreserveForRecovery() => Preserved = true;
        public void Dispose()
        {
            DisposeCount++;
            if (ThrowOnDispose) throw new IOException("synthetic native cleanup failure");
            if (!Preserved) temporaryDirectory.Dispose();
        }
    }
}
