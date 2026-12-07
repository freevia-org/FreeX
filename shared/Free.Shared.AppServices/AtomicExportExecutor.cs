namespace Free.Shared.AppServices;

public enum AtomicExportValidationIssue
{
    DestinationPathMissing,
    DestinationPathInvalid,
    DestinationIsDirectory,
    DestinationParentIsFile,
}

public enum AtomicExportFailureStage
{
    DestinationValidation,
    TemporaryFileCreation,
    Rendering,
    Flushing,
    ReplacingDestination,
}

public sealed record AtomicExportFailure(
    AtomicExportFailureStage Stage,
    string? Message = null);

public delegate ValueTask<TArtifact> AtomicExportRenderPort<TArtifact>(
    Stream output,
    CancellationToken cancellationToken);

public delegate ValueTask<TArtifact> AtomicExportPathRenderPort<TArtifact>(
    string outputPath,
    CancellationToken cancellationToken);

/// <summary>
/// Owns the product-neutral file lifecycle for exports rendered to a stream or native output
/// path. Format planning, destination pickers, localized presentation, and product rendering
/// remain with the caller.
/// </summary>
public sealed class AtomicExportExecutor
{
    private readonly Func<string, TemporaryFileLease> _createTemporaryFile;
    private readonly Func<string, TemporaryFileLease> _createTemporaryPathFile;
    private readonly Action<string, string> _replaceDestination;
    private readonly IAtomicExportTransactionFactory? _transactionFactory;

    public AtomicExportExecutor()
        : this(
            AtomicFileWriter.CreateTempLease,
            CreatePathRenderTemporaryFile,
            AtomicFileWriter.ReplaceTarget)
    {
    }

    public AtomicExportExecutor(IAtomicExportTransactionFactory transactionFactory)
        : this()
    {
        _transactionFactory = transactionFactory ?? throw new ArgumentNullException(nameof(transactionFactory));
    }

    internal AtomicExportExecutor(
        Func<string, TemporaryFileLease> createTemporaryFile,
        Action<string, string> replaceDestination)
        : this(createTemporaryFile, CreatePathRenderTemporaryFile, replaceDestination)
    {
    }

    internal AtomicExportExecutor(
        Func<string, TemporaryFileLease> createTemporaryFile,
        Func<string, TemporaryFileLease> createTemporaryPathFile,
        Action<string, string> replaceDestination)
    {
        _createTemporaryFile = createTemporaryFile ??
            throw new ArgumentNullException(nameof(createTemporaryFile));
        _createTemporaryPathFile = createTemporaryPathFile ??
            throw new ArgumentNullException(nameof(createTemporaryPathFile));
        _replaceDestination = replaceDestination ??
            throw new ArgumentNullException(nameof(replaceDestination));
    }

    public async Task<OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>>
        ExecuteAsync<TArtifact>(
            string? destinationPath,
            AtomicExportRenderPort<TArtifact> renderAsync,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderAsync);

