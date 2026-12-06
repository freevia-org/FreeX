using Free.Shared.AppServices;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

/// <summary>Adapts the same selected-item Foundation transaction used by workbook saves.</summary>
internal sealed class MacOsAtomicExportTransactionFactory(MacOsWorkbookSaveTransactionFactory saveTransactions)
    : IAtomicExportTransactionFactory
{
    public IAtomicExportTransaction Create(string destinationPath, string temporaryExtension) =>
        new Transaction(saveTransactions.Create(destinationPath, temporaryExtension));

    private sealed class Transaction(IWorkbookSaveTransaction saveTransaction) : IAtomicExportTransaction
    {
        public string TemporaryPath => saveTransaction.TemporaryPath;

        public Stream OpenWrite(bool useAsync) => new FileStream(
            TemporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
            useAsync ? FileOptions.Asynchronous : FileOptions.None);

        public void Commit(Action validateDestination) => saveTransaction.Commit(validateDestination);
        public void Dispose() => saveTransaction.Dispose();
    }
}
