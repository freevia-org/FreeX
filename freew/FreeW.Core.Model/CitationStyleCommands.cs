namespace FreeW.Core.Model;

/// <summary>
/// Applies a citation style to the document, refreshing existing native citation fields and an existing
/// generated bibliography as one undoable edit. A style change never inserts a bibliography when the
/// document did not already contain one.
/// </summary>
public sealed class ApplyCitationStyleCommand(CitationStyle style) : IDocumentCommand
{
    private CitationStyle _previousStyle;
    private List<(Run Run, string Text)>? _previousCitationResults;
    private List<Block>? _previousBlocks;
    private bool _initialized;
    private bool _applied;

    public string Label => "Apply Citation Style";

    public int EstimatedBytes => 512
        + ((_previousCitationResults?.Count ?? 0) * 64)
        + ((_previousBlocks?.Count ?? 0) * IntPtr.Size);

    public void Apply(IDocumentCommandContext context)
    {
        if (_applied)
            return;

        var document = context.Document;
        if (!_initialized)
        {
            _previousStyle = document.BibliographyStyle;
            _previousCitationResults = EnumerateRuns(document)
                .Where(run => run.ComplexField is { Keyword: "CITATION" or "BIBLIOGRAPHY", IsLocked: false })
                .Select(run => (run, run.Text))
                .ToList();
            _previousBlocks = [.. document.Blocks];
            _initialized = true;
        }

        document.BibliographyStyle = style;
        foreach (var run in EnumerateRuns(document))
        {
            if (run.ComplexField is not { Keyword: "CITATION" or "BIBLIOGRAPHY", IsLocked: false } field)
                continue;
            run.Text = field.Keyword switch
            {
                "CITATION" => Citations.ResolveCitationField(document, field, run.Text),
                "BIBLIOGRAPHY" => Citations.ResolveBibliographyField(document, field, run.Text),
                _ => run.Text
            };
        }

        RefreshExistingBibliography(document);
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied || _previousCitationResults is null || _previousBlocks is null)
            return;

        var document = context.Document;
        document.BibliographyStyle = _previousStyle;
        foreach (var (run, text) in _previousCitationResults)
            run.Text = text;

        document.Blocks.Clear();
        document.Blocks.AddRange(_previousBlocks);

        _applied = false;
    }

    private void RefreshExistingBibliography(TextDocument document)
    {
        var groups = document.Blocks.Select((block, index) => (Paragraph: block as Paragraph, Index: index))
            .Where(item => item.Paragraph?.SpanningFieldOwner?.Keyword == "BIBLIOGRAPHY")
            .GroupBy(item => item.Paragraph!.SpanningFieldOwner!,
                (IEqualityComparer<ComplexField>)ReferenceEqualityComparer.Instance)
            .OrderByDescending(group => group.Min(item => item.Index)).ToArray();
        foreach (var group in groups)
        {
            var owner = group.Key;
            if (!Citations.TryBuildBibliographyField(document, owner, out var generated, style))
                continue;
            var members = group.OrderBy(item => item.Index).ToArray();
            // Never replace intervening content or combine independently owned fields.
            if (members[^1].Index - members[0].Index + 1 != members.Length)
                continue;
            var start = members[0].Index;
            var hasHeading = start > 0 && document.Blocks[start - 1] is Paragraph heading
                && heading.StyleId == Citations.HeadingStyleId
                && ReferenceEquals(heading.BlockContentControl, members[0].Paragraph!.BlockContentControl);
            var control = members[0].Paragraph!.BlockContentControl;
            var replacement = generated.Skip(hasHeading ? 0 : 1).ToArray();
            foreach (var paragraph in replacement)
            {
                if (!hasHeading)
                {
                    paragraph.StyleId = members[0].Paragraph!.StyleId;
                    paragraph.Formatting = members[0].Paragraph!.Formatting;
                }
                if (paragraph.SpanningFieldOwner is not null)
                    paragraph.SpanningFieldOwner = owner;
                if (paragraph.SpanningFieldStart is not null)
                    paragraph.SpanningFieldStart = owner;
                foreach (var run in paragraph.Runs)
                    if (run.ComplexField?.Keyword == "BIBLIOGRAPHY")
                        run.ComplexField = owner;
                paragraph.BlockContentControl = control;
            }
            var insertAt = hasHeading ? start - 1 : start;
            document.Blocks.RemoveRange(insertAt, members.Length + (hasHeading ? 1 : 0));
            document.Blocks.InsertRange(insertAt, replacement);
        }
        if (groups.Length > 0)
            Citations.EnsureStyles(document);

        // Legacy styled bibliographies have no native field owner.
        if (groups.Length != 0 || !document.Blocks.Any(Citations.IsBibliographyParagraph)
            || document.Blocks.OfType<Paragraph>().Any(p => p.Runs.Any(r => r.ComplexField?.Keyword == "BIBLIOGRAPHY")))
            return;
        var insert = document.Blocks.FindIndex(Citations.IsBibliographyParagraph);
        RemoveBibliography(document);
        Citations.EnsureStyles(document);
        var legacyControl = BlockContentControl.BibliographyRegion();
        foreach (var paragraph in Citations.BuildBibliography(document, style))
        {
            paragraph.BlockContentControl = legacyControl;
            document.Blocks.Insert(insert++, paragraph);
        }
    }

    private static void RemoveBibliography(TextDocument document)
    {
        for (var index = document.Blocks.Count - 1; index >= 0; index--)
            if (Citations.IsBibliographyParagraph(document.Blocks[index]))
                document.Blocks.RemoveAt(index);
    }

    private static IEnumerable<Run> EnumerateRuns(TextDocument document)
    {
        var seen = new HashSet<Run>(ReferenceEqualityComparer.Instance);
        foreach (var story in DocumentFieldStories.Enumerate(document))
            foreach (var run in story.Paragraph.Runs)
                if (seen.Add(run))
                    yield return run;
    }
}
