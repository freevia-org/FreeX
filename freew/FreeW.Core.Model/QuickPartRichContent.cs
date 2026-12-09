using System.Xml;
using System.Xml.Linq;
using Free.Shared.Opc;

namespace FreeW.Core.Model;

/// <summary>Immutable paragraph rich content. No source owner, IO codec or destination is retained.</summary>
public sealed partial class QuickPartRichContent
{
    // Keep the existing literal profile/constructors stable; atomic capture explicitly opts into v2.
    public const int CurrentVersion = 1;
    public const int SimpleFieldVersion = 2;
    public const int BlockVersion = 3;
    private readonly QuickPartFragmentData _data;
    private QuickPartRichContent(QuickPartFragmentData data) => _data = Copy(data);

    public static bool TryCreate(QuickPartFragmentData data, out QuickPartRichContent? content,
        out IReadOnlyList<QuickPartRichIssue> issues)
    {
        content = null;
        var invalid = Validate(data);
        issues = Array.AsReadOnly(invalid.ToArray());
        if (invalid.Count != 0) return false;
        content = new(data);
        return true;
    }

    public QuickPartFragmentData ExportData() => Copy(_data);

    public QuickPartMaterializedFragment Materialize()
    {
        var data = ExportData(); var context = data.Context; var theme = context.Theme;
        var document = new TextDocument
        {
            DefaultRun = context.DefaultRun, DefaultParagraph = context.DefaultParagraph,
            UseWordApplicationDefaultRunFormatting = context.UseWordApplicationDefaultRunFormatting,
            UseWordApplicationDefaultLineSpacing = context.UseWordApplicationDefaultLineSpacing,
            CompatibilityMode = context.CompatibilityMode, ThemeScriptFonts = context.ThemeScriptFonts,
            Theme = new DocumentTheme(theme.Name, theme.HeadingFont, theme.BodyFont,
                theme.ColorScheme.Accent1, theme.ColorScheme.Accent2, theme.ColorScheme.Accent3, theme.EffectSetName)
            { ColorScheme = theme.ColorScheme, NativeThemeXml = theme.NativeThemeXml,
                NativeThemePartName = theme.NativeThemePartName,
                NativeResources = theme.NativeResources.Select(part => new NativeThemeResource(part)).ToArray() }
        };
        document.Styles.Clear();
        foreach (var style in context.Styles) document.Styles.Add(style.Id, style);
        document.EmbeddedFonts.AddRange(context.EmbeddedFonts);
        document.CompatibilityFlags.AddRange(context.CompatibilityFlags);
        foreach (var pair in context.ContentTypeDefaults) document.Preserved.ContentTypeDefaults.Add(pair.Key, pair.Value);
        if (context.DocumentDefaults is { } defaults)
            document.Preserved.DocumentDefaults = new(ParseXml(defaults.OriginalXml),
                ParseXml(defaults.RunProjectionXml), ParseXml(defaults.ParagraphProjectionXml));
        var values = data.Version == BlockVersion ? data.Blocks!
            : data.Paragraphs.Select(p => new QuickPartBlockData(QuickPartBlockKind.Paragraph, p, null)).ToArray();
        foreach (var value in values)
            document.Blocks.Add(value.Kind == QuickPartBlockKind.Paragraph
                ? MaterializeParagraph(value.Paragraph!) : MaterializeTable(value.Table!));
        return new(document, Array.AsReadOnly(values.Select(p => p.Paragraph?.SelectedMark).ToArray()));
    }

    internal static Paragraph MaterializeParagraph(QuickPartParagraphData value)
    {
        var paragraph = new Paragraph { Formatting = value.Formatting, StyleId = value.StyleId,
            MarkFormatting = value.SelectedMark?.Formatting };
        foreach (var run in value.Runs) paragraph.Runs.Add(new(run.Text, run.Formatting)
        { StyleId = run.StyleId, FieldKind = run.SimpleField?.Kind ?? RunFieldKind.None,
            FieldLocked = run.SimpleField?.Locked ?? false, FieldCodeVisible = run.SimpleField?.CodeVisible ?? false });
        return paragraph;
    }

