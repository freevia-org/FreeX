using System.Security.Cryptography;

namespace FreeW.Core.Model;

[Flags]
public enum HeaderFooterSourceConstraints
{
    None = 0,
    NumberingReferences = 1,
    CommentReferences = 2,
    WriterOwnedDependencies = 4,
}

/// <summary>
/// Immutable identity of an uninterpreted story and its original OPC graph. Bytes remain in the owning
/// document's Preserved.Parts; fingerprints prevent an unaware caller from changing or dropping them.
/// Strict input is captured after the reader's package-wide namespace normalization.
/// </summary>
public sealed class HeaderFooterOriginalSource
{
    private sealed record PartFingerprint(string Name, string Hash, string? ContentType,
        string? RelationshipType, string? PackageRelationshipType);
    private readonly PartFingerprint[] _parts;
    private readonly KeyValuePair<string, string>[] _defaults;
    public string PartName { get; }
    public string UnsupportedReason { get; }
    public bool IsHeader { get; }
    public HeaderFooterSourceConstraints Constraints { get; }
    public IReadOnlyList<string> PartNames => Array.AsReadOnly(_parts.Select(part => part.Name).ToArray());

    public HeaderFooterOriginalSource(string partName, string unsupportedReason,
        IEnumerable<PreservedPart> parts, HeaderFooterSourceConstraints constraints = HeaderFooterSourceConstraints.None, bool isHeader = true,
        IReadOnlyDictionary<string, string>? requiredContentTypeDefaults = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(partName);
        ArgumentException.ThrowIfNullOrWhiteSpace(unsupportedReason);
        ArgumentNullException.ThrowIfNull(parts);
        PartName = partName;
        UnsupportedReason = unsupportedReason;
        Constraints = constraints;
        IsHeader = isHeader;
        _parts = parts.Select(Fingerprint).ToArray();
        _defaults = requiredContentTypeDefaults?.ToArray() ?? [];
        if (!_parts.Any(part => part.Name == partName) || _parts.Select(part => part.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != _parts.Length)
            throw new ArgumentException("A source graph requires its root and unique OPC part names.", nameof(parts));
    }

    private HeaderFooterOriginalSource(HeaderFooterOriginalSource source)
    {
        PartName = source.PartName; UnsupportedReason = source.UnsupportedReason; Constraints = source.Constraints; IsHeader = source.IsHeader;
        _parts = source._parts.ToArray();
        _defaults = source._defaults.ToArray();
    }

    public HeaderFooterOriginalSource Duplicate() => new(this);

    public bool MatchesParts(IEnumerable<PreservedPart> parts, IReadOnlyDictionary<string, string>? contentTypeDefaults = null)
    {
        var byName = new Dictionary<string, PreservedPart>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
            if (!byName.TryAdd(part.PartName, part)) return false;
        return _parts.All(part => byName.TryGetValue(part.Name, out var value) && Fingerprint(value) == part)
            && _parts.Where(part => part.ContentType is null).All(part =>
                _defaults.Any(item => string.Equals(item.Key, Path.GetExtension(part.Name).TrimStart('.'), StringComparison.OrdinalIgnoreCase)))
            && _defaults.All(item => contentTypeDefaults is not null
                && contentTypeDefaults.TryGetValue(item.Key, out var value) && value == item.Value);
    }

    private static PartFingerprint Fingerprint(PreservedPart part) => new(part.PartName,
        Convert.ToHexString(SHA256.HashData(part.Bytes)), part.ContentTypeOverride,
        part.RelationshipType, part.PackageRelationshipType);
}

public sealed partial class HeaderFooter
{
    public HeaderFooterOriginalSource? OriginalSource { get; private init; }
    /// <summary>Source-only stories have no editable or display projection in this foundation.</summary>
    public bool IsReadOnly => OriginalSource is not null;

    public static HeaderFooter FromPreservedSource(HeaderFooterOriginalSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new HeaderFooter { OriginalSource = source };
    }

    public void EnsurePreservedSourceProjectionUnchanged()
    {
        if (OriginalSource is not null && (HasOrderedBlocks || Table is not null || Paragraphs.Count != 0))
            throw new HeaderFooterIntegrityException("PreservedSourceProjectionChanged",
                "A preserved-only header/footer cannot accept editable projection content.");
    }
}
