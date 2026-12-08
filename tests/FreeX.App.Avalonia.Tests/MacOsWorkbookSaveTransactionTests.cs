using FreeX.App.Avalonia;

namespace FreeX.App.Avalonia.Tests;

public sealed class MacOsWorkbookSaveTransactionTests
{
    [Fact]
    public void Transaction_UsesReplacementDirectory_AndValidatesInsideCoordination()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "document.csv");
        File.WriteAllText(target, "before");
        var backend = new RecordingBackend(root.Path);
        using (var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(target))
        {
            Path.GetDirectoryName(transaction.TemporaryPath).Should().Be(backend.Directory.Path);
            Path.GetDirectoryName(transaction.TemporaryPath).Should().NotBe(Path.GetDirectoryName(target));
            File.WriteAllText(transaction.TemporaryPath, "after");
            transaction.Commit(() => backend.Coordinating.Should().BeTrue());
        }

        backend.PublishCount.Should().Be(1);
        backend.ReplaceExisting.Should().BeTrue();
        backend.Directory.Disposed.Should().BeTrue();
        backend.Directory.Preserved.Should().BeFalse();
        File.ReadAllText(target).Should().Be("after");
    }

    [Fact]
    public void FailedReplacement_RetainsOriginalMovedIntoReplacementDirectory()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "document.csv");
        File.WriteAllText(target, "original");
        var backend = new RecordingBackend(root.Path) { FailAfterRetainingOriginal = true };
        var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(target);
        File.WriteAllText(transaction.TemporaryPath, "after");

        var publish = () => transaction.Commit(() => { });
        publish.Should().Throw<IOException>().WithMessage(
            "replacement failed Temporary replacement data may remain at '" + backend.Directory.Path + "'.");
        transaction.Dispose();
        transaction.Dispose();

        backend.Directory.Preserved.Should().BeTrue();
        File.ReadAllText(Path.Combine(backend.Directory.Path, "original-retained.csv")).Should().Be("original");
        File.ReadAllText(transaction.TemporaryPath).Should().Be("after");
        backend.Directory.DisposeCount.Should().Be(1);
    }

    [Fact]
    public void VersionValidationFailure_DoesNotAttemptReplacement_AndCanCleanDraft()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "document.csv");
        File.WriteAllText(target, "original");
        var backend = new RecordingBackend(root.Path);
        using (var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(target))
        {
            File.WriteAllText(transaction.TemporaryPath, "after");
            var publish = () => transaction.Commit(() => throw new InvalidOperationException("changed"));
            publish.Should().Throw<InvalidOperationException>().WithMessage("changed");
        }

        backend.PublishCount.Should().Be(0);
        backend.Directory.Preserved.Should().BeFalse();
        Directory.Exists(backend.Directory.Path).Should().BeFalse();
        File.ReadAllText(target).Should().Be("original");
    }

    [Fact]
    public void NewDestinationAppearingDuringCoordination_IsNotOverwritten()
    {
        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "new.csv");
        var backend = new RecordingBackend(root.Path)
        {
            BeforeAccess = () => File.WriteAllText(target, "external file")
        };
        using var transaction = new MacOsWorkbookSaveTransactionFactory(backend).Create(target);
        File.WriteAllText(transaction.TemporaryPath, "draft");

        var publish = () => transaction.Commit(() => { });
        publish.Should().Throw<IOException>();
        backend.ReplaceExisting.Should().BeFalse();
        File.ReadAllText(target).Should().Be("external file");
    }

    [Fact]
    public void NativeFoundationReplacement_OnMac_PreservesExistingBytesUntilCommitAndFileMode()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "synthetic.csv");
        File.WriteAllText(target, "before,2\r\n");
        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        string? replacementDirectory = null;
        try
        {
            using (var transaction = new MacOsWorkbookSaveTransactionFactory().Create(target))
            {
                replacementDirectory = Path.GetDirectoryName(transaction.TemporaryPath)!;
                using (var stream = new FileStream(transaction.TemporaryPath, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write("after,2\r\n"u8);
                    stream.Flush(flushToDisk: true);
                }
                File.ReadAllText(target).Should().Be("before,2\r\n");
                transaction.Commit(() => File.ReadAllText(target).Should().Be("before,2\r\n"));
            }

            File.ReadAllText(target).Should().Be("after,2\r\n");
            File.GetUnixFileMode(target).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.Exists(replacementDirectory).Should().BeFalse();
        }
        finally
        {
            // Product saves retain uncertain replacement data. This fixture owns both
            // synthetic files and must also clean OS staging if its native assertion fails.
            if (replacementDirectory != null && Directory.Exists(replacementDirectory))
                Directory.Delete(replacementDirectory, recursive: true);
        }
    }

    [Fact]
    public void NativeFoundationNewFile_OnMac_PublishesOnlyCompletedDraft()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        using var root = new TestTemporaryDirectory();
        var target = Path.Combine(root.Path, "new.csv");
        string? replacementDirectory = null;
        try
        {
            using (var transaction = new MacOsWorkbookSaveTransactionFactory().Create(target))
            {
                replacementDirectory = Path.GetDirectoryName(transaction.TemporaryPath)!;
                using (var stream = new FileStream(transaction.TemporaryPath, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write("complete,2\r\n"u8);
                    stream.Flush(flushToDisk: true);
                }
                File.Exists(target).Should().BeFalse();
                transaction.Commit(() => File.Exists(target).Should().BeFalse());
                File.ReadAllText(target).Should().Be("complete,2\r\n");
            }
            Directory.Exists(replacementDirectory).Should().BeFalse();
        }
        finally
        {
            if (replacementDirectory != null && Directory.Exists(replacementDirectory))
                Directory.Delete(replacementDirectory, recursive: true);
        }
    }

    private sealed class RecordingBackend : IMacOsAtomicSaveBackend
    {
        public RecordingBackend(string root) => Directory = new RecordingDirectory(
            new TestTemporaryDirectory("macos-workbook-save-replacement-", root));

        public RecordingDirectory Directory { get; }
        public bool Coordinating { get; private set; }
        public int PublishCount { get; private set; }
        public bool ReplaceExisting { get; private set; }
        public bool FailAfterRetainingOriginal { get; init; }
        public Action? BeforeAccess { get; init; }

        public IMacOsReplacementDirectory CreateReplacementDirectory(string destinationPath) => Directory;

        public void CoordinateReplacement(string destinationPath, Action publish)
        {
            Coordinating = true;
            try
            {
                BeforeAccess?.Invoke();
                publish();
            }
            finally
            {
                Coordinating = false;
            }
        }

        public void Publish(string stagedPath, string destinationPath, bool replaceExisting)
        {
            Coordinating.Should().BeTrue();
            PublishCount++;
            ReplaceExisting = replaceExisting;
            if (FailAfterRetainingOriginal)
            {
                File.Move(destinationPath, Path.Combine(Directory.Path, "original-retained.csv"));
                throw new IOException("replacement failed");
            }

            if (replaceExisting)
                File.Replace(stagedPath, destinationPath, null);
            else
                File.Move(stagedPath, destinationPath);
        }
    }

    private sealed class RecordingDirectory(TestTemporaryDirectory temporaryDirectory) : IMacOsReplacementDirectory
    {
        public string Path { get; } = temporaryDirectory.Path;
        public bool Preserved { get; private set; }
        public bool Disposed => DisposeCount > 0;
        public int DisposeCount { get; private set; }
        public void PreserveForRecovery() => Preserved = true;
        public void Dispose()
        {
            DisposeCount++;
            if (!Preserved)
                temporaryDirectory.Dispose();
        }
    }
}