        return await ExecuteCoreAsync(
            destinationPath,
            _createTemporaryFile,
            preserveExtension: false,
            async (temporaryFile, setStage, token) =>
            {
                var output = temporaryFile.OpenWrite(useAsync: true);
                await using var outputLifetime = output.ConfigureAwait(false);
                setStage(AtomicExportFailureStage.Rendering);
                var artifact = await renderAsync(output, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();

                setStage(AtomicExportFailureStage.Flushing);
                await output.FlushAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (output is FileStream fileStream)
                    fileStream.Flush(flushToDisk: true);
                token.ThrowIfCancellationRequested();
                return artifact;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a renderer that requires a file-system path, such as a native media encoder.
    /// The renderer receives an owned temporary path with the destination extension;
    /// the destination is replaced only after rendering and durable flushing complete.
    /// </summary>
    public async Task<OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>>
        ExecutePathAsync<TArtifact>(
            string? destinationPath,
            AtomicExportPathRenderPort<TArtifact> renderAsync,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(renderAsync);

        return await ExecuteCoreAsync(
            destinationPath,
            _createTemporaryPathFile,
            preserveExtension: true,
            async (temporaryFile, setStage, token) =>
            {
                setStage(AtomicExportFailureStage.Rendering);
                var artifact = await renderAsync(temporaryFile.TemporaryPath, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();

                setStage(AtomicExportFailureStage.Flushing);
                var output = new FileStream(
                    temporaryFile.TemporaryPath,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.Read,
                    bufferSize: 81920,
                    FileOptions.Asynchronous);
                await using var outputLifetime = output.ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                output.Flush(flushToDisk: true);
                token.ThrowIfCancellationRequested();
                return artifact;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>>
        ExecuteCoreAsync<TArtifact>(
            string? destinationPath,
            Func<string, TemporaryFileLease> createTemporaryFile,
            bool preserveExtension,
            Func<
                IAtomicExportTransaction,
                Action<AtomicExportFailureStage>,
                CancellationToken,
                ValueTask<TArtifact>> renderAsync,
            CancellationToken cancellationToken)
    {
        string? fullDestinationPath = null;
        IAtomicExportTransaction? temporaryFile = null;
        var failureStage = AtomicExportFailureStage.DestinationValidation;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var validationIssue = ValidateDestination(destinationPath, out fullDestinationPath);
            if (validationIssue is { } issue)
            {
                return OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>
                    .ValidationFailure(issue, path: fullDestinationPath);
            }

            cancellationToken.ThrowIfCancellationRequested();
            failureStage = AtomicExportFailureStage.TemporaryFileCreation;
            var extension = preserveExtension ? GetTemporaryExtension(fullDestinationPath!) : ".tmp";
            temporaryFile = _transactionFactory is null
                ? new DefaultTransaction(
                    createTemporaryFile(fullDestinationPath!) ??
                        throw new InvalidOperationException("The temporary file factory returned null."),
                    fullDestinationPath!, _replaceDestination)
                : _transactionFactory.Create(fullDestinationPath!, extension) ??
                    throw new InvalidOperationException("The export transaction factory returned null.");
            if (_transactionFactory is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(temporaryFile.TemporaryPath);
                if (PlatformPathIdentityComparer.Current.Equals(
                        Path.GetFullPath(temporaryFile.TemporaryPath), fullDestinationPath))
                    throw new InvalidOperationException("An export transaction must stage separately from its destination.");
                if (preserveExtension && !string.Equals(
                        Path.GetExtension(temporaryFile.TemporaryPath), extension, StringComparison.Ordinal))
                    throw new InvalidOperationException("An export transaction must preserve the renderer's file extension.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var artifact = await renderAsync(
                temporaryFile,
                stage => failureStage = stage,
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            failureStage = AtomicExportFailureStage.ReplacingDestination;
            // Coordination may wait for another writer; honor cancellation after access is
            // granted and before the OS publishes any bytes over the selected destination.
            temporaryFile.Commit(cancellationToken.ThrowIfCancellationRequested);

            return OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>
                .Completed(artifact, fullDestinationPath);
        }
        catch (OperationCanceledException ex)
        {
            return OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>
                .Cancel(path: fullDestinationPath, exception: ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return OperationOutcome<TArtifact, AtomicExportValidationIssue, AtomicExportFailure>
                .Failure(
                    new AtomicExportFailure(failureStage, ex.Message),
                    ex,
                    path: fullDestinationPath);
        }
        finally
        {
            try
            {
                temporaryFile?.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Match TemporaryFileLease.Release's best-effort cleanup contract. A provider
                // cleanup error must not replace the completed, canceled, or failed outcome.
            }
        }
    }

    private static TemporaryFileLease CreatePathRenderTemporaryFile(string destinationPath)
    {
        var fullDestinationPath = Path.GetFullPath(destinationPath);
        var extension = GetTemporaryExtension(fullDestinationPath);

        return TemporaryFileLease.CreateForExternalWriter(
            $".{Path.GetFileNameWithoutExtension(fullDestinationPath)}.",
            extension,
            Path.GetDirectoryName(fullDestinationPath));
    }

    private static string GetTemporaryExtension(string path) =>
        string.IsNullOrEmpty(Path.GetExtension(path)) ? ".tmp" : Path.GetExtension(path);

    private sealed class DefaultTransaction(
        TemporaryFileLease file,
        string destinationPath,
        Action<string, string> replaceDestination) : IAtomicExportTransaction
    {
        public string TemporaryPath => file.Path;
        public Stream OpenWrite(bool useAsync) => file.OpenWrite(useAsync);
        public void Commit(Action validateDestination)
        {
            validateDestination();
            replaceDestination(file.Path, destinationPath);
            file.Commit();
        }
        public void Dispose() => file.Release();
    }

    private static AtomicExportValidationIssue? ValidateDestination(
        string? destinationPath,
        out string? fullDestinationPath)
    {
        fullDestinationPath = null;
        if (string.IsNullOrWhiteSpace(destinationPath))
            return AtomicExportValidationIssue.DestinationPathMissing;

        try
        {
            fullDestinationPath = Path.GetFullPath(destinationPath);
        }
        catch (Exception ex) when (
            ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return AtomicExportValidationIssue.DestinationPathInvalid;
        }

        if (string.IsNullOrEmpty(Path.GetFileName(fullDestinationPath)))
            return AtomicExportValidationIssue.DestinationPathInvalid;

        if (Directory.Exists(fullDestinationPath))
            return AtomicExportValidationIssue.DestinationIsDirectory;

        for (var parent = Path.GetDirectoryName(fullDestinationPath);
             !string.IsNullOrEmpty(parent);
             parent = Path.GetDirectoryName(parent))
        {
            if (File.Exists(parent))
                return AtomicExportValidationIssue.DestinationParentIsFile;
        }

        return null;
    }
}
