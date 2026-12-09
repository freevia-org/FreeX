using System.Xml.Linq;
namespace FreeW.Core.Model;

// A concrete, detached import proposal. Only the BODY command may publish these owners.
internal sealed partial class QuickPartResourceDelta
{
    private KeyValuePair<string, DocumentStyle>[] _styles;
    private DocumentStyle[] _styleValues;
    private QuickPartBodyInsertTarget.SourceFormattingToken[] _styleSources;
    private readonly EmbeddedFont[] _fonts;
    private readonly byte[]?[][] _fontValues;
    private sealed record PlanningState(TextDocument Context,
        IReadOnlyDictionary<string, string> StyleMap, HashSet<string> ReservedIds);
    private PlanningState? _planning;
    private int _insertedStyles, _insertedFonts;
    private PlanningState Planning => _planning ?? throw new InvalidOperationException("The Quick Part import plan is sealed.");
    internal TextDocument PlanningContext => Planning.Context;
    internal void SealPlanning() => _planning = null;
    private QuickPartResourceDelta(TextDocument planning, Dictionary<string, string> map,
        List<KeyValuePair<string, DocumentStyle>> styles, List<EmbeddedFont> fonts, HashSet<string> reservedIds)
    {
        _planning = new(planning, map, reservedIds); _styles = styles.ToArray(); _fonts = fonts.ToArray();
        _styleValues = _styles.Select(pair => NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value)).ToArray();
        _styleSources = _styles.Select(pair => new QuickPartBodyInsertTarget.SourceFormattingToken(pair.Value.Paragraph)).ToArray();
        _fontValues = _fonts.Select(font => Faces(font).Select(face => face?.ToArray()).ToArray()).ToArray();
    }
    internal string? MapStyle(string? id) => id is null ? null : Planning.StyleMap.TryGetValue(id, out var mapped)
        ? mapped : throw new ArgumentException("A Quick Part style reference has no captured definition.");
    internal static bool TryPlan(TextDocument destination, TextDocument source,
        out QuickPartResourceDelta? result, out string? refusal)
    {
        result = null; refusal = null;
        var planning = new TextDocument
        {
            DefaultRun = destination.DefaultRun,
            DefaultParagraph = destination.DefaultParagraph with { TabStops = destination.DefaultParagraph.TabStops.ToArray() },
            Theme = destination.Theme, ThemeScriptFonts = destination.ThemeScriptFonts,
            UseWordApplicationDefaultRunFormatting = destination.UseWordApplicationDefaultRunFormatting,
            UseWordApplicationDefaultLineSpacing = destination.UseWordApplicationDefaultLineSpacing,
            CompatibilityMode = destination.CompatibilityMode
        };
        planning.Preserved.DocumentDefaults = destination.Preserved.DocumentDefaults?.Duplicate();
        planning.CompatibilityFlags.AddRange(destination.CompatibilityFlags);
        foreach (var pair in destination.Styles) planning.Styles.Add(pair.Key, NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value));
        planning.EmbeddedFonts.AddRange(destination.EmbeddedFonts);
        if (!TryTableStyleDefinitions(source, out var sourceStyles, out refusal)) return false;
        var styles = new List<KeyValuePair<string, DocumentStyle>>();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var users = new QuickPartResourceUsers(destination);
        var ids = destination.Styles.Keys.Concat(users.StyleIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = destination.Styles.Values.Select(style => style.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in sourceStyles)
        {
            if (pair.Key != pair.Value.Id || pair.Value.Type is not (StyleType.Character or StyleType.Paragraph or StyleType.Table)
                || pair.Value.PreservedNumbering is not null)
            { refusal = "The Quick Part needs a style resource kind outside this paragraph import."; return false; }
            if (destination.Styles.TryGetValue(pair.Key, out var existing)
                && SameCapturedStyle(existing, pair.Value))
            { map.Add(pair.Key, pair.Key); continue; }
            var id = pair.Key; var ordinal = 1;
            while (!ids.Add(id)) id = pair.Key + "_QuickPart" + ordinal++;
            map.Add(pair.Key, id);
        }
        // Equal local properties do not prove equal inherited style semantics. A dependency
        // that was remapped forces every reused dependent to become an imported definition too.
        var reused = sourceStyles.Where(pair => map[pair.Key] == pair.Key
            && destination.Styles.TryGetValue(pair.Key, out var existing)
            && SameCapturedStyle(existing, pair.Value))
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var id in reused.ToArray())
            {
                var style = sourceStyles[id];
                if (!StyleDependencies(style)
                        .Any(dependency => dependency is not null && map.TryGetValue(dependency, out var mapped) && mapped != dependency)) continue;
                var fresh = id; var ordinal = 1;
                while (!ids.Add(fresh)) fresh = id + "_QuickPart" + ordinal++;
                map[id] = fresh; reused.Remove(id); changed = true;
            }
        }
        string? Remap(string? id) => id is null ? null : map.TryGetValue(id, out var mapped) ? mapped : null;
        foreach (var pair in sourceStyles)
        {
            if (reused.Contains(pair.Key)) continue;
            var original = pair.Value;
            if (StyleDependencies(original).Any(id => id is not null && !map.ContainsKey(id)))
            { refusal = "The Quick Part style closure is incomplete."; return false; }
            var name = original.Name; var ordinal = 1;
            while (!names.Add(name)) name = original.Name + " (Quick Part " + ordinal++ + ")";
            // Imported defaults must never replace the destination's document-wide defaults.
            var copy = new DocumentStyle(original)
            {
                Id = map[pair.Key], Name = name, IsDefault = false,
                BasedOnStyleId = Remap(original.BasedOnStyleId), LinkedStyleId = Remap(original.LinkedStyleId),
                NextStyleId = Remap(original.NextStyleId),
                Paragraph = original.Paragraph with { TabStops = original.Paragraph.TabStops.ToArray() },
                PreservedTableStyleXml = RemapTableStyle(original.PreservedTableStyleXml, map)
            };
            styles.Add(new(copy.Id, copy)); planning.Styles.Add(copy.Id, copy);
        }
        var fonts = new List<EmbeddedFont>();
        foreach (var font in source.EmbeddedFonts)
        {
            var existing = destination.EmbeddedFonts.Where(item => string.Equals(item.Family, font.Family, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (existing.Length > 0)
            {
                if (existing.Length != 1 || !SameFont(existing[0], font))
                { refusal = "A Quick Part embedded font conflicts with an existing family/face program."; return false; }
                continue;
            }
            if (users.FontFamilies.Contains(font.Family, StringComparer.OrdinalIgnoreCase))
            { refusal = "A newly embedded Quick Part family is already used without an identical destination font program."; return false; }
            var copy = new EmbeddedFont(font.Family, font.Regular?.ToArray(), font.Bold?.ToArray(), font.Italic?.ToArray(), font.BoldItalic?.ToArray());
            fonts.Add(copy); planning.EmbeddedFonts.Add(copy);
        }
        result = new(planning, map, styles, fonts, ids); return true;
    }
    internal bool TryProjectRun(TextDocument sourceContext, Paragraph sourceParagraph, Run sourceRun,
        Paragraph output, string? mappedStyle, out RunFormatting formatting, out string? refusal)
    {
        formatting = RunFormatting.Default;
        if (!EffectsContextIsRepresentable(sourceContext, ThemeFontTokenResolver.ApplyForRendering(
                RunStyleCascade.Resolve(sourceContext, sourceParagraph, sourceRun), sourceContext), out refusal)) return false;
        return QuickPartRunFormattingBridge.TryProject(sourceContext, sourceParagraph, sourceRun,
            PlanningContext, output, mappedStyle, out formatting, out refusal);
    }
    internal bool TryProjectTable(TextDocument sourceContext, Table source, out Table? table, out string? refusal)
    {
        table = null; refusal = null;
        var output = (Table)DocumentModelCloner.CloneBlock(source, RevisionClonePolicy.Preserve);
        output.TableStyleId = MapStyle(source.TableStyleId ?? sourceContext.Styles.Values
            .FirstOrDefault(style => style.IsDefault && style.Type == StyleType.Table)?.Id);
        for (var row = 0; row < source.Rows.Count; row++)
        for (var column = 0; column < source.Rows[row].Cells.Count; column++)
        {
            var cell = source.Rows[row].Cells[column]; var destinationCell = output.Rows[row].Cells[column];
            for (var index = 0; index < cell.Paragraphs.Count; index++)
            {
                var original = cell.Paragraphs[index]; var paragraph = destinationCell.Paragraphs[index];
                paragraph.StyleId = MapStyle(original.StyleId ?? DocumentStyle.FindDefaultParagraphStyleId(sourceContext));
                if (!PrepareSelectedParagraph(sourceContext, original, paragraph, out refusal)) return false;
                for (var runIndex = 0; runIndex < original.Runs.Count; runIndex++)
                {
                    var run = original.Runs[runIndex]; var copied = paragraph.Runs[runIndex]; var mapped = MapStyle(run.StyleId);
                    copied.StyleId = mapped;
                    var expected = ThemeFontTokenResolver.ApplyForRendering(RunStyleCascade.Resolve(sourceContext, original, run), sourceContext);
                    var actual = ThemeFontTokenResolver.ApplyForRendering(RunStyleCascade.Resolve(PlanningContext, paragraph, copied), PlanningContext);
                    if (!EffectsContextIsRepresentable(sourceContext, expected, out refusal)) return false;
                    if (!QuickPartRunFormattingBridge.AreEquivalent(expected, actual)
                        || run.Formatting.ThemeColor is not null || run.Formatting.ThemeFonts is not null)
                    {
                        if (!TryProjectRun(sourceContext, original, run, paragraph, mapped, out var formatting, out refusal)) return false;
                        copied.Formatting = formatting;
                    }
                }
                // Equal pPr does not establish the imported ordinary-cell application profile.
                // Keep authored metrics admissible; an omitted profile needs an exact context.
                if (MayUseOmittedCellLineProfile(sourceContext, source, cell, original)
                    != MayUseOmittedCellLineProfile(PlanningContext, output, destinationCell, paragraph))
                { refusal = "The omitted table-cell line profile requires a source-preserving application context."; return false; }
            }
        }
        table = output; return true;

        static bool MayUseOmittedCellLineProfile(TextDocument context, Table table, TableCell cell, Paragraph paragraph)
        {
            var format = ParagraphStyleCascade.Resolve(context, paragraph);
            return context.Preserved.DocumentDefaults is not null && context.UseWordApplicationDefaultLineSpacing
                && table.CellSpacingPt is not > 0 && cell.TextDirection == CellTextDirection.Horizontal
                && cell.WrapText && !cell.FitText && cell.Paragraphs.Count == 1 && paragraph.MarkFormatting is null
                && !format.Rtl && format.ListKind == ListKind.None && format.LineRule == LineSpacingRule.Multiple
                && !format.LineSpacingIsSet && Math.Abs(format.LineSpacing - ParagraphFormatting.Default.LineSpacing) <= 0.0001
                && paragraph.Runs.Any(run => !string.IsNullOrWhiteSpace(run.Text))
                && paragraph.Runs.All(run => !StoryParagraphRunEditPlanner.IsAtomic(run));
        }
    }

    private bool EffectsContextIsRepresentable(TextDocument source, RunFormatting effective, out string? refusal)
    {
        refusal = null; var effects = effective.TextEffects;
        if (effects is null) return true;
        foreach (var xml in new[] { effects.Glow, effects.Shadow, effects.Reflection, effects.Outline,
                     effects.Fill, effects.Scene3D, effects.Props3D, effects.ContextualAlternates }.OfType<string>())
        {
            using var reader = System.Xml.XmlReader.Create(new System.IO.StringReader(xml),
                new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
            var element = System.Xml.Linq.XElement.Load(reader);
            foreach (var color in element.DescendantsAndSelf().Where(item => item.Name.LocalName == "schemeClr"))
            {
                var token = color.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "val")?.Value;
                if (token is not ("bg1" or "lt1" or "tx1" or "dk1" or "bg2" or "lt2" or "tx2" or "dk2"
                    or "accent1" or "accent2" or "accent3" or "accent4" or "accent5" or "accent6" or "hlink" or "folHlink")
                    || TextEffectColor.FromScheme(token).Resolve(source.Theme.ColorScheme)
                        != TextEffectColor.FromScheme(token).Resolve(PlanningContext.Theme.ColorScheme))
                { refusal = "The Quick Part text effect requires a theme-dependent resource projection."; return false; }
            }
        }
        return true;
    }
    internal bool PrepareSelectedParagraph(TextDocument sourceContext, Paragraph source, Paragraph output,
        out string? refusal)
    {
        refusal = null;
        var expected = ParagraphStyleCascade.Resolve(sourceContext, source);
        if (!SameParagraph(expected, ParagraphStyleCascade.Resolve(PlanningContext, output)))
        {
            // Existing authored-presence flags can express default-valued pPr resets. The source
            // snapshot stays raw; these explicit values belong only to the insertion proposal.
            output.Formatting = expected with
            {
                TabStops = expected.TabStops.ToArray(), AlignmentIsSet = true, RtlIsSet = true,
                SpaceBeforeIsSet = true, SpaceAfterIsSet = true, LineSpacingIsSet = true,
                IndentLeftIsSet = true, IndentRightIsSet = true, FirstLineIndentIsSet = true,
                PageBreakBeforeIsSet = true, KeepWithNextIsSet = true, KeepLinesTogetherIsSet = true,
                WidowControlIsSet = true, SuppressAutoHyphensIsSet = true, SuppressLineNumbersIsSet = true,
                ContextualSpacing = expected.ContextualSpacing ?? false
            };
            if (!SameParagraph(expected, ParagraphStyleCascade.Resolve(PlanningContext, output)))
            { refusal = "The selected mark requires a paragraph-property reset that the model cannot express."; return false; }
        }
        var sourceBase = Effective(sourceContext, source, RunFormatting.Default);
        if (!EffectsContextIsRepresentable(sourceContext, sourceBase, out refusal)
            || !EffectsContextIsRepresentable(sourceContext, Effective(sourceContext, source, source.MarkFormatting ?? RunFormatting.Default), out refusal)) return false;
        if (!QuickPartRunFormattingBridge.AreEquivalent(sourceBase, Effective(PlanningContext, output, RunFormatting.Default)))
        {
            if (!QuickPartRunFormattingBridge.TryProject(sourceContext, source, new Run(string.Empty),
                    PlanningContext, output, null, out var basis, out refusal)) return false;
            var ordinal = 1; var id = "QuickPartParagraph" + ordinal;
            while (!Planning.ReservedIds.Add(id)) id = "QuickPartParagraph" + ++ordinal;
            var name = "Quick Part Paragraph " + ordinal;
            while (PlanningContext.Styles.Values.Any(existingStyle => string.Equals(existingStyle.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = "Quick Part Paragraph " + ++ordinal;
            var style = new DocumentStyle { Id = id, Name = name, Type = StyleType.Paragraph,
                BasedOnStyleId = output.StyleId, Run = basis };
            PlanningContext.Styles.Add(id, style); _styles = [.. _styles, new(id, style)];
            _styleValues = [.. _styleValues, NamedStyleCatalogDeltaCommand.CopyDefinition(style)];
            _styleSources = [.. _styleSources, new(style.Paragraph)]; output.StyleId = id;
            if (!QuickPartRunFormattingBridge.AreEquivalent(sourceBase, Effective(PlanningContext, output, RunFormatting.Default)))
            { refusal = "The selected null-mark context has no exact paragraph-style bridge."; return false; }
        }
        var mark = source.MarkFormatting ?? RunFormatting.Default;
        if (!QuickPartRunFormattingBridge.AreEquivalent(Effective(sourceContext, source, mark),
                Effective(PlanningContext, output, output.MarkFormatting ?? RunFormatting.Default)))
        {
            if (source.MarkFormatting is null || !QuickPartRunFormattingBridge.TryProject(sourceContext, source,
                    new Run(string.Empty, source.MarkFormatting), PlanningContext, output, null, out var projected, out refusal))
            { refusal ??= "The selected mark has no exact context-preserving representation."; return false; }
            output.MarkFormatting = projected;
        }
        if (!SameParagraph(expected, ParagraphStyleCascade.Resolve(PlanningContext, output)))
        { refusal = "The selected mark paragraph context changed while planning its style basis."; return false; }
        return true;
    }
    private static RunFormatting Effective(TextDocument document, Paragraph paragraph, RunFormatting formatting) =>
        ThemeFontTokenResolver.ApplyForRendering(RunStyleCascade.Resolve(document, paragraph, formatting), document);
    private static bool SameParagraph(ParagraphFormatting a, ParagraphFormatting b)
    {
        static ParagraphFormatting Semantic(ParagraphFormatting value) => value with
        {
            AlignmentIsSet = false, RtlIsSet = false, SpaceBeforeIsSet = false, SpaceAfterIsSet = false,
            LineSpacingIsSet = false, IndentLeftIsSet = false, IndentRightIsSet = false, FirstLineIndentIsSet = false,
            PageBreakBeforeIsSet = false, KeepWithNextIsSet = false, KeepLinesTogetherIsSet = false,
            WidowControlIsSet = false, SuppressAutoHyphensIsSet = false, SuppressLineNumbersIsSet = false,
            ContextualSpacing = value.ContextualSpacing ?? false, LogicalIndents = null,
            InheritedParagraphSpacing = default, InheritedLineSpacing = default
        };
        return (Semantic(a) with { TabStops = b.TabStops }) == Semantic(b) && a.TabStops.SequenceEqual(b.TabStops);
    }
    internal bool RetainedValuesAreCurrent => _styles.Select((pair, index) =>
        NamedStyleCatalogDeltaCommand.SameDefinition(pair.Value, _styleValues[index])
        && new QuickPartBodyInsertTarget.SourceFormattingToken(pair.Value.Paragraph) == _styleSources[index]).All(same => same)
        && _fonts.Select((font, index) => Faces(font).Select((face, axis) => SameBytes(face, _fontValues[index][axis])).All(same => same)).All(same => same);
    internal long EstimatedBytes => _styles.LongLength * 768 + 2L * _fontValues.Sum(faces => faces.Sum(face => face?.LongLength ?? 0));
    internal void EnsureCapacity(TextDocument document)
    { document.Styles.EnsureCapacity(document.Styles.Count + _styles.Length); document.EmbeddedFonts.EnsureCapacity(document.EmbeddedFonts.Count + _fonts.Length); }
    internal void Apply(TextDocument document)
    {
        if (_insertedStyles != 0 || _insertedFonts != 0 || !RetainedValuesAreCurrent) throw DocumentOwnershipView.Stale();
        foreach (var pair in _styles) { document.Styles.Add(pair.Key, pair.Value); _insertedStyles++; }
        foreach (var font in _fonts) { document.EmbeddedFonts.Add(font); _insertedFonts++; }
    }
    internal void ValidateRevert(TextDocument document)
    {
        for (var index = 0; index < _insertedStyles; index++)
            if (!document.Styles.TryGetValue(_styles[index].Key, out var current)
                || !ReferenceEquals(current, _styles[index].Value)) throw DocumentOwnershipView.Stale();
        for (var index = 0; index < _insertedFonts; index++)
            if (document.EmbeddedFonts.Count(item => ReferenceEquals(item, _fonts[index])) != 1) throw DocumentOwnershipView.Stale();
    }
    internal void Revert(TextDocument document) { ValidateRevert(document); RevertValidated(document); }
    internal void RevertValidated(TextDocument document)
    {
        for (var index = _insertedFonts - 1; index >= 0; index--) document.EmbeddedFonts.Remove(_fonts[index]);
        for (var index = _insertedStyles - 1; index >= 0; index--) document.Styles.Remove(_styles[index].Key);
        _insertedStyles = _insertedFonts = 0;
    }
    private static bool SameCapturedStyle(DocumentStyle a, DocumentStyle b) =>
        NamedStyleCatalogDeltaCommand.SameDefinition(a, b)
        && new QuickPartBodyInsertTarget.SourceFormattingToken(a.Paragraph)
            == new QuickPartBodyInsertTarget.SourceFormattingToken(b.Paragraph);
    private static byte[]?[] Faces(EmbeddedFont font) => [font.Regular, font.Bold, font.Italic, font.BoldItalic];
    private static bool SameBytes(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
    private static bool SameFont(EmbeddedFont a, EmbeddedFont b) => Faces(a).Zip(Faces(b)).All(pair => SameBytes(pair.First, pair.Second));
}

// Resource-user currency retains owner links/IDs/font families, not other-story text.
// This read never calls EnsureValidStructure, materializes a draft or repairs another story.
internal readonly struct QuickPartResourceUsers : IEquatable<QuickPartResourceUsers>
{
    private readonly object?[] _values;
    internal readonly string[] StyleIds, FontFamilies;
    internal QuickPartResourceUsers(TextDocument document)
    {
        var values = new List<object?>(); var styles = new HashSet<string>(StringComparer.Ordinal);
        var fonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var expanded = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Style(string? id) { values.Add(id); if (id is not null) styles.Add(id); }
        void Font(RunFormatting format)
        {
            foreach (var family in new[] { format.FontFamily, format.EastAsiaFontFamily, format.ComplexScriptFontFamily, format.SymbolFont })
            { values.Add(family); if (family is not null) fonts.Add(family); }
            values.Add(format.ThemeFonts);
        }
        void Node(object? owner, Action read)
        {
            values.Add(owner); if (owner is null) return;
            if (active.Count > 64 || !active.Add(owner)) throw new InvalidOperationException("The Quick Part resource-user graph is cyclic or too deep.");
            try { if (expanded.Add(owner)) read(); } finally { active.Remove(owner); }
        }
        void ShapeNode(Shape shape) => Node(shape, () => { values.Add(shape.TextParagraphs.Count); foreach (var p in shape.TextParagraphs) ParagraphNode(p); });
        void GroupNode(DrawingGroup group) => Node(group, () =>
        {
            values.Add(group.Children.Count);
            foreach (var child in group.Children)
            {
                values.Add(child);
                if (child is Shape shape) ShapeNode(shape);
                else if (child is DrawingGroup nested) GroupNode(nested);
                else if (child is WordArt word) { values.Add(word.FontFamily); if (word.FontFamily is { } family) fonts.Add(family); }
            }
        });
        void ParagraphNode(Paragraph paragraph) => Node(paragraph, () =>
        {
            Style(paragraph.StyleId); Style(paragraph.ParagraphFormatRevision?.PreviousStyle?.StyleId);
            values.Add(paragraph.Runs.Count);
            if (paragraph.MarkFormatting is { } mark) Font(mark);
            Font(ThemeFontTokenResolver.ApplyForRendering(RunStyleCascade.Resolve(document, paragraph, paragraph.MarkFormatting ?? RunFormatting.Default), document));
            foreach (var run in paragraph.Runs)
            {
                values.Add(run); Style(run.StyleId); Style(run.FormatRevision?.PreviousStyleId); Font(run.Formatting);
                Font(ThemeFontTokenResolver.ApplyForRendering(RunStyleCascade.Resolve(document, paragraph, run), document));
                if (run.FormatRevision is { } revision) Font(revision.PreviousFormatting);
                if (run.Shape is { } shape) ShapeNode(shape);
                if (run.DrawingGroup is { } group) GroupNode(group);
                if (run.WordArt is { } word) { values.Add(word.FontFamily); if (word.FontFamily is { } family) fonts.Add(family); }
            }
            if (paragraph.SectionBreak is { } section) { values.Add(section); HeaderStore(section.HeadersFooters); }
        });
        void TableNode(Table table) => Node(table, () =>
        {
            Style(table.TableStyleId); values.Add(table.Rows.Count);
            foreach (var row in table.Rows)
            {
                values.Add(row); values.Add(row.Cells.Count);
                foreach (var cell in row.Cells)
                {
                    values.Add(cell); values.Add(cell.Paragraphs.Count);
                    foreach (var paragraph in cell.Paragraphs) ParagraphNode(paragraph);
                    values.Add(cell.NestedTables.Count); foreach (var nested in cell.NestedTables) TableNode(nested);
                }
            }
        });
        void BlockNode(Block block) { values.Add(block); if (block is Paragraph p) ParagraphNode(p); else if (block is Table t) TableNode(t); }
        void HeaderNode(HeaderFooter? story) => Node(story, () =>
        {
            values.Add(story!.HasOrderedBlocks); values.Add(story.Paragraphs.Count);
            foreach (var p in story.Paragraphs) ParagraphNode(p);
            if (story.OrderedBlocks is { } blocks) { values.Add(blocks.Count); foreach (var block in blocks) BlockNode(block); }
            else if (story.Table is { } table) TableNode(table);
        });
        void HeaderStore(SectionHeadersFooters store) => Node(store, () =>
        { HeaderNode(store.Header); HeaderNode(store.Footer); HeaderNode(store.FirstHeader); HeaderNode(store.FirstFooter); HeaderNode(store.EvenHeader); HeaderNode(store.EvenFooter); });
        void CommentNode(Comment comment) => Node(comment, () =>
        {
            values.Add(comment.Content.Count); foreach (var paragraph in comment.Content) ParagraphNode(paragraph);
            values.Add(comment.Replies.Count); foreach (var reply in comment.Replies) CommentNode(reply);
        });
        values.Add(document.Blocks.Count); foreach (var block in document.Blocks) BlockNode(block);
        HeaderStore(document.FinalSectionHeadersFooters);
        values.Add(document.Footnotes.Count);
        foreach (var pair in document.Footnotes.OrderBy(pair => pair.Key))
        {
            values.Add(pair.Key); values.Add(pair.Value); values.Add(pair.Value.Content.Count);
            foreach (var p in pair.Value.Content) ParagraphNode(p);
            if (pair.Value.OrderedBlocks is { } blocks) { values.Add(blocks.Count); foreach (var b in blocks) BlockNode(b); }
        }
        values.Add(document.Endnotes.Count);
        foreach (var pair in document.Endnotes.OrderBy(pair => pair.Key))
        {
            values.Add(pair.Key); values.Add(pair.Value); values.Add(pair.Value.Content.Count);
            foreach (var p in pair.Value.Content) ParagraphNode(p);
            if (pair.Value.OrderedBlocks is { } blocks) { values.Add(blocks.Count); foreach (var b in blocks) BlockNode(b); }
        }
        values.Add(document.Comments.Count);
        foreach (var pair in document.Comments.OrderBy(pair => pair.Key)) { values.Add(pair.Key); CommentNode(pair.Value); }
        Font(document.DefaultRun);
        foreach (var pair in document.Styles.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            Style(pair.Key); Font(pair.Value.Run);
            if (pair.Value.PreservedTableStyleXml is not { } raw) continue;
            try
            {
                using var input = new StringReader(raw);
                using var reader = System.Xml.XmlReader.Create(input, new System.Xml.XmlReaderSettings
                    { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
                foreach (var attribute in System.Xml.Linq.XElement.Load(reader).DescendantsAndSelf()
                    .Where(e => e.Name.LocalName == "rFonts").Attributes()
                    .Where(a => a.Name.LocalName is "ascii" or "hAnsi" or "eastAsia" or "cs"))
                { values.Add(attribute.Value); fonts.Add(attribute.Value); }
            }
            catch (System.Xml.XmlException error)
            { throw new InvalidOperationException("A table-style font user cannot be read safely.", error); }
        }
        _values = values.ToArray(); StyleIds = styles.ToArray(); FontFamilies = fonts.ToArray();
    }
    internal long EstimatedBytes => 64L + _values.LongLength * 24L + StyleIds.Sum(id => 2L * id.Length) + FontFamilies.Sum(family => 2L * family.Length);
    public bool Equals(QuickPartResourceUsers other) => _values.Length == other._values.Length
        && _values.Zip(other._values).All(pair => ReferenceEquals(pair.First, pair.Second)
            || pair.First is string a && pair.Second is string b && a == b
            || pair.First is not null && pair.Second is not null && pair.First.GetType().IsValueType
                && pair.First.GetType() == pair.Second.GetType() && pair.First.Equals(pair.Second)
            || pair.First is RunThemeFontTokens left && pair.Second is RunThemeFontTokens right && left == right);
    public override bool Equals(object? other) => other is QuickPartResourceUsers token && Equals(token);
    public override int GetHashCode() => 0;
}
