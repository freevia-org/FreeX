namespace FreeW.Core.Model;

/// <summary>Break the outgoing link. The original story reflows in the remaining frames;
/// the detached frames form an empty story.</summary>
public sealed class BreakTextBoxLinkCommand(int block, int run) : IDocumentCommand
{
    private List<(Shape Shape, ushort? Id, LinkedTextBoxReference? Link, Paragraph[] Text)>? _before;
    public string Label => "Break Link";

    public static bool CanBreakAfter(TextDocument document, Shape shape) =>
        LinkedTextBoxStory.Resolve(document, shape) is { } chain && !ReferenceEquals(chain[^1].Shape, shape);

    public bool HasEffect(IDocumentCommandContext context) => TryPlan(context.Document, out _, out _, out _);

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryPlan(context.Document, out var chain, out var split, out var id)) return;
        _before = chain.Select(f => (f.Shape, f.Shape.TextBoxStoryId, f.Shape.LinkedTextBox,
            f.Shape.TextParagraphs.ToArray())).ToList();
        var first = chain[split].Shape;
        first.LinkedTextBox = null;
        first.TextBoxStoryId = id;
        first.TextParagraphs.Add(new Paragraph());
        for (var i = split + 1; i < chain.Count; i++)
            chain[i].Shape.LinkedTextBox = new(id, (ushort)(i - split));
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_before is null) return;
        foreach (var (shape, id, link, paragraphs) in _before)
        {
            shape.TextBoxStoryId = id;
            shape.LinkedTextBox = link;
            shape.TextParagraphs.Clear();
            shape.TextParagraphs.AddRange(paragraphs);
        }
        _before = null;
    }

    private bool TryPlan(TextDocument document, out IReadOnlyList<LinkedTextBoxFrame> chain,
        out int split, out ushort id)
    {
        chain = [];
        split = -1;
        id = 0;
        if (block < 0 || block >= document.Blocks.Count || document.Blocks[block] is not Paragraph p
            || run < 0 || run >= p.Runs.Count || p.Runs[run].Shape is not { } shape
            || LinkedTextBoxStory.Resolve(document, shape) is not { } resolved) return false;
        chain = resolved;
        for (var i = 0; i < chain.Count; i++)
            if (ReferenceEquals(chain[i].Shape, shape)) { split = i + 1; break; }
        if (split < 1 || split >= chain.Count) return false;
        var used = new HashSet<ushort>();
        foreach (var paragraph in document.Blocks.OfType<Paragraph>())
            foreach (var item in paragraph.Runs)
                if (item.Shape is { } frame)
                {
                    if (frame.LinkedTextBox is { } link) used.Add(link.Id);
                    else if (frame.Kind == ShapeKind.TextBox && frame.HasText) used.Add(frame.TextBoxStoryId ?? 0);
                }
        for (var candidate = 0; candidate <= ushort.MaxValue; candidate++)
            if (!used.Contains((ushort)candidate)) { id = (ushort)candidate; return true; }
        return false;
    }
}

/// <summary>Append an empty floating text box to the end of a main-story text-box chain.</summary>
public sealed class LinkTextBoxesCommand(int sourceBlock, int sourceRun, int targetBlock, int targetRun) : IDocumentCommand
{
    private Shape? _owner;
    private Shape? _target;
    private ushort? _previousId;
    private ushort? _previousTargetId;
    private Paragraph[] _previousParagraphs = [];

    public string Label => "Link Text Boxes";

