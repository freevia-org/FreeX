using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookSaveTransactionTests
{
    [Fact]
    public async Task ProviderSave_StagesAwayFromDocumentParent_AndDurablyFlushesBeforeCommit()
    {
        using var root = new TestTemporaryDirectory();
        var target = CreateTarget(root.Path);
        var transaction = new RecordingTransaction(root.Path, target);
        var files = new ItemOnlyFileOperations(transaction.TemporaryPath);
        transaction.AfterValidation = () => files.DurableFlushObserved.Should().BeTrue();
        var progress = new List<WorkbookSaveProgressUpdate>();
        var adapter = new TestFileAdapter(save: (_, stream) =>
        {
            File.ReadAllText(target).Should().Be("original");
            Write(stream, "replacement");
        });

        await new WorkbookSaveService(files, transaction).SaveAsync(
            target, adapter, NewWorkbook(), new ProgressRecorder(progress));

        File.ReadAllText(target).Should().Be("replacement");
        transaction.Committed.Should().BeTrue();
        transaction.Disposed.Should().BeTrue();
        files.ParentEnumerationCount.Should().Be(0);
        files.LegacyPublicationCount.Should().Be(0);
        progress.Should().Contain(x => x.Phase == WorkbookSavePhase.Completed);
        File.Exists(transaction.TemporaryPath).Should().BeFalse();
    }

    [Fact]
    public async Task AdapterFailure_LeavesOriginalUntouched_AndCleansOnlyStagedOutput()
    {
        using var root = new TestTemporaryDirectory();
        var target = CreateTarget(root.Path);
        var transaction = new RecordingTransaction(root.Path, target);
        var files = new ItemOnlyFileOperations(transaction.TemporaryPath);
        var adapter = new TestFileAdapter(save: (_, stream) =>
        {
            Write(stream, "partial");
            throw new InvalidDataException("adapter failed");
        });

        var save = () => new WorkbookSaveService(files, transaction).SaveAsync(target, adapter, NewWorkbook());

        await save.Should().ThrowAsync<InvalidDataException>().WithMessage("adapter failed");
        File.ReadAllText(target).Should().Be("original");
        transaction.Committed.Should().BeFalse();
        transaction.Disposed.Should().BeTrue();
        File.Exists(transaction.TemporaryPath).Should().BeFalse();
        files.LegacyPublicationCount.Should().Be(0);
    }

    [Fact]
    public async Task CancellationWhileWaitingForCoordination_DoesNotPublish()
    {
        using var root = new TestTemporaryDirectory();
        var target = CreateTarget(root.Path);
        using var cancellation = new CancellationTokenSource();
        var transaction = new RecordingTransaction(root.Path, target) { BeforeValidation = cancellation.Cancel };
        var files = new ItemOnlyFileOperations(transaction.TemporaryPath);
        var progress = new List<WorkbookSaveProgressUpdate>();
        var adapter = new TestFileAdapter(save: (_, stream) => Write(stream, "replacement"));

        var save = () => new WorkbookSaveService(files, transaction).SaveAsync(
            target, adapter, NewWorkbook(), new ProgressRecorder(progress), cancellation.Token);

        await save.Should().ThrowAsync<OperationCanceledException>();
        File.ReadAllText(target).Should().Be("original");
        transaction.Committed.Should().BeFalse();
        File.Exists(transaction.TemporaryPath).Should().BeFalse();
        progress.Should().NotContain(x => x.Phase == WorkbookSavePhase.Completed);
    }

    [Fact]
    public async Task ExternalWriteDuringSerialization_IsCheckedAgainInsideCoordination()
    {
        using var root = new TestTemporaryDirectory();
        var target = CreateTarget(root.Path);
        var expectedTime = File.GetLastWriteTimeUtc(target);
        var transaction = new RecordingTransaction(root.Path, target);
        var files = new ItemOnlyFileOperations(transaction.TemporaryPath);
        var adapter = new TestFileAdapter(save: (_, stream) =>
        {
            Write(stream, "replacement");
            File.WriteAllText(target, "external edit");
            File.SetLastWriteTimeUtc(target, expectedTime.AddMinutes(1));
        });

        var save = () => new WorkbookSaveService(files, transaction).SaveAsync(
            target, adapter, NewWorkbook(), expectedLastWriteTimeUtc: expectedTime);

        await save.Should().ThrowAsync<WorkbookExternallyModifiedException>();
        File.ReadAllText(target).Should().Be("external edit");
        transaction.Committed.Should().BeFalse();
        File.Exists(transaction.TemporaryPath).Should().BeFalse();
    }

    [Fact]
    public async Task TransactionCannotUseLiveDestinationAsItsStagingFile()
    {
        using var root = new TestTemporaryDirectory();
        var target = CreateTarget(root.Path);
        var transaction = new RecordingTransaction(root.Path, target) { OverrideTemporaryPath = target };
        var files = new ItemOnlyFileOperations(target);
        var adapterCalled = false;
        var adapter = new TestFileAdapter(save: (_, _) => adapterCalled = true);

        var save = () => new WorkbookSaveService(files, transaction).SaveAsync(target, adapter, NewWorkbook());

        await save.Should().ThrowAsync<InvalidOperationException>();
        adapterCalled.Should().BeFalse();
        File.ReadAllText(target).Should().Be("original");
    }

    private static string CreateTarget(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "document-parent"));
        var path = Path.Combine(folder.FullName, "document.fxjson");
        File.WriteAllText(path, "original");
        return path;
    }

    private static Workbook NewWorkbook()
    {
        var workbook = new Workbook("Synthetic");
        workbook.AddSheet("Sheet1");
        return workbook;
    }

    private static void Write(Stream stream, string content)
    {
        using var writer = new StreamWriter(stream, leaveOpen: true);
        writer.Write(content);
    }

    private sealed class ProgressRecorder(List<WorkbookSaveProgressUpdate> updates) : IProgress<WorkbookSaveProgressUpdate>
    {
        public void Report(WorkbookSaveProgressUpdate value) => updates.Add(value);
    }

    private sealed class RecordingTransaction : IWorkbookSaveTransactionFactory, IWorkbookSaveTransaction
    {
        private readonly string _stagingPath;
        private readonly string _destination;

        public RecordingTransaction(string root, string destination)
        {
            _destination = destination;
            _stagingPath = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "os-replacement")).FullName, "document.tmp");
        }

        public string? OverrideTemporaryPath { get; init; }
        public string TemporaryPath => OverrideTemporaryPath ?? _stagingPath;
        public Action? BeforeValidation { get; init; }
        public Action? AfterValidation { get; set; }
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }

        public IWorkbookSaveTransaction Create(string destinationPath)
        {
            destinationPath.Should().Be(_destination);
            return this;
        }

        public void Commit(Action validateDestination)
        {
            BeforeValidation?.Invoke();
            validateDestination();
            AfterValidation?.Invoke();
            File.Replace(_stagingPath, _destination, null);
            Committed = true;
        }

        public void Dispose()
        {
            Disposed = true;
            if (File.Exists(_stagingPath))
                File.Delete(_stagingPath);
        }
    }

    private sealed class ItemOnlyFileOperations(string stagingPath) : IWorkbookSaveFileOperations
    {
        public int ParentEnumerationCount { get; private set; }
        public int LegacyPublicationCount { get; private set; }
        public bool DurableFlushObserved { get; private set; }
        public bool FileExists(string path) => File.Exists(path);
        public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

        public FileStream CreateTemporaryFileStream(string path, int bufferSize)
        {
            path.Should().Be(stagingPath);
            return new FlushObservingStream(path, bufferSize, () => DurableFlushObserved = true);
        }

        public IEnumerable<string> EnumerateFiles(string directory, string searchPattern)
        {
            ParentEnumerationCount++;
            throw new InvalidOperationException("A file-only grant cannot enumerate document siblings.");
        }

        public void ReplaceFile(string sourcePath, string destinationPath) => UnexpectedPublication();
        public void MoveFile(string sourcePath, string destinationPath, bool overwrite) => UnexpectedPublication();
        public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => UnexpectedPublication();
        public void DeleteFile(string path) => UnexpectedPublication();
        private void UnexpectedPublication()
        {
            LegacyPublicationCount++;
            throw new InvalidOperationException("The selected-item transaction owns publication and cleanup.");
        }
    }

    private sealed class FlushObservingStream(string path, int bufferSize, Action observe)
        : FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, bufferSize)
    {
        public override void Flush(bool flushToDisk)
        {
            if (flushToDisk)
                observe();
            base.Flush(flushToDisk);
        }
    }
}
