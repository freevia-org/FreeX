using System.Runtime.Versioning;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

internal sealed class MacOsWorkbookSaveTransactionFactory : IWorkbookSaveTransactionFactory
{
    private readonly IMacOsAtomicSaveBackend _backend;

    [SupportedOSPlatform("macos")]
    public MacOsWorkbookSaveTransactionFactory() : this(new MacOsFoundationAtomicSaveBackend())
    {
    }

    internal MacOsWorkbookSaveTransactionFactory(IMacOsAtomicSaveBackend backend) =>
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));

    public IWorkbookSaveTransaction Create(string destinationPath) => Create(destinationPath, ".tmp");

    internal IWorkbookSaveTransaction Create(string destinationPath, string temporaryExtension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(temporaryExtension);
        if (!temporaryExtension.StartsWith(".", StringComparison.Ordinal) ||
            temporaryExtension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            temporaryExtension.Contains(Path.DirectorySeparatorChar) ||
            temporaryExtension.Contains(Path.AltDirectorySeparatorChar) ||
            Path.GetExtension("document" + temporaryExtension) != temporaryExtension)
            throw new ArgumentException("The replacement extension must be a single file-name suffix.", nameof(temporaryExtension));
        var target = Path.GetFullPath(destinationPath);
        return new Transaction(target, File.Exists(target), _backend, _backend.CreateReplacementDirectory(target), temporaryExtension);
    }

    private sealed class Transaction : IWorkbookSaveTransaction
    {
        private readonly string _destination;
        private readonly bool _replaceExisting;
        private readonly IMacOsAtomicSaveBackend _backend;
        private readonly IMacOsReplacementDirectory _directory;
        private bool _replacementAttempted;
        private bool _committed;
        private int _disposed;

        public Transaction(
            string destination,
            bool replaceExisting,
            IMacOsAtomicSaveBackend backend,
            IMacOsReplacementDirectory directory,
            string temporaryExtension)
        {
            _destination = destination;
            _replaceExisting = replaceExisting;
            _backend = backend;
            _directory = directory;
            TemporaryPath = Path.Combine(directory.Path, "document" + temporaryExtension);
        }

        public string TemporaryPath { get; }

        public void Commit(Action validateDestination)
        {
            ArgumentNullException.ThrowIfNull(validateDestination);
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            if (_committed || _replacementAttempted)
                throw new InvalidOperationException("The save transaction has already attempted replacement.");

            _backend.CoordinateReplacement(_destination, () =>
            {
                if (_replacementAttempted)
                    throw new InvalidOperationException("The save transaction has already attempted replacement.");
                validateDestination();
                _replacementAttempted = true;
                try
                {
                    _backend.Publish(TemporaryPath, _destination, _replaceExisting);
                    _committed = true;
                }
                catch (IOException exception)
                {
                    // This is an OS-managed temporary location, not durable recovery storage.
                    // Surface it with Foundation's original-item location (when supplied), so
                    // a failed replacement never silently discards its possible recovery data.
                    throw new IOException(exception.Message +
                        " Temporary replacement data may remain at '" + _directory.Path + "'.", exception);
                }
            });
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            // Foundation can report a replacement failure with the original retained in its
            // temporary directory. Never delete that recovery data while unwinding a failed save.
            try
            {
                if (_replacementAttempted && !_committed)
                    _directory.PreserveForRecovery();
                _directory.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Cleanup must not mask the save/export outcome. If marking uncertain data
                // for retention failed, do not go on to dispose (and possibly delete) it.
            }
        }
    }
}

internal interface IMacOsAtomicSaveBackend
{
    IMacOsReplacementDirectory CreateReplacementDirectory(string destinationPath);
    void CoordinateReplacement(string destinationPath, Action publish);
    void Publish(string stagedPath, string destinationPath, bool replaceExisting);
}

internal interface IMacOsReplacementDirectory : IDisposable
{
    string Path { get; }
    void PreserveForRecovery();
}
