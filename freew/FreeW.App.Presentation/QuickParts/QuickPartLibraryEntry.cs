using FreeW.Core.Model;

namespace FreeW.App.Presentation.QuickParts;

/// <summary>Gallery/category-qualified identity. Legacy name-only APIs remain separate.</summary>
public sealed record QuickPartIdentity
{
    public QuickPartIdentity(string name, string? gallery = null, string? category = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Gallery = string.IsNullOrWhiteSpace(gallery) ? QuickPart.DefaultGallery : gallery.Trim();
        Category = string.IsNullOrWhiteSpace(category) ? QuickPart.DefaultCategory : category.Trim();
    }
    public string Name { get; }
    public string Gallery { get; }
    public string Category { get; }
    internal bool Matches(QuickPartIdentity? other) => other is not null
        && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Gallery, other.Gallery, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Category, other.Category, StringComparison.OrdinalIgnoreCase);
    internal static QuickPartIdentity Of(QuickPart part) => new(part.Name, part.Gallery, part.Category);
}

public enum QuickPartEntryAvailability { PlainText, RichFragment, Unsupported, Invalid }

/// <summary>Immutable picker snapshot; unavailable entries never carry plain insertion authority.</summary>
public sealed class QuickPartLibraryEntry
{
    internal QuickPartLibraryEntry(QuickPartIdentity? identity, QuickPart? part,
        QuickPartEntryAvailability availability, string? error, string token)
    { Identity = identity; Part = part; Availability = availability; Error = error; Token = token; }
    public QuickPartIdentity? Identity { get; }
    public QuickPart? Part { get; }
    public QuickPartEntryAvailability Availability { get; }
    public string? Error { get; }
    public bool CanInsert => Part is not null;
    internal string Token { get; }
}
