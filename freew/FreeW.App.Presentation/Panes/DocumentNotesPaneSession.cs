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
    Func<int, bool, IReadOnlyList<Block>, bool> ReplaceContent,
    Func<int, bool, bool> Delete);

public sealed record DocumentNotesPaneViewState(
    IReadOnlyList<DocumentNoteProjection> Items,
    int SelectedIndex,
    TextDocument? EditorDocument,
    DocumentNotesPaneFilter Filter = DocumentNotesPaneFilter.All)
{
    public bool HasSelection => SelectedIndex >= 0 && SelectedIndex < Items.Count;
    public bool CanApply => HasSelection;
    public bool CanDelete => HasSelection;
    public DocumentNoteProjection? SelectedNote => HasSelection ? Items[SelectedIndex] : null;
}

public sealed record DocumentNotesPaneOutcome(
    DocumentNotesPaneViewState State,
    bool MutationApplied = false);

/// <summary>Tracks edits to the currently loaded note across host navigation and reloads.</summary>
public sealed class DocumentNotesPendingEdit
{
    private TextDocument? _document;
    private DocumentNoteKey? _key;
    private bool _dirty;
    private bool _busy;

    public bool IsCommitting => _busy;

    public void Loaded(TextDocument document, DocumentNoteKey? key)
    {
        _document = document;
        _key = key;
        _dirty = false;
    }

    public void Changed()
    {
        if (!_busy && _key.HasValue)
            _dirty = true;
    }

    public bool Commit(TextDocument document, DocumentNoteKey? selected, Func<bool> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (_busy || !_dirty || !ReferenceEquals(_document, document) || !_key.HasValue || _key != selected)
            return false;

        _busy = true;
        try
        {
            var applied = apply();
            if (applied)
                _dirty = false;
            return applied;
        }
        finally
        {
            _busy = false;
        }
    }
}

/// <summary>
/// Owns footnote/endnote projections, selection transitions, rich editor wrappers, and mutation targeting.
/// Renderers retain the native sub-editor, controls, focus, geometry, and invalidation.
/// </summary>
public sealed class DocumentNotesPaneSession
{
    private readonly Func<TextDocument> _document;
    private readonly DocumentNotesPaneMutationActions _mutations;

    public DocumentNotesPaneSession(
        Func<TextDocument> document,
        DocumentNotesPaneMutationActions mutations)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _mutations = mutations ?? throw new ArgumentNullException(nameof(mutations));
        State = new DocumentNotesPaneViewState([], -1, null);
    }

    public DocumentNotesPaneViewState State { get; private set; }
    public TextDocument CurrentDocument => _document();
    public bool CanEdit => !CurrentDocument.Protection.IsProtected && !CurrentDocument.MarkedAsFinal;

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

    public DocumentNotesPaneOutcome Apply(IReadOnlyList<Block> editedBlocks)
    {
        ArgumentNullException.ThrowIfNull(editedBlocks);
        if (!CanEdit || State.SelectedNote is not { } selected)
            return new DocumentNotesPaneOutcome(State);

        var blocks = editedBlocks.Select(DocumentMerge.CloneBlock).ToArray();
        if (!_mutations.ReplaceContent(
                selected.Key.Id,
                selected.Key.IsFootnote,
                blocks))
        {
            return new DocumentNotesPaneOutcome(State);
        }

        Refresh(selected.Key);
        return new DocumentNotesPaneOutcome(State, MutationApplied: true);
    }

    public DocumentNotesPaneOutcome DeleteSelected()
    {
        if (!CanEdit || State.SelectedNote is not { } selected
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

    private static DocumentNotesPaneViewState BuildState(
        TextDocument document,
        IReadOnlyList<DocumentNoteProjection> items,
        int selectedIndex,
        DocumentNotesPaneFilter filter)
    {
        var editorDocument = selectedIndex >= 0 && selectedIndex < items.Count
            ? BuildEditorDocument(document, items[selectedIndex].Key)
            : null;
        return new DocumentNotesPaneViewState(items, selectedIndex, editorDocument, filter);
    }

    private static TextDocument BuildEditorDocument(TextDocument document, DocumentNoteKey key)
    {
        var wrapper = TextDocument.CreateEmpty();
        wrapper.DefaultRun = document.DefaultRun;
        wrapper.DefaultParagraph = document.DefaultParagraph;
        wrapper.UseWordApplicationDefaultLineSpacing = document.UseWordApplicationDefaultLineSpacing;
        wrapper.UseWordApplicationDefaultRunFormatting = document.UseWordApplicationDefaultRunFormatting;
        wrapper.IsWordPackageImport = document.IsWordPackageImport;
        wrapper.Theme = document.Theme;
        wrapper.ThemeScriptFonts = document.ThemeScriptFonts;
        wrapper.Properties.ApplyCoreProperties(document.Properties.ToCoreProperties());
        wrapper.BibliographyStyle = document.BibliographyStyle;
        wrapper.Sources.AddRange(document.Sources);
        wrapper.MultiLevelList.SetNumberFormats(document.MultiLevelList.NumberFormats);
        foreach (var (id, style) in document.Styles)
            wrapper.Styles[id] = new DocumentStyle(style);
        // Field evaluation also reads unmodeled properties and variables from the package XML.
        wrapper.Preserved.OriginalCoreProperties = document.Preserved.OriginalCoreProperties is { } core ? new(core) : null;
        wrapper.Preserved.OriginalCustomProperties = document.Preserved.OriginalCustomProperties is { } custom ? new(custom) : null;
        wrapper.Preserved.OriginalSettings = document.Preserved.OriginalSettings is { } settings ? new(settings) : null;
        foreach (var part in document.Preserved.Parts.Where(part =>
            part.PartName.Equals("/docProps/app.xml", StringComparison.OrdinalIgnoreCase)))
            wrapper.Preserved.Parts.Add(part with { Bytes = (byte[])part.Bytes.Clone() });
        wrapper.Blocks.Clear();

        var story = key.IsFootnote
            ? document.Footnotes.TryGetValue(key.Id, out var footnote) ? (footnote.Content, footnote.StoryBlocks) : default
            : document.Endnotes.TryGetValue(key.Id, out var endnote) ? (endnote.Content, endnote.StoryBlocks) : default;
        if (story.Content is not null)
            wrapper.Blocks.AddRange(NoteStory.GetBlocks(story.Content, story.StoryBlocks).Select(DocumentMerge.CloneBlock));
        if (wrapper.Blocks.Count == 0)
            wrapper.Blocks.Add(new Paragraph());
        return wrapper;
    }
}
