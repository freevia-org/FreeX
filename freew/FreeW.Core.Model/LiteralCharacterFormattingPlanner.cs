namespace FreeW.Core.Model;

// A detached same-paragraph literal transform. Ownership, protection and source admission belong
// to the caller; this helper receives only the accepted review values and retains no callback.
internal static class LiteralCharacterFormattingPlanner
{
    internal static StoryParagraphRunEditPlan Prepare(Paragraph source, int from, int to,
        Func<RunFormatting, RunFormatting> transform, CharacterStyleUpdate styleUpdate,
        bool trackFormatting, string? author, string? date)
    {
        var result = new Paragraph();
        var positions = BookmarkBoundaryMapper.Capture(source);
        var offset = 0;
        foreach (var run in source.Runs)
        {
            var end = offset + run.Text.Length;
            var startCut = Math.Max(from, offset); var endCut = Math.Min(to, end);
            if (startCut >= endCut)
            {
                result.Runs.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text));
                offset = end; continue;
            }
            var formatting = transform(run.Formatting);
            var styleId = styleUpdate.Apply(run.StyleId);
            if (formatting == run.Formatting && styleId == run.StyleId)
            {
                result.Runs.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text));
                offset = end; continue;
            }
            var localStart = startCut - offset; var localEnd = endCut - offset;
            if (localStart > 0) result.Runs.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[..localStart]));
            var covered = RevisionEditPlanner.CloneRunWithText(run, run.Text[localStart..localEnd]);
            covered.Formatting = formatting; covered.StyleId = styleId;
            if (trackFormatting && covered.FormatRevision is null)
                covered.FormatRevision = new(run.Formatting,
                    string.IsNullOrWhiteSpace(author) ? "FreeW User" : author.Trim(), date)
                    { PreviousStyleId = run.StyleId };
            result.Runs.Add(covered);
            if (localEnd < run.Text.Length) result.Runs.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[localEnd..]));
            offset = end;
        }
        result.BookmarkBoundaries.AddRange(source.BookmarkBoundaries);
        BookmarkBoundaryMapper.Restore(result, positions);
        return new(result.Runs.ToArray(), result.BookmarkBoundaries.ToArray(), from, to, to);
    }
}
