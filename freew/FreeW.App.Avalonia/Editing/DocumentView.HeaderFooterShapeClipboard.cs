using FreeW.Core.Model;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal bool HasHeaderFooterShapeClipboardDomain => HasHeaderFooterShapeCaretDomain;

    // Transient asynchronous intent. Geometry is checked for currentness here; it never enters
    // an accepted model command or the history's pure caret state.
    private sealed class HeaderFooterShapeClipboardWitness
    {
        private readonly DocumentView _owner;
        private readonly TextDocument _document;
        private readonly HeaderFooterShapeCaretState _caret, _anchor;
        private readonly HeaderFooterShapeRenderInstance _instance;
        private readonly Paragraph[] _paragraphs;
        private readonly StructuralRevisionSourceWitness[] _sources;
        private readonly NamedStyleInputCatalogSnapshot _catalog;
        private readonly RunFormatting _defaultRun;
        private readonly ParagraphFormatting _defaultParagraph;
        private readonly DocumentTheme _theme;
        private readonly ThemeScriptFonts? _scripts;
        private readonly bool _useWordDefaultRun, _useWordDefaultLineSpacing;
        private readonly FontSnapshot[] _fonts;

        internal HeaderFooterShapeClipboardWitness(DocumentView owner,
            HeaderFooterShapeCaretState caret, HeaderFooterShapeCaretState anchor,
            HeaderFooterShapeRenderInstance instance)
        {
            _owner = owner; _document = owner._doc; _caret = caret; _anchor = anchor; _instance = instance;
            _paragraphs = caret.Target.Shape.TextParagraphs.ToArray();
            _sources = _paragraphs.Select(paragraph => new StructuralRevisionSourceWitness(paragraph)).ToArray();
            _catalog = new(_document); _defaultRun = _document.DefaultRun;
            _defaultParagraph = _document.DefaultParagraph with { TabStops = _document.DefaultParagraph.TabStops.ToArray() };
            _theme = _document.Theme; _scripts = _document.ThemeScriptFonts;
            _useWordDefaultRun = _document.UseWordApplicationDefaultRunFormatting;
            _useWordDefaultLineSpacing = _document.UseWordApplicationDefaultLineSpacing;
            _fonts = _document.EmbeddedFonts.Select(font => new FontSnapshot(font)).ToArray();
        }

        internal bool IsCurrent => ReferenceEquals(_document, _owner._doc)
            && ReferenceEquals(_caret, _owner._headerFooterShapeCaret)
            && ReferenceEquals(_anchor, _owner._headerFooterShapeAnchor)
            && _owner.HeaderFooterShapeCaretCurrent(_caret) && _owner.HeaderFooterShapeCaretCurrent(_anchor)
            && _owner.IsHeaderFooterShapeRenderInstanceCurrent(_instance)
            && _paragraphs.SequenceEqual(_caret.Target.Shape.TextParagraphs, ReferenceEqualityComparer.Instance)
            && _sources.All(source => source.IsCurrent) && _catalog.IsCurrent
            && _document.DefaultRun == _defaultRun
            && (_document.DefaultParagraph with { TabStops = _defaultParagraph.TabStops }) == _defaultParagraph
            && _document.DefaultParagraph.TabStops.SequenceEqual(_defaultParagraph.TabStops)
            && _document.Theme == _theme && _document.ThemeScriptFonts == _scripts
            && _document.UseWordApplicationDefaultRunFormatting == _useWordDefaultRun
            && _document.UseWordApplicationDefaultLineSpacing == _useWordDefaultLineSpacing
            && FontsAreCurrent();

        private bool FontsAreCurrent()
        {
            var current = _document.EmbeddedFonts;
            if (current.Count != _fonts.Length) return false;
            for (var index = 0; index < _fonts.Length; index++)
                if (!_fonts[index].IsCurrent(current[index])) return false;
            return true;
        }

        private sealed class FontSnapshot(EmbeddedFont source)
        {
            private readonly EmbeddedFont _owner = source;
            private readonly FaceSnapshot _regular = new(source.Regular), _bold = new(source.Bold),
                _italic = new(source.Italic), _boldItalic = new(source.BoldItalic);

            internal bool IsCurrent(EmbeddedFont current) => ReferenceEquals(_owner, current)
                && _regular.IsCurrent(current.Regular) && _bold.IsCurrent(current.Bold)
                && _italic.IsCurrent(current.Italic) && _boldItalic.IsCurrent(current.BoldItalic);
        }

        private sealed class FaceSnapshot(byte[]? source)
        {
            private readonly byte[]? _owner = source;
            // The original array reference alone cannot witness same-array raw font changes.
            private readonly byte[]? _bytes = source?.ToArray();

            internal bool IsCurrent(byte[]? current) => ReferenceEquals(_owner, current)
                && (_bytes is null ? current is null : current is not null && _bytes.AsSpan().SequenceEqual(current));
        }
    }

    private HeaderFooterShapeClipboardWitness? CaptureHeaderFooterShapeClipboardWitness()
    {
        if (!HeaderFooterShapeRange(out var start, out _)
            || _headerFooterShapeCaret is not { } caret || _headerFooterShapeAnchor is not { } anchor
            || !TryGetHeaderFooterShapeRenderInstance(start.Target, start.PageIndex, out var instance)) return null;
        return new(this, caret, anchor, instance);
    }

    private bool TrySelectAllHeaderFooterShapeText()
    {
        if (!HasHeaderFooterShapeCaretDomain) return false;
        EnsureHeaderFooterShapeLayout();
        if (!HeaderFooterShapeRange(out var start, out _)
            || !TryGetHeaderFooterShapeRenderInstance(start.Target, start.PageIndex, out _)) return true;
        var paragraphs = start.Target.Shape.TextParagraphs;
        if (paragraphs.Count == 0 || !TryHeaderFooterShapePoint(paragraphs[0], 0, out _)
            || !TryHeaderFooterShapePoint(paragraphs[^1], paragraphs[^1].PlainText.Length, out _)) return true;
        _headerFooterShapeAnchor = start with { ParagraphIndex = 0, Source = paragraphs[0], Offset = 0 };
        _headerFooterShapeCaret = start with { ParagraphIndex = paragraphs.Count - 1,
            Source = paragraphs[^1], Offset = paragraphs[^1].PlainText.Length, PreferFollowingLine = true };
        InvalidateVisual(); CaretMoved?.Invoke(); return true;
    }

    private bool DeleteHeaderFooterShapeClipboardSelection() =>
        HeaderFooterShapeRange(out var start, out var end)
        && (start.ParagraphIndex != end.ParagraphIndex || start.Offset != end.Offset)
        && EditHeaderFooterShapeText(start, end, string.Empty);

    private bool PasteHeaderFooterShapeClipboardText(string? text, DocumentPasteTextKind kind)
    {
        if (!HeaderFooterShapeRange(out var start, out var end)) return false;
        var plan = _editingSession.Interaction.PlanPasteText(text, kind);
        return plan.HasText && EditHeaderFooterShapeText(start, end, string.Join("\n", plan.Lines));
    }

    private bool PasteHeaderFooterShapeClipboardRichDocument(TextDocument source)
    {
        // Incoming revision/resource composition has no flattening fallback. This route consumes
        // the typed domain even when its complete native fragment cannot yet be admitted.
        if (source is null || TrackChangesEnabled || _doc.TrackRevisions
            || !HeaderFooterShapeRange(out var start, out var end) || !HeaderFooterShapeCanWrite(start, end)
            || !TryHeaderFooterShapePoint(start.Source, start.Offset, out var from)
            || !TryHeaderFooterShapePoint(end.Source, end.Offset, out var to)
            || !StoryParagraphRichPastePlanner.IsSupportedPayload(source, out _)) return false;
        var witness = CaptureHeaderFooterShapeClipboardWitness();
        if (witness is null) return false;
        var shape = start.Target.Shape;
        var slice = shape.TextParagraphs.Skip(start.ParagraphIndex)
            .Take(end.ParagraphIndex - start.ParagraphIndex + 1).ToArray();
        var plan = StoryParagraphRichPastePlanner.Plan(slice, from, to, source.Blocks.Cast<Paragraph>().ToArray());
        if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned) return false;
        var replacement = shape.TextParagraphs.Take(start.ParagraphIndex).Concat(plan.Paragraphs)
            .Concat(shape.TextParagraphs.Skip(end.ParagraphIndex + 1)).ToArray();
        if (!PasteSourceBoundShapeTextParagraphsCommand.TryCreate(start.Target, replacement, source,
                out var command, out _) || command is null || !witness.IsCurrent
            || !HeaderFooterShapeCanWrite(start, end)) return false;
        _bus.Execute(command);
        if (!command.IsApplied) return false;
        SetAcceptedHeaderFooterShapeCaret(start, start.ParagraphIndex + plan.CaretParagraphIndex, plan.CaretTextOffset);
        return true;
    }
}
