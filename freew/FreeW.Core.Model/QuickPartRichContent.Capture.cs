using System.Xml.Linq;

namespace FreeW.Core.Model;

/// <summary>Invocation-local BODY paragraph capture. Unsupported selected nodes never become cached plain text.</summary>
public static partial class QuickPartRichCapture
{
    public static QuickPartRichCaptureResult Capture(TextDocument source,
        IReadOnlyList<QuickPartParagraphSelection> selection)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(selection);
        var issues = new List<QuickPartRichIssue>(); var paragraphs = new List<QuickPartParagraphData>();
        QuickPartRichCaptureResult Invalid(string code) => new(QuickPartRichCaptureStatus.InvalidSelection, null,
            Array.AsReadOnly(new[] { new QuickPartRichIssue(QuickPartRichIssueKind.InvalidData, code) }));
        if (selection.Count == 0) return Invalid("EmptySelection");
        var previousIndex = -1;
        for (var index = 0; index < selection.Count; index++)
        {
            var item = selection[index];
            if (item is null || item.Paragraph is null) return Invalid("ParagraphOwner");
            var p = item.Paragraph; var blockIndex = source.Blocks.FindIndex(block => ReferenceEquals(block, p));
            var text = p.PlainText;
            var exact = item.SourceStart is not null && item.SourceEnd is not null;
            if ((item.SourceStart is null) != (item.SourceEnd is null)
                || exact && (!ValidPoint(p, item.SourceStart!.Value) || !ValidPoint(p, item.SourceEnd!.Value)
                    || StoryParagraphRangeEditPlanner.RawOffset(p, item.SourceStart!.Value) != item.From
                    || StoryParagraphRangeEditPlanner.RawOffset(p, item.SourceEnd!.Value) != item.To
                    || ComparePoints(item.SourceStart!.Value, item.SourceEnd!.Value) > 0
                    || index > 0 && Boundary(item.SourceStart!.Value) != (0, 0)
                    || item.IncludesParagraphMark && Boundary(item.SourceEnd!.Value) != (p.Runs.Count, 0)))
                return Invalid("SourcePoint");
            if (blockIndex < 0 || source.Blocks.Count(block => ReferenceEquals(block, p)) != 1
                || index > 0 && blockIndex != previousIndex + 1
                || item.From < 0 || item.To < item.From || item.To > text.Length
                || !ScalarBoundary(text, item.From) || !ScalarBoundary(text, item.To)
                || item.IncludesParagraphMark && item.To != text.Length
                || index > 0 && item.From != 0
                || index + 1 < selection.Count && (!item.IncludesParagraphMark || item.To != text.Length)
                || item.From == item.To && !item.IncludesParagraphMark
                    && (!exact || ComparePoints(item.SourceStart!.Value, item.SourceEnd!.Value) == 0))
                return Invalid("SelectionRangeOrMark");
            previousIndex = blockIndex;
            if (p.BlockContentControl is not null || p.BlockCustomXml is not null || p.SectionBreak is not null
                || p.PreservedNumbering is not null || p.SpanningFieldStart is not null || p.SpanningFieldOwner is not null
                || p.EndsSpanningField || p.DropCap is not null || p.Frame is not null || p.LegacyTextBoxFrame is not null
                || p.FrameHorizontalAlignment is not null)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "ParagraphStructure"));
            if (p.ParagraphFormatRevision is not null || item.IncludesParagraphMark
                && (p.MarkRevision != RevisionKind.None || p.MarkRevisionAuthor is not null || p.MarkRevisionDateXml is not null))
                issues.Add(new(QuickPartRichIssueKind.UnsupportedRevision, "ParagraphRevision"));
            if (BookmarkBoundaryMapper.Capture(p).Any(position => position.TextOffset >= item.From && position.TextOffset <= item.To))
                issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "SelectedBookmarkBoundary"));
            if (p.BookmarkNames.Count != 0 && p.BookmarkBoundaries.Count == 0)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "LegacyParagraphBookmark"));
            var selectedRuns = exact ? StoryParagraphRangeEditPlanner.SelectedRuns([p], item.SourceStart!.Value,
                item.SourceEnd!.Value).ToHashSet(ReferenceEqualityComparer.Instance) : null;
            var runs = new List<QuickPartRunData>(); var offset = 0;
            foreach (var run in p.Runs)
            {
                var end = offset + run.Text.Length;
                if (!exact && StoryParagraphRunEditPlanner.IsAtomic(run) && run.Text.Length == 0
                    && (offset == item.From || offset == item.To)
                    && !(item.From == 0 && item.To == text.Length && item.IncludesParagraphMark))
                    return Invalid("AtomicEndpointRequiresSourcePoint");
                var selected = selectedRuns is not null ? selectedRuns.Contains(run) : run.Text.Length == 0
                    ? offset >= item.From && offset < item.To || item.From == item.To && item.IncludesParagraphMark
                    : offset < item.To && end > item.From;
                if (selected)
                {
                    var simple = IsSupportedSimpleField(run);
                    if (StoryParagraphRunEditPlanner.IsAtomic(run) && !simple
                        || simple && (item.From > offset || item.To < end) || run.Control is not null
                        || run.FieldKind == RunFieldKind.None && (run.FieldLocked || run.FieldCodeVisible)
                        || run.CommentId is not null || run.HyperlinkUrl is not null || run.HyperlinkAnchor is not null
                        || run.HyperlinkTooltip is not null)
                        issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "SelectedRunStructure"));
                    if (run.Revision != RevisionKind.None || run.RevisionAuthor is not null || run.RevisionDateXml is not null || run.FormatRevision is not null
                        || run.NestedRevision is not null || run.MoveRevisionId is not null)
                        issues.Add(new(QuickPartRichIssueKind.UnsupportedRevision, "SelectedRunRevision"));
                    var from = Math.Max(item.From - offset, 0); var to = Math.Min(item.To - offset, run.Text.Length);
                    runs.Add(new(run.Text[from..to], run.Formatting, run.StyleId)
                    { SimpleField = simple ? new(run.FieldKind, run.FieldLocked, run.FieldCodeVisible) : null });
                }
                offset = end;
            }
            paragraphs.Add(new(runs, p.Formatting, p.StyleId,
                item.IncludesParagraphMark ? new(p.MarkFormatting) : null));
        }
        if (issues.Count != 0) return Unsupported(issues);
        var context = CaptureContext(source, paragraphs, issues);
        if (context is null) return Unsupported(issues);
        var version = paragraphs.Any(p => p.Runs.Any(r => r.SimpleField is not null))
            ? QuickPartRichContent.SimpleFieldVersion : QuickPartRichContent.CurrentVersion;
        if (!QuickPartRichContent.TryCreate(new(version, paragraphs, context), out var content, out var invalid))
            return new(QuickPartRichCaptureStatus.Unsupported, null, invalid);
        return new(QuickPartRichCaptureStatus.Captured, content, Array.Empty<QuickPartRichIssue>());
    }

    // Reuse the canonical atomic grammar after removing ONLY the supported scalar field role.
    // This rejects mixed/complex/nested structural nodes rather than laundering their cached text.
    internal static bool IsSupportedSimpleField(Run run)
    {
        if (run.FieldKind == RunFieldKind.None || !Enum.IsDefined(run.FieldKind)) return false;
        var scalar = RevisionEditPlanner.RestoreRunWithText(run, new Run(run.Text), run.Text);
        scalar.FieldKind = RunFieldKind.None;
        return !StoryParagraphRunEditPlanner.IsAtomic(scalar);
    }
    internal static bool ValidPoint(Paragraph p, StoryParagraphRangePoint point)
    {
        if (p.Runs.Count == 0) return point.SourceRun is null && point.RunIndex == 0 && point.Offset == 0 && !point.AfterAtomic;
        if (point.RunIndex < 0 || point.RunIndex >= p.Runs.Count || !ReferenceEquals(p.Runs[point.RunIndex], point.SourceRun)
            || p.Runs.Count(run => ReferenceEquals(run, point.SourceRun)) != 1) return false;
        var run = point.SourceRun!;
        if (point.Offset < 0 || point.Offset > run.Text.Length) return false;
        return StoryParagraphRunEditPlanner.IsAtomic(run) ? point.Offset == (point.AfterAtomic ? run.Text.Length : 0)
            : !point.AfterAtomic && ScalarBoundary(run.Text, point.Offset);
    }
    private static (int Index, int Offset) Boundary(StoryParagraphRangePoint point) => point.SourceRun is not { } run ? (0, 0)
        : StoryParagraphRunEditPlanner.IsAtomic(run) ? (point.RunIndex + (point.AfterAtomic ? 1 : 0), 0)
        : point.Offset == run.Text.Length && run.Text.Length > 0 ? (point.RunIndex + 1, 0) : (point.RunIndex, point.Offset);
    private static int ComparePoints(StoryParagraphRangePoint first, StoryParagraphRangePoint last)
    {
        var a = Boundary(first); var b = Boundary(last); var order = a.Index.CompareTo(b.Index);
        return order != 0 ? order : a.Offset.CompareTo(b.Offset);
    }

    // Shared value capture only: neither this context nor its users grant insertion authority.
    // Copy every mutable collection/byte program before returning to an awaiting UI workflow.
    internal static QuickPartContextData? CaptureContext(TextDocument source,
        IReadOnlyList<QuickPartParagraphData> paragraphs, List<QuickPartRichIssue> issues,
        TextDocument? styleContext = null, IEnumerable<string?>? additionalStyleIds = null)
    {
        var styles = CaptureStyles(styleContext ?? source, paragraphs, issues, additionalStyleIds);
        if (issues.Count != 0) return null;
        var theme = source.Theme;
        return new(source.DefaultRun, QuickPartRichContent.CopyParagraphFormat(source.DefaultParagraph),
            Array.AsReadOnly(styles.Select(QuickPartRichContent.CopyStyle).ToArray()),
            new(theme.Name, theme.HeadingFont, theme.BodyFont, theme.EffectSetName, theme.ColorScheme,
                theme.NativeThemeXml, theme.NativeThemePartName,
                Array.AsReadOnly(theme.NativeResources.Select(resource => resource.CopyPart())
                    .Select(part => part with { Bytes = part.Bytes.ToArray() }).ToArray())),
            source.ThemeScriptFonts,
            Array.AsReadOnly(CaptureFonts(source, paragraphs, styles).Select(font => font with
            { Regular = font.Regular?.ToArray(), Bold = font.Bold?.ToArray(), Italic = font.Italic?.ToArray(),
                BoldItalic = font.BoldItalic?.ToArray() }).ToArray()),
            source.Preserved.DocumentDefaults is { } defaults ? new(Xml(defaults.Original),
                Xml(defaults.RunProjection), Xml(defaults.ParagraphProjection)) : null,
            source.UseWordApplicationDefaultRunFormatting, source.UseWordApplicationDefaultLineSpacing,
            source.CompatibilityMode, Array.AsReadOnly(source.CompatibilityFlags.ToArray()),
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(source.Preserved.ContentTypeDefaults, StringComparer.OrdinalIgnoreCase)));
    }

    private static IReadOnlyList<DocumentStyle> CaptureStyles(TextDocument source,
        IReadOnlyList<QuickPartParagraphData> paragraphs, List<QuickPartRichIssue> issues, IEnumerable<string?>? additionalStyleIds = null)
    {
        var pending = new Queue<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DocumentStyle>();
        void Add(string? id) { if (id is not null) pending.Enqueue(id); }
        foreach (var id in additionalStyleIds ?? []) Add(id);
        foreach (var p in paragraphs) { Add(p.StyleId); foreach (var r in p.Runs) Add(r.StyleId); }
        foreach (var pair in source.Styles.Where(p => p.Value.IsDefault && p.Value.Type is StyleType.Paragraph or StyleType.Character)) Add(pair.Key);
        while (pending.TryDequeue(out var id))
        {
            if (!seen.Add(id)) continue;
            if (!source.Styles.TryGetValue(id, out var style) || style.Id != id)
            { issues.Add(new(QuickPartRichIssueKind.MissingResource, "StyleReference")); continue; }
            result.Add(style); Add(style.BasedOnStyleId); Add(style.LinkedStyleId); Add(style.NextStyleId);
            if (style.PreservedTableStyleXml is { } raw)
            {
                try
                {
                    using var input = new StringReader(raw);
                    using var reader = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings
                        { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    foreach (var reference in XElement.Load(reader).Descendants().Where(e => e.Name == w + "pStyle" || e.Name == w + "rStyle"))
                        Add((string?)reference.Attribute(w + "val"));
                }
                catch (System.Xml.XmlException) { issues.Add(new(QuickPartRichIssueKind.InvalidData, "TableStyleXml")); }
            }
        }
        return result;
    }
    private static IReadOnlyList<EmbeddedFont> CaptureFonts(TextDocument source,
        IReadOnlyList<QuickPartParagraphData> paragraphs, IReadOnlyList<DocumentStyle> styles)
    {
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? family) { if (family is not null) families.Add(family); }
        void Format(RunFormatting value)
        { Add(value.FontFamily); Add(value.EastAsiaFontFamily); Add(value.ComplexScriptFontFamily); Add(value.SymbolFont); }
        Format(source.DefaultRun);
        foreach (var p in paragraphs)
        { foreach (var r in p.Runs) Format(r.Formatting); if (p.SelectedMark?.Formatting is { } mark) Format(mark); }
        foreach (var style in styles)
        {
            Format(style.Run);
            if (style.PreservedTableStyleXml is { } xml)
            {
                using var input = new StringReader(xml);
                using var reader = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings
                    { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
                foreach (var attribute in XElement.Load(reader).DescendantsAndSelf()
                    .Where(e => e.Name.LocalName == "rFonts").Attributes()
                    .Where(a => a.Name.LocalName is "ascii" or "hAnsi" or "eastAsia" or "cs")) Add(attribute.Value);
            }
        }
        Add(source.Theme.HeadingFont); Add(source.Theme.BodyFont);
        if (source.ThemeScriptFonts is { } script)
        { Add(script.MajorEastAsia); Add(script.MinorEastAsia); Add(script.MajorComplexScript); Add(script.MinorComplexScript); Add(script.MajorBidiScript); Add(script.MinorBidiScript); }
        return source.EmbeddedFonts.Where(font => families.Contains(font.Family)).ToArray();
    }
    private static bool ScalarBoundary(string text, int offset) => offset == 0 || offset == text.Length
        || !char.IsHighSurrogate(text[offset - 1]) || !char.IsLowSurrogate(text[offset]);
    private static string? Xml(XElement? value) => value?.ToString(SaveOptions.DisableFormatting);
    private static QuickPartRichCaptureResult Unsupported(List<QuickPartRichIssue> issues) =>
        new(QuickPartRichCaptureStatus.Unsupported, null, Array.AsReadOnly(issues.ToArray()));
}
