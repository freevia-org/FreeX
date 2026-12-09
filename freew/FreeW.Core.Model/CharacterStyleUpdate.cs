namespace FreeW.Core.Model;

/// <summary>An authored character-style operation, separate from direct run formatting.
/// The default value preserves the existing link; clearing it is an explicit operation.</summary>
public readonly record struct CharacterStyleUpdate
{
    private enum UpdateKind { Preserve, Set, Clear }
    private readonly UpdateKind _kind;
    private readonly string? _styleId;

    private CharacterStyleUpdate(UpdateKind kind, string? styleId = null)
    { _kind = kind; _styleId = styleId; }

    public static CharacterStyleUpdate Preserve => default;
    public static CharacterStyleUpdate Clear => new(UpdateKind.Clear);

    /// <summary>Retains the exact nonblank authored ID, without trimming or resolving it.</summary>
    public static CharacterStyleUpdate Set(string styleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        return new(UpdateKind.Set, styleId);
    }

    public string? Apply(string? existingStyleId) => _kind switch
    {
        UpdateKind.Set => _styleId,
        UpdateKind.Clear => null,
        _ => existingStyleId,
    };
}
