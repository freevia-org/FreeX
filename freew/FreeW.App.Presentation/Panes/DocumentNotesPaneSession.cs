using System.Xml.Linq;
using Free.Shared.Opc;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Panes;

public readonly record struct DocumentNoteKey(bool IsFootnote, int Id);

/// <summary>The notes-pane selector: Word's "All Footnotes" / "All Endnotes" choice plus a combined view.</summary>
public enum DocumentNotesPaneFilter
{
    All,
    Footnotes,
    Endnotes,
}

public sealed record DocumentNoteProjection(
    DocumentNoteKey Key,
    string Label,
    string Preview)
{
    public string DisplayText
    {
        get
        {
            var preview = Preview.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return preview.Length == 0
                ? Label
                : $"{Label}: {(preview.Length > 60 ? preview[..57] + "..." : preview)}";
        }
    }

    public override string ToString() => DisplayText;
}

public sealed record DocumentNotesPaneMutationActions(
    Func<int, bool, IReadOnlyList<Paragraph>, bool> ReplaceContent,
    Func<int, bool, bool> Delete,
    Func<int, bool, IReadOnlyList<Block>, bool>? ReplaceBlocks = null);

public sealed record DocumentNotesPaneViewState(
    IReadOnlyList<DocumentNoteProjection> Items,
    int SelectedIndex,
    TextDocument? EditorDocument,
    DocumentNotesPaneFilter Filter = DocumentNotesPaneFilter.All)
{
    public bool IsLiveEditing { get; init; }
    public bool HasSelection => SelectedIndex >= 0 && SelectedIndex < Items.Count;
    public bool CanApply => HasSelection && !IsLiveEditing;
    public bool CanDelete => HasSelection;
    public DocumentNoteProjection? SelectedNote => HasSelection ? Items[SelectedIndex] : null;
}

public sealed record DocumentNotesPaneOutcome(
    DocumentNotesPaneViewState State,
    bool MutationApplied = false);

/// <summary>
/// Owns footnote/endnote projections, selection transitions, rich editor wrappers, and mutation targeting.
/// Renderers retain the native sub-editor, controls, focus, geometry, and invalidation.
/// </summary>
public sealed class DocumentNotesPaneSession
{
    private readonly Func<TextDocument> _document;
    private readonly DocumentNotesPaneMutationActions _mutations;
    private readonly bool _liveEditing;
    private TextDocument? _sourceDocument;
    private object? _sourceOwner;
    private DocumentNoteKey? _sourceKey;
    private Block[] _sourceRoots = [];
    private string? _sourceFingerprint;
    private string? _draftFingerprint;

