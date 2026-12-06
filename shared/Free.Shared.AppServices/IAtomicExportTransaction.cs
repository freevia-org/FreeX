namespace Free.Shared.AppServices;

/// <summary>Stages export bytes separately from the destination and atomically publishes them.</summary>
public interface IAtomicExportTransaction : IDisposable
{
    string TemporaryPath { get; }

    Stream OpenWrite(bool useAsync);

    /// <summary>
    /// Validates immediately before publication, inside any platform coordination. An uncertain
    /// failed publication must retain any original or staged data the OS moved during replacement.
    /// Disposal performs best-effort cleanup without changing the operation outcome.
    /// </summary>
    void Commit(Action validateDestination);
}

public interface IAtomicExportTransactionFactory
{
    /// <summary>
    /// Returns a transaction with a separate path ending in <paramref name="temporaryExtension"/>.
    /// This applies to injected platform factories: the path must not exist until OpenWrite or
    /// the external path renderer creates it. The executor's legacy default stream lease instead
    /// intentionally reserves its file immediately, preserving that existing contract.
    /// </summary>
    IAtomicExportTransaction Create(string destinationPath, string temporaryExtension);
}
