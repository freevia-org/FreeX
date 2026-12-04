namespace FreeW.Core.Model;

/// <summary>Document-aware paragraph outline semantics, separate from raw transport declarations.</summary>
public static class ParagraphOutlineResolver
{
    /// <summary>
    /// Returns UI outline depth (legacy Title=0, headings=1..9), or null for body text.
    /// Word ignores direct outline overrides on associated Heading1..Heading9 styles (MS-OE376 §2.1.55).
    /// Other named styles keep direct, based-on and document-default presence distinct.
    /// </summary>
    public static int? ResolveLevel(Paragraph paragraph, TextDocument? document = null)
    {
        var resolved = Resolve(paragraph, document);
        return resolved.NativeValue is { } value ? value == 9 ? null : value + 1
            : resolved.LegacyTitle ? 0 : null;
    }

    /// <summary>Effective native 0..9 value; legacy UI-only Title classification does not author a value.</summary>
    public static int? ResolveValue(Paragraph paragraph, TextDocument? document = null) => Resolve(paragraph, document).NativeValue;

    public static bool TryGetLevel(Paragraph paragraph, TextDocument? document, out int level)
    {
        var resolved = ResolveLevel(paragraph, document); level = resolved ?? 0; return resolved.HasValue;
    }

    private readonly record struct Result(int? NativeValue, bool LegacyTitle = false);
    private static Result Resolve(Paragraph paragraph, TextDocument? document)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        if (TryWordHeadingId(paragraph.StyleId, out var wordLevel)) return new(wordLevel - 1);
        if (paragraph.Formatting.OutlineLevel is { } direct) return new(Validate(direct));
        var styleId = paragraph.StyleId;
        if (document is not null && string.IsNullOrWhiteSpace(styleId))
            styleId = DocumentStyle.FindDefaultParagraphStyleId(document);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Result? legacy = null;
        while (!string.IsNullOrWhiteSpace(styleId) && seen.Add(styleId))
        {
            if (DocumentOutline.TryGetLevel(styleId, out var level))
                legacy ??= level == 0 ? new Result(null, true) : new Result(Math.Min(level, 9) - 1);
            if (document is null || !document.Styles.TryGetValue(styleId, out var style)) break;
            if (GetStyleOutlineLevel(style) is { } authored) return new(authored);
            styleId = style.BasedOnStyleId;
        }
        if (document?.DefaultParagraph.OutlineLevel is { } defaults) return new(Validate(defaults));
        return legacy ?? new Result(null);
    }

    /// <summary>
    /// Both model spellings address one native style property. Equal values are harmless; conflicting
    /// values cannot be serialized faithfully as two w:outlineLvl nodes and require an explicit choice.
    /// </summary>
    public static int? GetStyleOutlineLevel(DocumentStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        if (style.Paragraph.OutlineLevel is { } raw && style.OutlineLevel is { } legacy && raw != legacy)
            throw new InvalidOperationException($"Style '{style.Id}' contains conflicting paragraph and style outline levels.");
        var value = style.Paragraph.OutlineLevel ?? style.OutlineLevel;
        if (value is < 0 or > 9) throw new ArgumentOutOfRangeException(nameof(style), "Outline levels must be in 0..9.");
        return value;
    }

    private static int Validate(int value) => value is >= 0 and <= 9 ? value
        : throw new ArgumentOutOfRangeException(nameof(value), "Outline levels must be in 0..9.");
    private static bool TryWordHeadingId(string? id, out int level)
    {
        for (var candidate = 1; candidate <= 9; candidate++)
            if (string.Equals(id, "Heading" + candidate, StringComparison.OrdinalIgnoreCase))
            { level = candidate; return true; }
        level = 0; return false;
    }
}
