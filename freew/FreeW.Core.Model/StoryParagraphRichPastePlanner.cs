namespace FreeW.Core.Model;

/// <summary>Pure composition of a paragraph fragment. N incoming paragraphs encode exactly N-1
/// selected breaks; the final paragraph never grants ownership of another paragraph mark.</summary>
public static class StoryParagraphRichPastePlanner
{
    public static bool IsSupportedPayload(TextDocument document, out string? refusalReason)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Blocks.Count == 0 || document.Blocks.Any(block => block is not Paragraph))
        { refusalReason = "The shape clipboard payload requires paragraph text, not tables or other blocks."; return false; }
        if (document.Footnotes.Count != 0 || document.Endnotes.Count != 0 || document.Comments.Count != 0)
        { refusalReason = "The shape clipboard payload requires an annotation-resource transfer."; return false; }
        var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
        if (NeedsBookmarkTransfer(paragraphs))
        { refusalReason = "The shape clipboard payload requires bookmark/reference remapping."; return false; }
        return AreSupportedParagraphs(paragraphs, out refusalReason);
    }

    public static bool AreSupportedParagraphs(IReadOnlyList<Paragraph> paragraphs, out string? refusalReason)
    {
        if (NeedsBookmarkTransfer(paragraphs))
        { refusalReason = "The fragment requires bookmark/reference remapping."; return false; }
        foreach (var paragraph in paragraphs)
        {
            if (paragraph.MarkFormatting?.TextEffects is not null || paragraph.SectionBreak is not null || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
                || paragraph.EndsSpanningField || paragraph.PreservedNumbering is not null || paragraph.DropCap is not null
                || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null || paragraph.FrameHorizontalAlignment is not null)
            { refusalReason = "The fragment needs section, numbering, spanning-field or frame transfer."; return false; }
            foreach (var run in paragraph.Runs)
                if (run.Image is not null || run.FootnoteId is not null || run.EndnoteId is not null || run.NoteReferenceMark is not null || run.CommentId is not null
                    || run.IsCommentReference || run.PreservedDrawing is not null || run.PreservedDrawingPreview is not null
                    || run.SubDocument is not null || run.Citation is not null || run.Chart is not null || run.EmbeddedObject is not null
                    || run.Shape is not null || run.DrawingGroup is not null || run.SmartArt is not null || run.WordArt is not null
                    || run.CrossReference is not null || run.TableFormula is not null || run.IsPageBreak || run.IsColumnBreak
                    || run.MoveRevisionId is not null || run.Formatting.TextEffects is not null)
                { refusalReason = "The fragment contains a resource, structural object or unsupported text-effect dependency."; return false; }
        }
        refusalReason = null; return true;
    }

    public static StoryParagraphRangeEditPlan Plan(IReadOnlyList<Paragraph> sources,
        StoryParagraphRangePoint start, StoryParagraphRangePoint end, IReadOnlyList<Paragraph> incoming)
    {
        ArgumentNullException.ThrowIfNull(sources); ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.Count == 0) return Refuse("The paragraph fragment is empty.");
        if (!AreSupportedParagraphs(incoming, out var reason)) return Refuse(reason!);
        if (NeedsBookmarkTransfer(incoming) || NeedsBookmarkTransfer(sources))
            return Refuse("Rich paste requires complete source and incoming bookmark/reference remapping.");
        // Reuse the established source/lock/atomic/field boundaries. The detached sentinel is
        // discarded, and no placeholder, callback or fake BODY owner reaches the source model.
        var admission = StoryParagraphRangeEditPlanner.Plan(sources, start, end, "\uFFFC");
        if (admission.Outcome != StoryParagraphRangeEditOutcome.Planned) return Refuse(admission.RefusalReason ?? "The source range cannot accept a rich fragment.");
        if (sources.Any(paragraph => paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null))
            return Refuse("Rich paste into an existing block wrapper needs an explicit wrapper composition.");
        var first = sources[0]; var last = sources[^1];
        var left = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(first, start.RunIndex, start.Offset, start.AfterAtomic);
        var right = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(last, end.RunIndex, end.Offset, end.AfterAtomic);
        if (left is null || right is null) return Refuse("The source endpoints have no complete run boundary.");
        Paragraph[] output;
        try { output = CloneParagraphs(incoming).ToArray(); }
        catch (ArgumentException error) { return Refuse(error.Message); }
        var head = output[0]; var tail = output[^1];
        if ((left[0].Runs.Count != 0 || right[1].Runs.Count != 0)
            && output.Any(paragraph => paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null))
            return Refuse("A wrapped clipboard fragment cannot absorb destination prefix or suffix text.");
        if (output.Length == 1)
        {
            // No incoming break was selected. In particular, replacing text in the middle of
            // a destination paragraph cannot restyle its retained prefix/suffix or import pPrChange.
            // Incoming runs (including character-style links) and admitted wrappers stay intact.
            head.Formatting = first.Formatting with { TabStops = first.Formatting.TabStops.ToArray() };
            head.StyleId = first.StyleId;
            head.ParagraphFormatRevision = first.ParagraphFormatRevision is { } revision ? revision with
            { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } } : null;
            head.PreservedNumbering = first.PreservedNumbering;
        }
        var headRuns = head.Runs.ToArray(); var headBoundaries = head.BookmarkBoundaries.ToArray();
        head.Runs.Clear(); head.Runs.AddRange(left[0].Runs); head.Runs.AddRange(headRuns);
        head.BookmarkBoundaries.Clear(); head.BookmarkBoundaries.AddRange(left[0].BookmarkBoundaries);
        head.BookmarkBoundaries.AddRange(headBoundaries.Select(boundary => boundary with { RunIndex = boundary.RunIndex + left[0].Runs.Count }));
        foreach (var name in left[0].BookmarkNames) if (!head.BookmarkNames.Contains(name, StringComparer.Ordinal)) head.BookmarkNames.Add(name);
        var caretBoundary = tail.Runs.Count; var caretOffset = tail.PlainText.Length;
        var suffixBoundary = tail.Runs.Count; tail.Runs.AddRange(right[1].Runs);
        tail.BookmarkBoundaries.AddRange(right[1].BookmarkBoundaries.Select(boundary => boundary with { RunIndex = boundary.RunIndex + suffixBoundary }));
        foreach (var name in right[1].BookmarkNames) if (!tail.BookmarkNames.Contains(name, StringComparer.Ordinal)) tail.BookmarkNames.Add(name);
        // Only the breaks BETWEEN fragment blocks were selected. Its terminal mark always belongs
        // to the original destination tail, including an authored absence of formatting/revision.
        tail.MarkFormatting = last.MarkFormatting; tail.MarkRevision = last.MarkRevision;
        tail.MarkRevisionAuthor = last.MarkRevisionAuthor; tail.MarkRevisionDateXml = last.MarkRevisionDateXml;
        var caret = StoryParagraphRangeEditPlanner.PointAtBoundary(tail, caretBoundary);
        return new(StoryParagraphRangeEditOutcome.Planned, Array.AsReadOnly(output), output.Length - 1, caret, caretOffset);
    }

    /// <summary>Detached payload copies with one alias map for paragraph wrappers and inline SDTs.
    /// No source owner is created. Callers must still validate range/atomic admission before slicing.</summary>
    public static IReadOnlyList<Paragraph> CloneParagraphs(IReadOnlyList<Paragraph> paragraphs)
    {
        var controls = new Dictionary<BlockContentControl, BlockContentControl>(ReferenceEqualityComparer.Instance);
        var xml = new Dictionary<BlockCustomXml, BlockCustomXml>(ReferenceEqualityComparer.Instance);
        var inline = new Dictionary<ContentControl, ContentControl>(ReferenceEqualityComparer.Instance);
        var active = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        BlockContentControl? Wrapper(BlockContentControl? source)
        {
            if (source is null) return null;
            if (controls.TryGetValue(source, out var existing)) return existing;
            if (active.Count > 64 || !active.Add(source)) throw new ArgumentException("The clipboard wrapper graph is cyclic.");
            var copy = source with { Parent = Wrapper(source.Parent) }; controls.Add(source, copy); active.Remove(source); return copy;
        }
        var output = new List<Paragraph>();
        foreach (var source in paragraphs)
        {
            var copy = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            copy.Formatting = source.Formatting with { TabStops = source.Formatting.TabStops.ToArray() };
            if (source.ParagraphFormatRevision is { } revision) copy.ParagraphFormatRevision = revision with
            { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } };
            copy.BlockContentControl = Wrapper(source.BlockContentControl);
            if (source.BlockCustomXml is { } xmlOwner)
            {
                if (!xml.TryGetValue(xmlOwner, out var cloned)) xml.Add(xmlOwner, cloned = xmlOwner with { });
                copy.BlockCustomXml = cloned;
            }
            for (var index = 0; index < copy.Runs.Count; index++)
            {
                var original = source.Runs[index]; var run = copy.Runs[index];
                if (original.Control is { } inlineOwner)
                {
                    if (!inline.TryGetValue(inlineOwner, out var cloned)) inline.Add(inlineOwner, cloned = inlineOwner with { ListItems = inlineOwner.ListItems?.ToArray() });
                    run.Control = cloned;
                }
                run.ComplexField = CopyField(original.ComplexField, new HashSet<ComplexField>(ReferenceEqualityComparer.Instance));
            }
            output.Add(copy);
        }
        return output.AsReadOnly();
    }
    private static ComplexField? CopyField(ComplexField? source, HashSet<ComplexField> active)
    {
        if (source is null) return null;
        if (active.Count > 64 || !active.Add(source)) throw new ArgumentException("The clipboard field graph is cyclic or too deep.");
        var copy = source with { NestedFields = source.NestedFields?.Select(field => field with { Field = CopyField(field.Field, active)! }).ToArray(),
            FormField = source.FormField is { } form ? form with { DropDownEntries = form.DropDownEntries.ToArray() } : null };
        active.Remove(source); return copy;
    }
    private static bool NeedsBookmarkTransfer(IReadOnlyList<Paragraph> paragraphs) => paragraphs.Any(paragraph =>
        paragraph.BookmarkNames.Count != 0 || paragraph.BookmarkBoundaries.Count != 0 || paragraph.Runs.Any(run => run.HyperlinkAnchor is not null));
    private static StoryParagraphRangeEditPlan Refuse(string reason) => new(StoryParagraphRangeEditOutcome.Refused, [], 0, default, 0, reason);
}