    public DocumentNotesPaneSession(
        Func<TextDocument> document,
        DocumentNotesPaneMutationActions mutations,
        bool liveEditing = false)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _mutations = mutations ?? throw new ArgumentNullException(nameof(mutations));
        _liveEditing = liveEditing;
        State = new DocumentNotesPaneViewState([], -1, null) { IsLiveEditing = liveEditing };
    }

    public DocumentNotesPaneViewState State { get; private set; }

    public DocumentNotesPaneOutcome Refresh() => Refresh(State.SelectedNote?.Key);

    /// <summary>
    /// Opens the pane at one note. A selector that currently hides that note kind switches to the
    /// note's own kind, exactly as Word's notes pane follows the activated reference mark.
    /// </summary>
    public DocumentNotesPaneOutcome ShowAndSelect(bool footnote, int id)
    {
        if (!Includes(State.Filter, footnote))
        {
            State = State with
            {
                Filter = footnote ? DocumentNotesPaneFilter.Footnotes : DocumentNotesPaneFilter.Endnotes
            };
        }

        return Refresh(new DocumentNoteKey(footnote, id));
    }

    /// <summary>Switches the Footnotes/Endnotes selector, keeping the selected note when still listed.</summary>
    public DocumentNotesPaneOutcome SetFilter(DocumentNotesPaneFilter filter)
    {
        var selected = State.SelectedNote?.Key;
        State = State with { Filter = filter };
        return Refresh(selected);
    }

    public DocumentNotesPaneOutcome SelectIndex(int index)
    {
        var selectedIndex = index >= 0 && index < State.Items.Count ? index : -1;
        State = BuildState(_document(), State.Items, selectedIndex, State.Filter);
        return new DocumentNotesPaneOutcome(State);
    }

    private static bool Includes(DocumentNotesPaneFilter filter, bool footnote) => filter switch
    {
        DocumentNotesPaneFilter.Footnotes => footnote,
        DocumentNotesPaneFilter.Endnotes => !footnote,
        _ => true,
    };

    /// <summary>Runtime ownership check for the current staged editor, never an id-only retarget.</summary>
    public bool IsCurrentEditor(TextDocument editor) =>
        ReferenceEquals(State.EditorDocument, editor) && IsCurrentSource()
        && (_liveEditing || IsUnchangedDraftSource());

    private bool IsCurrentSource() => _sourceKey is { } key
        && ReferenceEquals(_sourceDocument, _document())
        && _sourceOwner is not null && ReferenceEquals(_sourceOwner, ResolveOwner(_sourceDocument!, key));

    private static object? ResolveOwner(TextDocument document, DocumentNoteKey key) => key.IsFootnote
        ? document.Footnotes.GetValueOrDefault(key.Id) : document.Endnotes.GetValueOrDefault(key.Id);

    public DocumentNotesPaneOutcome Apply(IReadOnlyList<Block> editedBlocks)
    {
        ArgumentNullException.ThrowIfNull(editedBlocks);
        if (_liveEditing || !IsCurrentSource() || !IsUnchangedDraftSource() || State.SelectedNote is not { } selected)
            return new DocumentNotesPaneOutcome(State);

        var owner = NoteStoryOwner.Capture(_sourceDocument!, selected.Key.Id, selected.Key.IsFootnote);
        if (Fingerprint(editedBlocks) == _draftFingerprint) return new DocumentNotesPaneOutcome(State);
        if (_mutations.ReplaceBlocks is null && (owner.IsOrdered || owner.Roots.Any(block => block is not Paragraph)
            || editedBlocks.Any(block => block is not Paragraph))) return new DocumentNotesPaneOutcome(State);
        var payload = NoteStoryPayload.Clone(editedBlocks);
        var applied = _mutations.ReplaceBlocks is { } replace
            ? replace(selected.Key.Id, selected.Key.IsFootnote, payload)
            : _mutations.ReplaceContent(selected.Key.Id, selected.Key.IsFootnote, payload.Cast<Paragraph>().ToArray());
        if (!applied) return new DocumentNotesPaneOutcome(State);

        Refresh(selected.Key);
        return new DocumentNotesPaneOutcome(State, MutationApplied: true);
    }

    public DocumentNotesPaneOutcome DeleteSelected()
    {
        if (!IsCurrentSource() || State.SelectedNote is not { } selected
            || !_mutations.Delete(selected.Key.Id, selected.Key.IsFootnote))
        {
            return new DocumentNotesPaneOutcome(State);
        }

        State = State with { SelectedIndex = -1, EditorDocument = null };
        Refresh(requested: null);
        return new DocumentNotesPaneOutcome(State, MutationApplied: true);
    }

    private DocumentNotesPaneOutcome Refresh(DocumentNoteKey? requested)
    {
        var document = _document();
        var filter = State.Filter;
        var items = document.Footnotes.Values
            .Where(_ => Includes(filter, footnote: true))
            .OrderBy(note => note.Id)
            .Select(note => new DocumentNoteProjection(
                new DocumentNoteKey(IsFootnote: true, note.Id),
                FreeWUiTextCatalog.FootnoteLabel(note.Id),
                note.PlainText))
            .Concat(document.Endnotes.Values
                .Where(_ => Includes(filter, footnote: false))
                .OrderBy(note => note.Id)
                .Select(note => new DocumentNoteProjection(
                    new DocumentNoteKey(IsFootnote: false, note.Id),
                    FreeWUiTextCatalog.EndnoteLabel(note.Id),
                    note.PlainText)))
            .ToArray();
        var selectedIndex = requested is { } key
            ? Array.FindIndex(items, item => item.Key == key)
            : -1;
        if (selectedIndex < 0 && items.Length > 0)
            selectedIndex = 0;
        State = BuildState(document, items, selectedIndex, filter);
        return new DocumentNotesPaneOutcome(State);
    }

    private DocumentNotesPaneViewState BuildState(
        TextDocument document,
        IReadOnlyList<DocumentNoteProjection> items,
        int selectedIndex,
        DocumentNotesPaneFilter filter)
    {
        var sourceKey = selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex].Key : (DocumentNoteKey?)null;
        var sourceOwner = sourceKey is { } key ? ResolveOwner(document, key) : null;
        // A live editor is a projection of this exact note, not a pending replacement. Owner
        // notifications must not replace its document, caret, pending formatting, or command binding.
        var retainEditor = _liveEditing && sourceOwner is not null
            && ReferenceEquals(_sourceDocument, document) && _sourceKey == sourceKey
            && ReferenceEquals(_sourceOwner, sourceOwner);
        var editorDocument = retainEditor ? State.EditorDocument : sourceKey is { } selected
            ? BuildEditorDocument(document, selected)
            : null;
        if (_liveEditing && editorDocument is not null)
        {
            CopyEditorContext(document, editorDocument);
            editorDocument.Protection = document.Protection;
            editorDocument.MarkedAsFinal = document.MarkedAsFinal;
            editorDocument.TrackRevisions = document.TrackRevisions;
            editorDocument.DoNotTrackFormatting = document.DoNotTrackFormatting;
        }
        _sourceDocument = document;
        _sourceKey = sourceKey;
        _sourceOwner = sourceOwner;
        if (!_liveEditing && sourceKey is { } witnessKey)
        {
            var owner = NoteStoryOwner.Capture(document, witnessKey.Id, witnessKey.IsFootnote);
            _sourceRoots = owner.Roots.ToArray(); _sourceFingerprint = Fingerprint(_sourceRoots);
            _draftFingerprint = editorDocument is null ? null : Fingerprint(editorDocument.Blocks);
        }
        return new DocumentNotesPaneViewState(items, selectedIndex, editorDocument, filter)
        { IsLiveEditing = _liveEditing };
    }

    private TextDocument BuildEditorDocument(TextDocument document, DocumentNoteKey key)
    {
        var wrapper = TextDocument.CreateEmpty();
        CopyEditorContext(document, wrapper);
        wrapper.Blocks.Clear();

        var roots = NoteStoryOwner.Capture(document, key.Id, key.IsFootnote).Roots;
        wrapper.Blocks.AddRange(_liveEditing ? roots : NoteStoryPayload.Clone(roots));
        if (wrapper.Blocks.Count == 0)
            wrapper.Blocks.Add(new Paragraph());
        return wrapper;
    }

    private bool IsUnchangedDraftSource()
    {
        if (!IsCurrentSource() || _sourceKey is not { } key) return false;
        try
        {
            var roots = NoteStoryOwner.Capture(_sourceDocument!, key.Id, key.IsFootnote).Roots;
            return roots.Count == _sourceRoots.Length && roots.Zip(_sourceRoots).All(pair => ReferenceEquals(pair.First, pair.Second))
                && Fingerprint(roots) == _sourceFingerprint;
        }
        catch (InvalidOperationException) { return false; }
    }
    // Staged Apply is infrequent. Keep this witness local to the selected note, rather than
    // invalidating a draft when unrelated body history changes. Raw model data, not rendered fields.
    private static string Fingerprint(IReadOnlyList<Block> roots) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(roots.Cast<object>().ToArray())));

    private static void CopyEditorContext(TextDocument document, TextDocument wrapper)
    {
        wrapper.DefaultRun = document.DefaultRun;
        wrapper.DefaultParagraph = document.DefaultParagraph;
        wrapper.UseWordApplicationDefaultRunFormatting = document.UseWordApplicationDefaultRunFormatting;
        wrapper.UseWordApplicationDefaultLineSpacing = document.UseWordApplicationDefaultLineSpacing;
        CopyNoteResourceContext(document.Preserved, wrapper.Preserved);
        wrapper.Properties.ApplyCoreProperties(document.Properties.ToCoreProperties());
        CopyPageContext(document.Page, wrapper.Page);
        wrapper.CompatibilityMode = document.CompatibilityMode;
        wrapper.CompatibilityFlags.Clear();
        wrapper.CompatibilityFlags.AddRange(document.CompatibilityFlags);
        wrapper.MultiLevelList.SetNumberFormats(document.MultiLevelList.NumberFormats);
        wrapper.MultiLevelList.SetLevelTexts(document.MultiLevelList.LevelTexts);
        wrapper.Theme = document.Theme;
        wrapper.ThemeScriptFonts = document.ThemeScriptFonts;
        wrapper.Styles.Clear();
        foreach (var (id, style) in document.Styles)
            wrapper.Styles[id] = new DocumentStyle(style);
        // EmbeddedFont is immutable; its original font payloads remain read-only in the draft.
        wrapper.EmbeddedFonts.Clear();
        wrapper.EmbeddedFonts.AddRange(document.EmbeddedFonts);
    }

    // This wrapper is a note editor, not a package clone. Refresh current metadata without
    // duplicating opaque charts/custom XML/media on every owner notification (including typing).
    // These are the only preserved resources read by the field and list display planners.
    private static void CopyNoteResourceContext(PreservedParts source, PreservedParts target)
    {
        target.SourceDocxConformance = source.SourceDocxConformance;
        target.DocumentDefaults = source.DocumentDefaults?.Duplicate();
        target.OriginalNumbering = source.OriginalNumbering is null ? null : new XElement(source.OriginalNumbering);
        target.OriginalCoreProperties = source.OriginalCoreProperties is null ? null : new XElement(source.OriginalCoreProperties);
        target.OriginalSettings = source.OriginalSettings is null ? null : new XElement(source.OriginalSettings);
        target.OriginalCustomProperties = source.OriginalCustomProperties is null ? null : new XElement(source.OriginalCustomProperties);
        target.Parts.Clear();
        foreach (var part in source.Parts)
        {
            // ComplexFieldEngine: built-in extended properties and TEMPLATE's settings relationship.
            if (part.PartName.Equals(OpcPackageProperties.ExtendedPropertiesPartName, StringComparison.OrdinalIgnoreCase)
                || part.PartName.Equals("/word/_rels/settings.xml.rels", StringComparison.OrdinalIgnoreCase))
                target.Parts.Add(part with { Bytes = (byte[])part.Bytes.Clone() });
        }
    }

    // Same deep-copy policy as PageSettings.Clone; no foreign story/header/body roots.
    private static void CopyPageContext(PageSettings source, PageSettings target)
    {
        target.WidthPt = source.WidthPt;
        target.HeightPt = source.HeightPt;
        target.MarginLeftPt = source.MarginLeftPt;
        target.MarginRightPt = source.MarginRightPt;
        target.MarginTopPt = source.MarginTopPt;
        target.MarginBottomPt = source.MarginBottomPt;
        target.Landscape = source.Landscape;
        target.GutterPt = source.GutterPt;
        target.HeaderDistancePt = source.HeaderDistancePt;
        target.FooterDistancePt = source.FooterDistancePt;
        target.MirrorMargins = source.MirrorMargins;
        target.GutterAtTop = source.GutterAtTop;
        target.ColumnCount = source.ColumnCount;
        target.ColumnSpacingPt = source.ColumnSpacingPt;
        target.ColumnsLineBetween = source.ColumnsLineBetween;
        target.ColumnWidthsPt = source.ColumnWidthsPt is null ? null : new List<double>(source.ColumnWidthsPt);
        target.PageBorder = source.PageBorder;
        target.Watermark = source.Watermark;
        target.WatermarkOptions = PageSettings.CloneWatermarkOptions(source.WatermarkOptions);
        target.LineNumberMode = source.LineNumberMode;
        target.LineNumberCountBy = source.LineNumberCountBy;
        target.LineNumberStartAt = source.LineNumberStartAt;
        target.PageNumberFormat = source.PageNumberFormat;
        target.PageNumberStartAt = source.PageNumberStartAt;
        target.PageNumberChapterStyleLevel = source.PageNumberChapterStyleLevel;
        target.PageNumberChapterSeparator = source.PageNumberChapterSeparator;
        target.AutoHyphenation = source.AutoHyphenation;
        target.HyphenationZonePt = source.HyphenationZonePt;
        target.ConsecutiveHyphenLimit = source.ConsecutiveHyphenLimit;
        target.DoNotHyphenateCaps = source.DoNotHyphenateCaps;
        target.DefaultTabStopPt = source.DefaultTabStopPt;
        target.VerticalAlignment = source.VerticalAlignment;
        target.DifferentFirstPage = source.DifferentFirstPage;
        target.DifferentOddEvenPages = source.DifferentOddEvenPages;
        target.BackgroundColorHex = source.BackgroundColorHex;
    }
}
