using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Published through the existing note-item observer. Its empty-text anchor shares actual clip,
    // projection, prepass suppression, rollback and disposal lifetime with the selected text lines.
    private sealed record NoteParagraphDecorationPlan(object NoteOwner, object Container, Paragraph Source,
        int Ordinal, ParagraphFormatting Formatting, double Width, double Height);

    private NoteParagraphDecorationPlan? PlanNoteParagraphDecoration(DocumentNoteTextProjection projection,
        Paragraph source, ParagraphFormatting formatting, double width, double height, double followingSpaceDip)
    {
        if (width <= 0 || height <= 0 || !ParagraphDecorationVisualPlanner.HasInk(formatting)) return null;
        var footnote = projection.Kind == DocumentNoteRegionKind.Footnotes;
        object sourceOwner = footnote ? projection.SourceFootnote! : projection.SourceEndnote!;
        object? current = footnote ? _doc.Footnotes.GetValueOrDefault(projection.NoteId) : _doc.Endnotes.GetValueOrDefault(projection.NoteId);
        if (!ReferenceEquals(current, sourceOwner))
            throw new InvalidOperationException("The original note decoration owner changed during layout.");
        var owner = NoteStoryOwner.Capture(_doc, projection.NoteId, footnote);
        var address = owner.ParagraphAddress(source);
        var blocks = owner.ContainerBlocks(address.Container);
        var ordinal = -1;
        for (var index = 0; index < blocks.Count; index++)
            if (ReferenceEquals(blocks[index], source)) { ordinal = index; break; }
        if (ordinal < 0) throw new InvalidOperationException("The original note decoration paragraph is detached.");
        return new(sourceOwner, (object?)address.Container.Cell ?? sourceOwner, source, ordinal,
            formatting with { SpaceAfterPt = followingSpaceDip / PxPerPoint }, width + 4, height);
    }

    private IEnumerable<(ParagraphDecorationGroup Group, Rect? Clip)> NoteParagraphDecorationGroups(
        IEnumerable<NoteRenderItem> items, bool measurement)
    {
        var owners = new Dictionary<object, Dictionary<object, object>>(ReferenceEqualityComparer.Instance);
        var lanes = new Dictionary<(int Page, Rect? Clip), int>();
        var fragments = new List<ParagraphDecorationFragment>();
        var clips = new Dictionary<ParagraphDecorationFragment, Rect?>(ReferenceEqualityComparer.Instance);
        foreach (var item in items)
        {
            if (item.ParagraphDecoration is not { } plan) continue;
            if (!owners.TryGetValue(plan.NoteOwner, out var containers))
                owners[plan.NoteOwner] = containers = new(ReferenceEqualityComparer.Instance);
            if (!containers.TryGetValue(plan.Container, out var key)) containers[plan.Container] = key = new object();
            var page = measurement ? 0 : PageIndexFromPageSpaceY(item.Y + .01);
            if (page < 0) continue;
            if (!lanes.TryGetValue((page, item.Clip), out var lane)) lanes[(page, item.Clip)] = lane = lanes.Count;
            var fragment = new ParagraphDecorationFragment(key, plan.Source, plan.Ordinal, page, 0, lane,
                item.X, item.Y, plan.Width, plan.Height, plan.Formatting, _doc.Page.MirrorMargins);
            fragments.Add(fragment); clips.Add(fragment, item.Clip);
        }
        foreach (var group in ParagraphDecorationVisualPlanner.BuildGroups(fragments, PxPerPoint))
        {
            Rect? clip = null;
            foreach (var fragment in group.Fragments)
                if (clips[fragment] is { } bounds) clip = clip is { } previous ? previous.Intersect(bounds) : bounds;
            yield return (group, clip);
        }
    }

    private IEnumerable<Rect> NoteParagraphDecorationInkBounds(IEnumerable<NoteRenderItem> items)
    {
        foreach (var (group, clip) in NoteParagraphDecorationGroups(items, measurement: true))
        {
            if (ParagraphDecorationVisualPlanner.InkBounds(group, PxPerPoint) is not { } ink) continue;
            var bounds = new Rect(ink.X, ink.Y, ink.Width, ink.Height);
            if (clip is { } cell) bounds = bounds.Intersect(cell);
            if (bounds.Width > 0 && bounds.Height > 0) yield return bounds;
        }
    }

    private IEnumerable<(ParagraphDecorationGroup Group, Rect Clip)> NoteParagraphDecorationPaintGroups()
    {
        foreach (var (group, cellClip) in NoteParagraphDecorationGroups(_noteItems, measurement: false))
        {
            var page = group.Fragments[0].PageIndex;
            var bounds = new Rect(_surfacePlan.RenderedPageLeftDip(page), _surfacePlan.PageTopDip(page), _pageWidth, _pageHeightPx);
            if (cellClip is { } clip) bounds = bounds.Intersect(clip);
            if (bounds.Width > 0 && bounds.Height > 0) yield return (group, bounds);
        }
    }

    private void DrawNoteParagraphDecorations(DrawingContext context) =>
        DrawStoryParagraphDecorations(context, NoteParagraphDecorationPaintGroups());

    private IReadOnlyDictionary<int, IReadOnlyList<PdfDrawOp>> BuildNoteParagraphDecorationPdfOps(double pageHeightPt) =>
        BuildStoryParagraphDecorationPdfOps(NoteParagraphDecorationPaintGroups(), pageHeightPt);
}
