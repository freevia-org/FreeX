namespace FreeW.App.Presentation.Shell;

/// <summary>Invocation-local native adoption outcome. The witness is captured by the accepting
/// host at its ownership commit, before any delayed completion; document reference equality alone
/// cannot distinguish a later owner of the same model. File owners never retain this receipt.</summary>
public readonly struct DocumentNativeLoadReceipt
{
    private readonly Func<bool>? _isCurrent;
    private DocumentNativeLoadReceipt(Func<bool> isCurrent) { _isCurrent = isCurrent; Adopted = true; }
    public bool Adopted { get; }
    public bool IsCurrent => Adopted && _isCurrent?.Invoke() == true;
    public static DocumentNativeLoadReceipt Declined => default;
    public static DocumentNativeLoadReceipt Accept(Func<bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(isCurrent);
        return new(isCurrent);
    }
}
