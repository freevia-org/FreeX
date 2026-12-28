namespace FreeW.Core.Model;

/// <summary>Refreshes numeric citation results and existing bibliographies after insertion.</summary>
public sealed class RefreshNumericCitationsCommand : IDocumentCommand
{
    private List<(Run Run, string Before, string After)>? _changes;
    private ApplyCitationStyleCommand? _refreshBibliography;

    public string Label => "Renumber Citations";
    public int EstimatedBytes => 128 + (_changes?.Count ?? 0) * 96;

    public bool HasEffect(IDocumentCommandContext context)
    {
        var document = context.Document;
        if (document.BibliographyStyle is not (CitationStyle.Ieee or CitationStyle.Vancouver))
            return false;
        if (_changes is null)
        {
            var runs = DocumentFieldStories.Enumerate(document).SelectMany(story => story.Paragraph.Runs)
                .Distinct<Run>(ReferenceEqualityComparer.Instance).ToArray();
            _changes = runs.Where(run => run.ComplexField is { Keyword: "CITATION" or "BIBLIOGRAPHY", IsLocked: false })
                .Select(run => (Run: run, Before: run.Text, After: run.ComplexField!.Keyword == "CITATION"
                    ? Citations.ResolveCitationField(document, run.ComplexField, run.Text)
                    : Citations.ResolveBibliographyField(document, run.ComplexField, run.Text)))
                .Where(change => change.Before != change.After).ToList();
            if (document.Blocks.Any(block => Citations.IsBibliographyParagraph(block)
                || block is Paragraph { SpanningFieldOwner: { Keyword: "BIBLIOGRAPHY" } }))
                _refreshBibliography = new ApplyCitationStyleCommand(document.BibliographyStyle);
        }
        return _changes.Count > 0 || _refreshBibliography is not null;
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context)) return;
        if (_refreshBibliography is not null)
        {
            _refreshBibliography.Apply(context);
            return;
        }
        foreach (var (run, _, after) in _changes!)
            run.Text = after;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_refreshBibliography is not null)
        {
            _refreshBibliography.Revert(context);
            return;
        }
        if (_changes is null) return;
        foreach (var (run, before, _) in _changes)
            run.Text = before;
    }

    /// <summary>Maps a caret offset from the old cached text to the refreshed paragraph.</summary>
    public int MapOffset(Paragraph paragraph, int oldOffset)
    {
        if (_changes is null) return oldOffset;
        var changes = _changes.ToDictionary(change => change.Run, change => change.Before.Length);
        var oldPosition = 0;
        var newPosition = 0;
        foreach (var run in paragraph.Runs)
        {
            var oldLength = changes.GetValueOrDefault(run, run.Text.Length);
            if (oldOffset < oldPosition + oldLength)
                return newPosition + Math.Min(oldOffset - oldPosition, run.Text.Length);
            oldPosition += oldLength;
            newPosition += run.Text.Length;
        }
        return newPosition;
    }
}
