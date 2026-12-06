namespace FreeX.App.Services;

/// <summary>
/// Stages a complete save separately from its destination and publishes it atomically.
/// A provider can obtain an OS replacement location without requiring access to arbitrary
/// siblings of a user-selected file. The caller durably flushes the staged output first.
/// </summary>
public interface IWorkbookSaveTransaction : IDisposable
{
    string TemporaryPath { get; }

    /// <summary>
    /// Invokes <paramref name="validateDestination"/> while holding any platform coordination,
    /// then replaces the destination without truncating it or exposing a partial write.
    /// On failure the provider must retain any original data the OS moved during replacement.
    /// </summary>
    void Commit(Action validateDestination);
}

public interface IWorkbookSaveTransactionFactory
{
    IWorkbookSaveTransaction Create(string destinationPath);
}