    public bool HasEffect(IDocumentCommandContext context) => TryPlan(context.Document, out _, out _, out _, out _);

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryPlan(context.Document, out var owner, out var target, out var id, out var sequence)) return;
        _owner = owner;
        _target = target;
        _previousId = owner.TextBoxStoryId;
        _previousTargetId = target.TextBoxStoryId;
        _previousParagraphs = [.. target.TextParagraphs];
        owner.TextBoxStoryId = id;
        target.TextParagraphs.Clear();
        target.TextBoxStoryId = null;
        target.LinkedTextBox = new(id, sequence);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_owner is null || _target is null) return;
        _owner.TextBoxStoryId = _previousId;
        _target.LinkedTextBox = null;
        _target.TextBoxStoryId = _previousTargetId;
        _target.TextParagraphs.AddRange(_previousParagraphs);
        _owner = _target = null;
    }

    private bool TryPlan(TextDocument document, out Shape owner, out Shape target, out ushort id, out ushort sequence)
    {
        owner = target = null!;
        id = sequence = 0;
        var frames = new List<Shape>();
        for (var b = 0; b < document.Blocks.Count; b++)
            if (document.Blocks[b] is Paragraph paragraph)
                for (var r = 0; r < paragraph.Runs.Count; r++)
                    if (paragraph.Runs[r].Shape is { } shape)
                    {
                        frames.Add(shape);
                        if (b == sourceBlock && r == sourceRun) owner = shape;
                        if (b == targetBlock && r == targetRun) target = shape;
                    }
        if (owner is null || target is null || ReferenceEquals(owner, target)
            || !Eligible(owner) || !Eligible(target) || target.LinkedTextBox is not null
            || !IsEmptyTarget(target))
            return false;

        // An explicitly identified empty box may be linked only if it is not
        // already the owner of another chain or sharing an explicit identity.
        var targetShape = target;
        if (target.TextBoxStoryId is { } targetId && frames.Any(frame => !ReferenceEquals(frame, targetShape)
            && (frame.LinkedTextBox?.Id == targetId || frame.TextBoxStoryId == targetId)))
            return false;

        var chain = LinkedTextBoxStory.Resolve(document, owner);
        if (chain is not null)
        {
            if (!ReferenceEquals(chain[^1].Shape, owner) || chain.Count > ushort.MaxValue) return false;
            id = chain[0].Shape.TextBoxStoryId ?? 0;
            sequence = (ushort)chain.Count;
            owner = chain[0].Shape;
            return true;
        }
        if (owner.LinkedTextBox is not null || !owner.HasText) return false;
        var oldId = owner.TextBoxStoryId ?? 0;
        var source = owner;
        if (frames.Any(frame => !ReferenceEquals(frame, source) && frame.LinkedTextBox?.Id == oldId))
        {
            // An unnumbered standalone box is not the owner of an explicitly
            // identified zero story. Do not disturb an unresolved implicit story.
            var explicitOwners = frames.Where(frame => frame.Kind == ShapeKind.TextBox
                && frame.HasText && frame.LinkedTextBox is null && frame.TextBoxStoryId == oldId).Take(2).ToArray();
            if (source.TextBoxStoryId is not null || explicitOwners.Length != 1
                || LinkedTextBoxStory.Resolve(document, explicitOwners[0]) is null)
                return false;
        }
        var used = new HashSet<ushort>();
        foreach (var frame in frames)
        {
            if (frame.LinkedTextBox is { } link) used.Add(link.Id);
            else if (frame.Kind == ShapeKind.TextBox && frame.HasText) used.Add(frame.TextBoxStoryId ?? 0);
        }
        for (var candidate = 0; candidate <= ushort.MaxValue; candidate++)
            if (!used.Contains((ushort)candidate))
            {
                id = (ushort)candidate;
                sequence = 1;
                return true;
            }
        return false;
    }

    private static bool Eligible(Shape shape) => shape.Kind == ShapeKind.TextBox && shape.IsFloating
        && shape.TextDirection is ShapeTextDirection.Horizontal or ShapeTextDirection.Rotate90 or ShapeTextDirection.Rotate270
        && double.IsFinite(shape.RotationAngle)
        && double.IsFinite(shape.WidthPt) && double.IsFinite(shape.HeightPt) && shape.WidthPt > 0 && shape.HeightPt > 0;

    private static bool IsEmptyTarget(Shape shape)
    {
        // Linking replaces the target's story. Textless runs can still own drawings,
        // fields or annotations, so PlainText alone is not a safe emptiness check.
        if (shape.TextParagraphs.Count > 1) return false;
        return shape.TextParagraphs.All(p => p.PlainText.Length == 0
            && p.BookmarkNames.Count == 0 && p.BookmarkBoundaries.Count == 0
            && p.PermissionBoundaries.Count == 0 && p.SectionBreak is null
            && p.SpanningFieldStart is null && p.SpanningFieldOwner is null && !p.EndsSpanningField
            && p.MarkRevision == RevisionKind.None && p.ParagraphFormatRevision is null
            && p.Runs.All(r => r.Image is null && r.Equation is null && r.Shape is null
                && r.WordArt is null && r.Ruby is null && r.Chart is null && r.EmbeddedObject is null
                && r.SmartArt is null && r.PreservedDrawing is null && r.DrawingGroup is null
                && r.SubDocument is null && r.FieldKind == RunFieldKind.None && r.ComplexField is null
                && r.TableFormula is null && r.Citation is null && r.CrossReference is null
                && r.FootnoteId is null && r.EndnoteId is null && r.CommentId is null && !r.IsCommentReference
                && !r.IsPageBreak && !r.IsColumnBreak && r.Revision == RevisionKind.None
                && r.Control is null && r.InlineCustomXml is null && r.SmartTag is null
                && r.HyperlinkUrl is null && r.HyperlinkAnchor is null));
    }
}
