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
    private List<(int Index, Block Block)>? _previousBibliography;
    private bool _initialized;
    private bool _applied;

    public string Label => "Apply Citation Style";

    public int EstimatedBytes => 512
        + ((_previousCitationResults?.Count ?? 0) * 64)
        + ((_previousBibliography?.Count ?? 0) * 256);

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
            _previousBibliography = document.Blocks
                .Select((block, index) => (index, block))
                .Where(item => Citations.IsBibliographyParagraph(item.block))
                .Select(item => (item.index, item.block))
                .ToList();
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
        if (!_applied || _previousCitationResults is null || _previousBibliography is null)
            return;

        var document = context.Document;
        document.BibliographyStyle = _previousStyle;
        foreach (var (run, text) in _previousCitationResults)
            run.Text = text;

        RemoveBibliography(document);
        foreach (var (index, block) in _previousBibliography.OrderBy(item => item.Index))
            document.Blocks.Insert(Math.Clamp(index, 0, document.Blocks.Count), block);

        _applied = false;
    }

    private void RefreshExistingBibliography(TextDocument document)
    {
        if (_previousBibliography is not { Count: > 0 })
            return;

        var owners = _previousBibliography
            .SelectMany(item => item.Block is Paragraph paragraph
                ? paragraph.Runs.Select(run => run.ComplexField).Append(paragraph.SpanningFieldOwner)
                : Enumerable.Empty<ComplexField?>())
            .Where(field => field?.Keyword == "BIBLIOGRAPHY")
            .OfType<ComplexField>()
            .Distinct<ComplexField>(ReferenceEqualityComparer.Instance)
            .ToArray();
        // A single replacement cannot safely represent multiple independently owned fields.
        if (owners.Length > 1)
            return;

        IReadOnlyList<Paragraph> paragraphs;
        if (owners.Length == 1)
        {
            if (!Citations.TryBuildBibliographyField(document, owners[0], out paragraphs, style))
                return;
            foreach (var paragraph in paragraphs)
            {
                if (paragraph.SpanningFieldOwner is not null)
                    paragraph.SpanningFieldOwner = owners[0];
                if (paragraph.SpanningFieldStart is not null)
                    paragraph.SpanningFieldStart = owners[0];
                foreach (var run in paragraph.Runs)
                    if (run.ComplexField?.Keyword == "BIBLIOGRAPHY")
                        run.ComplexField = owners[0];
            }
        }
        else
            paragraphs = Citations.BuildBibliography(document, style);

        var insertAt = document.Blocks
            .Select((block, index) => (block, index))
            .Where(item => Citations.IsBibliographyParagraph(item.block))
            .Select(item => item.index)
            .DefaultIfEmpty(document.Blocks.Count)
            .Min();

        RemoveBibliography(document);
        Citations.EnsureStyles(document);
        var control = BlockContentControl.BibliographyRegion();
        foreach (var paragraph in paragraphs)
        {
            paragraph.BlockContentControl = control;
            document.Blocks.Insert(Math.Clamp(insertAt++, 0, document.Blocks.Count), paragraph);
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
