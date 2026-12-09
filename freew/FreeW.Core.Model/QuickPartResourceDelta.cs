namespace FreeW.Core.Model;

// A concrete, detached import proposal. Only the BODY command may publish these owners.
internal sealed class QuickPartResourceDelta
{
    private readonly KeyValuePair<string, DocumentStyle>[] _styles;
    private readonly DocumentStyle[] _styleValues;
    private readonly EmbeddedFont[] _fonts;
    private readonly byte[]?[][] _fontValues;
    private int _insertedStyles, _insertedFonts;
    internal TextDocument PlanningContext { get; }
    private readonly IReadOnlyDictionary<string, string> _styleMap;
    private QuickPartResourceDelta(TextDocument planning, Dictionary<string, string> map,
        List<KeyValuePair<string, DocumentStyle>> styles, List<EmbeddedFont> fonts)
    {
        PlanningContext = planning; _styleMap = map; _styles = styles.ToArray(); _fonts = fonts.ToArray();
        _styleValues = _styles.Select(pair => NamedStyleCatalogDeltaCommand.CopyDefinition(pair.Value)).ToArray();
        _fontValues = _fonts.Select(font => Faces(font).Select(face => face?.ToArray()).ToArray()).ToArray();
    }
    internal string? MapStyle(string? id) => id is null ? null : _styleMap.TryGetValue(id, out var mapped)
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
        var styles = new List<KeyValuePair<string, DocumentStyle>>();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var ids = destination.Styles.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = destination.Styles.Values.Select(style => style.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in source.Styles)
        {
            if (pair.Key != pair.Value.Id || pair.Value.Type is not (StyleType.Character or StyleType.Paragraph)
                || pair.Value.PreservedNumbering is not null || pair.Value.PreservedTableStyleXml is not null)
            { refusal = "The Quick Part needs a style resource kind outside this paragraph import."; return false; }
            if (destination.Styles.TryGetValue(pair.Key, out var existing)
                && NamedStyleCatalogDeltaCommand.SameDefinition(existing, pair.Value))
            { map.Add(pair.Key, pair.Key); continue; }
            var id = pair.Key; var ordinal = 1;
            while (!ids.Add(id)) id = pair.Key + "_QuickPart" + ordinal++;
            map.Add(pair.Key, id);
        }
        string? Remap(string? id) => id is null ? null : map.TryGetValue(id, out var mapped) ? mapped : null;
        foreach (var pair in source.Styles)
        {
            if (map[pair.Key] == pair.Key && destination.Styles.TryGetValue(pair.Key, out var existing)
                && NamedStyleCatalogDeltaCommand.SameDefinition(existing, pair.Value)) continue;
            var original = pair.Value;
            if (new[] { original.BasedOnStyleId, original.LinkedStyleId, original.NextStyleId }.Any(id => id is not null && !map.ContainsKey(id)))
            { refusal = "The Quick Part style closure is incomplete."; return false; }
            var name = original.Name; var ordinal = 1;
            while (!names.Add(name)) name = original.Name + " (Quick Part " + ordinal++ + ")";
            // Imported defaults must never replace the destination's document-wide defaults.
            var copy = new DocumentStyle(original)
            {
                Id = map[pair.Key], Name = name, IsDefault = false,
                BasedOnStyleId = Remap(original.BasedOnStyleId), LinkedStyleId = Remap(original.LinkedStyleId),
                NextStyleId = Remap(original.NextStyleId),
                Paragraph = original.Paragraph with { TabStops = original.Paragraph.TabStops.ToArray() }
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
            var copy = new EmbeddedFont(font.Family, font.Regular?.ToArray(), font.Bold?.ToArray(), font.Italic?.ToArray(), font.BoldItalic?.ToArray());
            fonts.Add(copy); planning.EmbeddedFonts.Add(copy);
        }
        result = new(planning, map, styles, fonts); return true;
    }
    internal bool RetainedValuesAreCurrent => _styles.Select((pair, index) =>
        NamedStyleCatalogDeltaCommand.SameDefinition(pair.Value, _styleValues[index])).All(same => same)
        && _fonts.Select((font, index) => Faces(font).Select((face, axis) => SameBytes(face, _fontValues[index][axis])).All(same => same)).All(same => same);
    internal long EstimatedBytes => _styles.LongLength * 768 + _fontValues.Sum(faces => faces.Sum(face => face?.LongLength ?? 0));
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
    private static byte[]?[] Faces(EmbeddedFont font) => [font.Regular, font.Bold, font.Italic, font.BoldItalic];
    private static bool SameBytes(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
    private static bool SameFont(EmbeddedFont a, EmbeddedFont b) => Faces(a).Zip(Faces(b)).All(pair => SameBytes(pair.First, pair.Second));
}
