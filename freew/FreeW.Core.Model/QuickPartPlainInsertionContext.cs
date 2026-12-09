namespace FreeW.Core.Model;

/// <summary>Frozen plain-text insertion typography, not an owner or permission certificate.
/// The renderer supplies its established raw typing seed before awaiting a dialog. Actual text
/// is validated and materialized later; no placeholder text is used to infer formatting.</summary>
public sealed class QuickPartPlainInsertionContext
{
    private readonly QuickPartContextData _context;
    private readonly ParagraphFormatting _paragraphFormatting;
    private readonly string? _paragraphStyleId;
    private readonly RunFormatting? _markFormatting;
    private readonly RunFormatting _runFormatting;
    private readonly string? _characterStyleId;

    private QuickPartPlainInsertionContext(QuickPartContextData context, Paragraph paragraph,
        RunFormatting formatting, string? styleId)
    {
        _context = context;
        _paragraphFormatting = QuickPartRichContent.CopyParagraphFormat(paragraph.Formatting);
        _paragraphStyleId = paragraph.StyleId; _markFormatting = paragraph.MarkFormatting;
        _runFormatting = formatting; _characterStyleId = styleId;
    }

    /// <summary>Captures source values without insertion authority. Only an already validated
    /// pending named-style intent may request detached missing built-in planning.</summary>
    public static bool TryCapture(TextDocument source, Paragraph sourceParagraph,
        RunFormatting rawInsertionFormatting, string? characterStyleId,
        out QuickPartPlainInsertionContext? context, out IReadOnlyList<QuickPartRichIssue> issues,
        bool includeMissingBuiltInStyle = false)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(sourceParagraph);
        ArgumentNullException.ThrowIfNull(rawInsertionFormatting);
        context = null;
        var found = new List<QuickPartRichIssue>();
        // This is a closure request, not captured selected content. The mark's raw value is needed
        // only if the eventual plain text actually contains an owned paragraph separator.
        var values = new QuickPartParagraphData[] { new([new(string.Empty, rawInsertionFormatting, characterStyleId)],
            sourceParagraph.Formatting, sourceParagraph.StyleId, new(sourceParagraph.MarkFormatting)) };
        TextDocument? plannedCatalog = null;
        if (includeMissingBuiltInStyle && characterStyleId is not null && !source.Styles.ContainsKey(characterStyleId))
        {
            // A validated pending built-in intent may not yet have seeded canonical definitions.
            // Plan exactly the existing lazy catalog policy; capture never writes the source.
            plannedCatalog = NamedStyleCatalogDeltaCommand.PlanningDocument(source);
            BuiltInStyles.EnsureSeeded(plannedCatalog, characterStyleId);
        }
        var frozen = QuickPartRichCapture.CaptureContext(source, values, found, plannedCatalog);
        issues = Array.AsReadOnly(found.ToArray());
        if (frozen is null) return false;
        context = new(frozen, sourceParagraph, rawInsertionFormatting, characterStyleId);
        return true;
    }

    /// <summary>CRLF and lone CR are paragraph separators, as is LF. Leading, consecutive and
    /// terminal separators remain explicit marks; the final unmarked segment joins the original
    /// destination tail. Empty text yields no fragment and cannot consume pending intent.</summary>
    public bool TryCreateContent(string text, out QuickPartRichContent? content,
        out IReadOnlyList<QuickPartRichIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(text);
        content = null; issues = Array.Empty<QuickPartRichIssue>();
        if (text.Length == 0) return false;
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var paragraphs = lines.Select((line, index) => new QuickPartParagraphData(
            [new(line, _runFormatting, _characterStyleId)], _paragraphFormatting, _paragraphStyleId,
            index + 1 < lines.Length ? new QuickPartSelectedMarkData(_markFormatting) : null)).ToArray();
        return QuickPartRichContent.TryCreate(new(QuickPartRichContent.CurrentVersion, paragraphs, _context),
            out content, out issues);
    }
}