    internal static ParagraphFormatting CopyParagraphFormat(ParagraphFormatting value) => value with
    { TabStops = Array.AsReadOnly(value.TabStops.ToArray()) };
    internal static DocumentStyle CopyStyle(DocumentStyle value) => new(value)
    { Paragraph = CopyParagraphFormat(value.Paragraph) };
    private static EmbeddedFont CopyFont(EmbeddedFont font) => font with
    { Regular = font.Regular?.ToArray(), Bold = font.Bold?.ToArray(), Italic = font.Italic?.ToArray(),
        BoldItalic = font.BoldItalic?.ToArray() };
    private static QuickPartFragmentData Copy(QuickPartFragmentData data) => data with
    {
        Paragraphs = Array.AsReadOnly(data.Paragraphs.Select(CopyParagraph).ToArray()),
        Blocks = data.Blocks is null ? null : Array.AsReadOnly(data.Blocks.Select(CopyBlock).ToArray()),
        Context = data.Context with
        {
            DefaultParagraph = CopyParagraphFormat(data.Context.DefaultParagraph),
            Styles = Array.AsReadOnly(data.Context.Styles.Select(CopyStyle).ToArray()),
            EmbeddedFonts = Array.AsReadOnly(data.Context.EmbeddedFonts.Select(CopyFont).ToArray()),
            CompatibilityFlags = Array.AsReadOnly(data.Context.CompatibilityFlags.ToArray()),
            ContentTypeDefaults = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(data.Context.ContentTypeDefaults, StringComparer.OrdinalIgnoreCase)),
            Theme = data.Context.Theme with
            { NativeResources = Array.AsReadOnly(data.Context.Theme.NativeResources.Select(p => p with { Bytes = p.Bytes.ToArray() }).ToArray()) }
        }
    };

    private static List<QuickPartRichIssue> Validate(QuickPartFragmentData? data)
    {
        var issues = new List<QuickPartRichIssue>();
        void Invalid(string code) => issues.Add(new(QuickPartRichIssueKind.InvalidData, code));
        if (data is null || data.Version is not (CurrentVersion or SimpleFieldVersion or BlockVersion) || data.Paragraphs is null || data.Context is null)
        { Invalid("FragmentVersionOrShape"); return issues; }
        if (data.Version == BlockVersion ? data.Paragraphs.Count != 0 || data.Blocks is null || data.Blocks.Count == 0
            : data.Blocks is not null)
        { Invalid("FragmentBlockProfile"); return issues; }
        if (data.Version == BlockVersion) ValidateBlocks(data.Blocks!, issues);
        if (issues.Count != 0) return issues;
        IReadOnlyList<QuickPartParagraphData> paragraphs = data.Version == BlockVersion ? BlockParagraphs(data.Blocks!).ToArray() : data.Paragraphs;
        var c = data.Context;
        if (paragraphs.Count == 0 || !Valid(c.DefaultRun) || !Valid(c.DefaultParagraph)
            || c.Styles is null || c.Theme is null || c.EmbeddedFonts is null || c.CompatibilityFlags is null || c.ContentTypeDefaults is null)
        { Invalid("FragmentContext"); return issues; }
        var t = c.Theme;
        if (t.Name is null || t.HeadingFont is null || t.BodyFont is null || t.EffectSetName is null
            || t.ColorScheme is null || t.NativeResources is null || c.CompatibilityFlags.Any(f => f is null))
        { Invalid("ThemeOrCompatibility"); return issues; }
        if (c.ContentTypeDefaults.Any(p => string.IsNullOrWhiteSpace(p.Key) || string.IsNullOrWhiteSpace(p.Value))
            || c.ContentTypeDefaults.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != c.ContentTypeDefaults.Count)
            Invalid("ContentTypeDefaults");
        ValidateEffects(c.DefaultRun, issues);
        var styles = new Dictionary<string, DocumentStyle>(StringComparer.Ordinal);
        foreach (var style in c.Styles)
        {
            if (style is null || string.IsNullOrWhiteSpace(style.Id) || style.Name is null || !Valid(style.Run)
                || !Valid(style.Paragraph) || !Enum.IsDefined(style.Type) || !styles.TryAdd(style.Id, style))
            { Invalid("StyleDefinition"); continue; }
            if (style.PreservedNumbering is not null || style.PreservedTableStyleXml is not null && data.Version != BlockVersion)
                issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "StyleNumberingOrTableResource"));
            if (data.Version == BlockVersion && style.PreservedTableStyleXml is not null)
                ValidateTableStyle(style, issues);
            ValidateEffects(style.Run, issues);
        }
        void Style(string? id)
        {
            if (id is not null && (string.IsNullOrWhiteSpace(id) || !styles.ContainsKey(id)))
                issues.Add(new(QuickPartRichIssueKind.MissingResource, "StyleReference"));
        }
        foreach (var style in styles.Values) { Style(style.BasedOnStyleId); Style(style.LinkedStyleId); Style(style.NextStyleId); }
        if (data.Version == BlockVersion)
        foreach (var style in styles.Values.Where(style => style.PreservedTableStyleXml is not null))
        {
            try
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                foreach (var reference in ParseXml(style.PreservedTableStyleXml)!.Descendants().Where(e => e.Name == w + "pStyle" || e.Name == w + "rStyle"))
                { var id = (string?)reference.Attribute(w + "val"); if (string.IsNullOrWhiteSpace(id)) Invalid("TableStyleReference"); else Style(id); }
            }
            catch (XmlException) { Invalid("TableStyleXml"); }
        }
        foreach (var style in styles.Values)
        {
            var chain = new HashSet<string>(StringComparer.Ordinal); DocumentStyle? current = style;
            while (current is not null)
            {
                if (!chain.Add(current.Id)) { Invalid("StyleInheritanceCycle"); break; }
                current = current.BasedOnStyleId is { } parent && styles.TryGetValue(parent, out var next) ? next : null;
            }
        }
        foreach (var paragraph in paragraphs)
        {
            if (paragraph is null || paragraph.Runs is null || !Valid(paragraph.Formatting))
            { Invalid("ParagraphData"); continue; }
            Style(paragraph.StyleId);
            if (paragraph.SelectedMark?.Formatting is { } mark)
            { if (!Valid(mark)) Invalid("MarkFormatting"); else ValidateEffects(mark, issues); }
            foreach (var run in paragraph.Runs)
            {
                if (run is null || run.Text is null || !Valid(run.Formatting) || !ValidText(run.Text))
                { Invalid("RunData"); continue; }
                Style(run.StyleId);
                ValidateEffects(run.Formatting, issues);
                if (run.SimpleField is { } field && (data.Version is not (SimpleFieldVersion or BlockVersion)
                    || field.Kind == RunFieldKind.None || !Enum.IsDefined(field.Kind))) Invalid("SimpleFieldData");
            }
        }
        if (data.Version == BlockVersion)
        {
            foreach (var block in data.Blocks!) if (block.Table?.TableStyleId is { } id)
            { Style(id); if (styles.TryGetValue(id, out var tableStyle) && tableStyle.Type != StyleType.Table) Invalid("TableStyleKind"); }
        }
        if (data.Version != BlockVersion && data.Paragraphs.Take(data.Paragraphs.Count - 1).Any(p => p?.SelectedMark is null))
            Invalid("UnownedInternalParagraphBreak");
        if (data.Version != BlockVersion && data.Paragraphs.All(p => p is not null && p.SelectedMark is null
            && p.Runs is not null && p.Runs.All(r => r?.Text is { Length: 0 } && r.SimpleField is null)))
            Invalid("EmptyFragment");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var font in c.EmbeddedFonts)
            if (font is null || string.IsNullOrWhiteSpace(font.Family) || !font.HasAnyStyle || !names.Add(font.Family))
                Invalid("EmbeddedFont");
        if (c.DefaultParagraph.ListKind == ListKind.MultiLevel
            || paragraphs.Any(p => p?.Formatting?.ListKind == ListKind.MultiLevel)
            || styles.Values.Any(s => s.Paragraph.ListKind == ListKind.MultiLevel))
            issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "MultiLevelListDefinition"));
        names.Clear();
        foreach (var part in t.NativeResources)
            if (part is null || part.Bytes is null || !ValidPartName(part.PartName) || !names.Add(part.PartName))
                Invalid("ThemeResource");
        if (t.NativeThemePartName is not null && !ValidPartName(t.NativeThemePartName)) Invalid("ThemePartName");
        try
        {
            var themeXml = ParseXml(t.NativeThemeXml); ParseXml(t.ColorScheme.SourceXml);
            if (t.NativeResources.All(p => p is not null && p.Bytes is not null && ValidPartName(p.PartName))
                && t.NativeResources.Select(p => p.PartName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == t.NativeResources.Count)
                ValidateThemeGraph(t, themeXml, issues);
            if (c.DocumentDefaults is { } defaults)
            { ParseXml(defaults.OriginalXml); ParseXml(defaults.RunProjectionXml); ParseXml(defaults.ParagraphProjectionXml); }
        }
        catch (XmlException) { Invalid("SourceXml"); }
        return issues;
    }
    private static void ValidateThemeGraph(QuickPartThemeData theme, XElement? xml, List<QuickPartRichIssue> issues)
    {
        var resources = theme.NativeResources.ToDictionary(p => p.PartName, StringComparer.OrdinalIgnoreCase);
        var root = theme.NativeThemePartName ?? "/word/theme/theme1.xml";
        var rootRels = OpcPathHelper.GetRelationshipPartName(root);
        var references = xml?.DescendantsAndSelf().Attributes().Where(a => (a.Name.NamespaceName is
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships" or "http://purl.oclc.org/ooxml/officeDocument/relationships")
            && (a.Name.LocalName is "id" or "embed" or "link")).Select(a => a.Value).ToArray() ?? [];
        if (resources.Count == 0 && references.Length == 0) return;
        if (!resources.ContainsKey(rootRels))
        { issues.Add(new(QuickPartRichIssueKind.MissingResource, "ThemeRelationships")); return; }
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [rootRels] = root };
        foreach (var part in resources.Keys)
            if (resources.ContainsKey(OpcPathHelper.GetRelationshipPartName(part)))
                owners[OpcPathHelper.GetRelationshipPartName(part)] = part;
        foreach (var pair in owners)
        {
            using var input = new MemoryStream(resources[pair.Key].Bytes, writable: false);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var relationships = XElement.Load(reader);
            var entries = relationships.Elements().ToArray();
            if (relationships.Name != OpcRelationships.Namespace + "Relationships"
                || entries.Any(e => !OpcRelationships.IsStructurallyValidRelationship(e))
                || entries.Select(e => (string?)e.Attribute("Id")).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            { issues.Add(new(QuickPartRichIssueKind.InvalidData, "ThemeRelationshipData")); continue; }
            if (pair.Key == rootRels && references.Any(id => !entries.Any(e => (string?)e.Attribute("Id") == id)))
                issues.Add(new(QuickPartRichIssueKind.MissingResource, "ThemeRelationshipReference"));
            foreach (var entry in entries)
            {
                if ((string?)entry.Attribute("TargetMode") == "External")
                { issues.Add(new(QuickPartRichIssueKind.UnsupportedStructure, "ExternalThemeResource")); continue; }
                var target = OpcPathHelper.ResolveAbsolutePartName(OpcPathHelper.GetPartDirectoryName(pair.Value), (string)entry.Attribute("Target")!);
                if (target is null || !resources.ContainsKey(target) && !(target == root && xml is not null))
                    issues.Add(new(QuickPartRichIssueKind.MissingResource, "ThemeRelationshipTarget"));
            }
        }
    }
    private static void ValidateEffects(RunFormatting formatting, List<QuickPartRichIssue> issues)
    {
        if (formatting.TextEffects is not { } effects) return;
        foreach (var source in new[] { effects.Glow, effects.Shadow, effects.Reflection, effects.Outline,
            effects.Fill, effects.Scene3D, effects.Props3D, effects.ContextualAlternates })
        {
            try
            {
                var xml = ParseXml(source);
                if (xml?.DescendantsAndSelf().Attributes().Any(attribute =>
                    (attribute.Name.NamespaceName is "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                        or "http://purl.oclc.org/ooxml/officeDocument/relationships")
                    && (attribute.Name.LocalName is "id" or "embed" or "link")) == true)
                    issues.Add(new(QuickPartRichIssueKind.MissingResource, "TextEffectRelationship"));
            }
            catch (XmlException) { issues.Add(new(QuickPartRichIssueKind.InvalidData, "TextEffectXml")); }
        }
    }
    private static bool Valid(RunFormatting? value) => value is not null
        && (value.FontSizePt is null || double.IsFinite(value.FontSizePt.Value) && value.FontSizePt > 0)
        && (value.ComplexScriptFontSizePt is null || double.IsFinite(value.ComplexScriptFontSizePt.Value) && value.ComplexScriptFontSizePt > 0)
        && (value.KerningMinSizePt is null || double.IsFinite(value.KerningMinSizePt.Value))
        && double.IsFinite(value.CharacterSpacingPt) && double.IsFinite(value.PositionPt)
        && Enum.IsDefined(value.VerticalAlign) && Enum.IsDefined(value.Ligatures)
        && Enum.IsDefined(value.NumberForm) && Enum.IsDefined(value.NumberSpacing);
    private static bool Valid(ParagraphFormatting? value)
    {
        if (value is null || value.TabStops is null) return false;
        try
        {
            _ = InheritedLineSpacingSource.RestoreState(value.InheritedLineSpacing.ExportState());
            _ = InheritedParagraphSpacingSource.RestoreState(value.InheritedParagraphSpacing.ExportState());
        }
        catch (ArgumentException) { return false; }
        return double.IsFinite(value.SpaceBeforePt) && double.IsFinite(value.SpaceAfterPt)
        && double.IsFinite(value.LineSpacing) && double.IsFinite(value.LineHeightPt)
        && double.IsFinite(value.IndentLeftPt) && double.IsFinite(value.IndentRightPt) && double.IsFinite(value.FirstLineIndentPt)
        && Enum.IsDefined(value.Alignment) && Enum.IsDefined(value.LineRule) && Enum.IsDefined(value.ListKind)
        && value.TabStops.All(tab => tab is not null && double.IsFinite(tab.PositionPt)
            && Enum.IsDefined(tab.Alignment) && Enum.IsDefined(tab.Leader));
    }
    private static bool ValidPartName(string? name) => name is not null && name.StartsWith('/')
        && !name.Contains('\\') && name[1..].Split('/').All(p => p.Length != 0 && p is not ("." or ".."));
    internal static bool ValidText(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsSurrogate(value[i]))
            {
                if (!char.IsHighSurrogate(value[i]) || ++i >= value.Length || !char.IsLowSurrogate(value[i])) return false;
            }
            else if (!XmlConvert.IsXmlChar(value[i])) return false;
        }
        return true;
    }
    private static XElement? ParseXml(string? xml)
    {
        if (xml is null) return null;
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XElement.Load(reader, LoadOptions.PreserveWhitespace);
    }
}
