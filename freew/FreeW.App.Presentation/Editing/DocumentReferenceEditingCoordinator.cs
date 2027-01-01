using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

public readonly record struct DocumentReferenceEditResult(
    bool Applied,
    int HostBlockIndex,
    int InsertedBlockIndex,
    int TextOffset = -1);

public readonly record struct DocumentReferenceRegionEditResult(
    bool Applied,
    int InsertIndex,
    int DeletedCount,
    int InsertedCount);

public readonly record struct DocumentGeneratedReferenceEditResult(
    DocumentReferenceRegionEditResult Region,
    DocumentTextPosition Caret)
{
    public bool Applied => Region.Applied;
}

public readonly record struct DocumentReferenceTextEditResult(
    bool Applied,
    int HostBlockIndex,
    int TextOffset,
    int NoteId);

public sealed record DocumentReferenceBlockPageResolution(
    Func<int, int?>? PageNumberAtBlock,
    int? PageCount = null);

public readonly record struct DocumentFieldCodeToggleResult(
    bool Applied,
    bool ShowCodes,
    int FieldCount);

public readonly record struct DocumentFieldUpdateResult(
    int UpdatedFieldCount,
    int RefreshedGeneratedRegionCount);

public readonly record struct DocumentComplexFieldTarget(
    ComplexField Field,
    string? ResultText = null);

public readonly record struct DocumentComplexFieldEditResult(
    bool Applied,
    int TargetedFieldCount,
    int UpdatedFieldCount);

/// <summary>
/// Outcome of <see cref="DocumentReferenceEditingCoordinator.TrySetBookmark"/>. Word enforces unique
/// bookmark names within a document, so a name already used by a different paragraph is rejected rather
/// than silently creating a second bookmark instance sharing that name (which would make the Bookmark
/// Manager's Delete-by-selection ambiguous — see <see cref="Bookmarks.RemoveBookmarkAt"/>).
/// </summary>
public enum BookmarkInsertOutcome
{
    /// <summary>The bookmark was applied to the target paragraph.</summary>
    Applied,

    /// <summary>The name was empty/whitespace, or the target block was not an editable paragraph.</summary>
    Invalid,

    /// <summary>A different paragraph already carries this exact name; nothing was changed.</summary>
    DuplicateName,
}

/// <summary>
/// Owns portable field transitions, recomputation, generated-reference replacement, and insertion.
/// Renderers retain native target extraction, focus, and projection of the resulting model position.
/// </summary>
public sealed class DocumentReferenceEditingCoordinator
{
    private const string InsertBibliographyUndoLabel = "Insert Bibliography";
    private const string UpdateBibliographyUndoLabel = "Update Bibliography";
    private const string InsertIndexUndoLabel = "Insert Index";
    private const string UpdateIndexUndoLabel = "Update Index";
    private const string InsertTableOfFiguresUndoLabel = "Insert Table of Figures";
    private const string UpdateTableOfFiguresUndoLabel = "Update Table of Figures";
    private const string InsertTableOfAuthoritiesUndoLabel = "Insert Table of Authorities";
    private const string UpdateTableOfAuthoritiesUndoLabel = "Update Table of Authorities";

    private readonly DocumentEditingSession _session;

    internal DocumentReferenceEditingCoordinator(DocumentEditingSession session) => _session = session;

    public bool EditCitation(ComplexField field, IReadOnlyList<CitationFieldOptions> options)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(options);
        if (!CitationFieldEditing.TryRead(field, out var existing) || existing.Count != options.Count)
            return false;
        var updated = field;
        for (var index = 0; index < options.Count; index++)
        {
            if (!CitationFieldEditing.TryUpdate(updated, index, options[index], out updated))
                return false;
        }
        if (ReferenceEquals(updated, field))
            return false;

        var run = DocumentFieldStories.Enumerate(_session.Document)
            .SelectMany(story => story.Paragraph.Runs)
            .FirstOrDefault(candidate => ReferenceEquals(candidate.ComplexField, field));
        if (run is null)
            return false;

        var result = Citations.ResolveCitationField(_session.Document, updated, run.Text);
        _session.SetCitationFieldOptions(run, updated, result);
        return true;
    }

    public Run BuildComplexFieldInsertionRun(
        string instruction,
        string? cachedResult,
        Func<Run, string> liveDisplayResolver,
        TextDocument? evaluationDocument = null,
        int insertionBlockIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instruction);
        return BuildComplexFieldInsertionRun(
            new ComplexField($" {instruction.Trim()} "),
            cachedResult,
            liveDisplayResolver,
            evaluationDocument,
            insertionBlockIndex);
    }

    /// <summary>
    /// Builds the run for a freshly inserted complex field. <paramref name="insertionBlockIndex"/> should
    /// be the caret's current body-block index so position-sensitive keywords (e.g. STYLEREF, which walks
    /// backward from the insertion point for the nearest preceding matching heading) resolve against where
    /// the field is actually being inserted rather than always against the top of the document.
    /// </summary>
    public Run BuildComplexFieldInsertionRun(
        ComplexField field,
        string? cachedResult,
        Func<Run, string> liveDisplayResolver,
        TextDocument? evaluationDocument = null,
        int insertionBlockIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(liveDisplayResolver);

        var run = new Run(cachedResult ?? string.Empty) { ComplexField = field };
        if (cachedResult is not null)
            return run;

        run.Text = ComplexFieldDisplayPlanner.IsPageSectionField(field.Keyword)
            ? ComplexFieldDisplayPlanner.ResolvePageSectionField(field, string.Empty,
                PageSettingsSectionResolver.ResolveSectionIndex(evaluationDocument ?? _session.Document, insertionBlockIndex) + 1, 1)
            : ComplexFieldEngine.CanRecompute(field)
                ? ComplexFieldEngine.Recompute(evaluationDocument ?? _session.Document, insertionBlockIndex, run)
                : liveDisplayResolver(run);
        return run;
    }

    /// <summary>
    /// Alt+F9: toggles field-code display for every field in the document -- both <see cref="ComplexField"/>
    /// fields (matching the per-selection <see cref="ToggleComplexFieldCodes"/>) and <see cref="RunFieldKind"/>
    /// simple fields (PAGE/DATE/TIME/AUTHOR/FILENAME/NUMPAGES/document-property fields from Insert &gt;
    /// Header &amp; Footer &gt; Page Number, Insert &gt; Quick Parts &gt; Date, etc.) -- matching real Word,
    /// which shows <c>{ PAGE }</c>/<c>{ DATE }</c> for a simple field exactly like it shows <c>{ INSTR }</c>
    /// for a complex one.
    /// <para>
    /// Unlike <see cref="ComplexField.ShowCode"/>, a <see cref="RunFieldKind"/> run has no wrapper object to
    /// carry this state, so it lives directly on <see cref="Run.FieldCodeVisible"/> -- mirroring how
    /// <see cref="Run.FieldLocked"/> already carries <see cref="ComplexField.IsLocked"/>'s Ctrl+F11
    /// counterpart the same way. <see cref="DocumentFieldDisplayPlanner.ResolveCode"/> renders the code text
    /// (e.g. <c>{ PAGE }</c>) a renderer shows when the flag is set, mirroring
    /// <see cref="ComplexFieldDisplayPlanner.Build"/>'s brace format for the complex-field form.
    /// </para>
    /// <para>
    /// Word's Alt+F9 flips every field in the document -- both kinds -- to one shared state, so the majority
    /// vote below is taken across the combined set rather than per kind: a document with, say, three complex
    /// fields already showing codes and one simple field still showing its result switches all four to
    /// showing codes together, not the simple field alone.
    /// </para>
    /// </summary>
    public DocumentFieldCodeToggleResult ToggleFieldCodes()
    {
        var runs = DocumentFieldStories.Enumerate(_session.Document)
            .SelectMany(item => item.Paragraph.Runs)
            .ToArray();
        var complexFieldRuns = runs.Where(run => run.ComplexField is not null).ToArray();
        var simpleFieldRuns = runs.Where(run => run.FieldKind != RunFieldKind.None || run.TableFormula is not null || run.CrossReference is not null).ToArray();
        var totalCount = complexFieldRuns.Length + simpleFieldRuns.Length;
        if (totalCount == 0)
            return new DocumentFieldCodeToggleResult(false, false, 0);

        var showingCount = complexFieldRuns.Count(run => run.ComplexField!.ShowCode)
            + simpleFieldRuns.Count(run => run.FieldCodeVisible);
        var showCodes = showingCount * 2 <= totalCount;
        foreach (var run in complexFieldRuns)
            run.ComplexField = run.ComplexField! with { ShowCode = showCodes };
        foreach (var run in simpleFieldRuns)
            run.FieldCodeVisible = showCodes;

        return new DocumentFieldCodeToggleResult(true, showCodes, totalCount);
    }

    public DocumentComplexFieldEditResult ToggleComplexFieldCodes(
        IReadOnlyCollection<ComplexField> fields) =>
        MutateComplexFields(fields, field => field with { ShowCode = !field.ShowCode });

    public DocumentComplexFieldEditResult SetComplexFieldsLocked(
        IReadOnlyCollection<ComplexField> fields,
        bool isLocked) =>
        MutateComplexFields(fields, field => field.WithLock(isLocked));

    public DocumentComplexFieldEditResult UnlinkComplexFields(
        IReadOnlyCollection<DocumentComplexFieldTarget> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var selected = new Dictionary<ComplexField, string?>(ReferenceEqualityComparer.Instance);
        foreach (var field in fields)
            selected[field.Field] = field.ResultText;
        if (selected.Count == 0)
            return new DocumentComplexFieldEditResult(false, 0, 0);

        var targets = ComplexFieldRuns(selected.Keys);
        foreach (var target in targets)
        {
            var field = target.ComplexField!;
            if (selected[field] is { } resultText)
                target.Text = resultText;
            target.ComplexField = null;
        }

        return new DocumentComplexFieldEditResult(
            targets.Count > 0,
            targets.Count,
            targets.Count);
    }

    public DocumentComplexFieldEditResult UpdateComplexFields(
        IReadOnlyCollection<ComplexField> fields,
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory = null,
        string? fileName = null,
        DateTime? evaluatedAt = null,
        TextDocument? evaluationDocument = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var selected = new HashSet<ComplexField>(fields, ReferenceEqualityComparer.Instance);
        if (selected.Count == 0)
            return new DocumentComplexFieldEditResult(false, 0, 0);

        var fieldParagraphs = DocumentFieldStories.Enumerate(_session.Document).ToArray();
        var targetedFieldCount = fieldParagraphs
            .SelectMany(item => item.Paragraph.Runs)
            .Count(run => run.ComplexField is { } field && selected.Contains(field));
        if (targetedFieldCount == 0)
            return new DocumentComplexFieldEditResult(false, 0, 0);

        var updatedFieldCount = UpdateFieldRuns(
            fieldParagraphs,
            run => run.ComplexField is { } field && selected.Contains(field),
            blockPageResolutionFactory,
            fileName,
            evaluatedAt,
            evaluationDocument);
        return new DocumentComplexFieldEditResult(
            true,
            targetedFieldCount,
            updatedFieldCount);
    }

    public bool UpdateSelectedFieldRuns(
        IReadOnlyCollection<Run> fields,
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory = null,
        string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var selected = new HashSet<Run>(fields, ReferenceEqualityComparer.Instance);
        if (selected.Count == 0)
            return false;

        var stories = DocumentFieldStories.Enumerate(_session.Document).ToArray();
        return UpdateFieldRuns(stories, selected.Contains, blockPageResolutionFactory,
            fileName, evaluatedAt: null, evaluationDocument: null) > 0;
    }

    public bool UpdateSelectedTableFormulas(IReadOnlyCollection<TableFormulaField> fields,
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var selected = new HashSet<TableFormulaField>(fields, ReferenceEqualityComparer.Instance);
        if (selected.Count == 0) return false;
        var stories = DocumentFieldStories.Enumerate(_session.Document).ToArray();
        return UpdateFieldRuns(stories, run => run.TableFormula is { } formula && selected.Contains(formula),
            blockPageResolutionFactory, fileName: null, evaluatedAt: null, evaluationDocument: null) > 0;
    }

    public int RefreshGeneratedReferences(
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory,
        Func<Func<int, TableParagraphAddress?, string?>?>? figurePageTextResolverFactory,
        Func<ToaCitationPageAddressResolver?>? authorityPageAddressResolverFactory) =>
        RefreshGeneratedReferenceRegions(blockPageResolutionFactory, null,
            figurePageTextResolverFactory, authorityPageAddressResolverFactory);

    public static bool IsGeneratedReferenceBlock(Block block) =>
        TableOfContents.IsTocParagraph(block) || Citations.IsBibliographyParagraph(block)
        || DocumentIndex.IsIndexParagraph(block) || TableOfFigures.IsTableOfFiguresParagraph(block)
        || TableOfAuthorities.IsTableOfAuthoritiesParagraph(block)
        || block is Paragraph { SpanningFieldOwner.Keyword: "BIBLIOGRAPHY" };

    public DocumentFieldUpdateResult UpdateFields(
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory = null,
        Func<ToaCitationPageResolver?>? authorityPageResolverFactory = null,
        string? fileName = null,
        DateTime? evaluatedAt = null,
        TextDocument? evaluationDocument = null,
        Func<Func<int, TableParagraphAddress?, string?>?>? figurePageTextResolverFactory = null,
        Func<ToaCitationPageAddressResolver?>? authorityPageAddressResolverFactory = null)
    {
        var fieldParagraphs = DocumentFieldStories.Enumerate(_session.Document).ToArray();
        var updatedFieldCount = UpdateFieldRuns(
            fieldParagraphs,
            include: null,
            blockPageResolutionFactory,
            fileName,
            evaluatedAt,
            evaluationDocument);

        var refreshedGeneratedRegionCount = RefreshGeneratedReferenceRegions(
            blockPageResolutionFactory,
            authorityPageResolverFactory,
            figurePageTextResolverFactory,
            authorityPageAddressResolverFactory);
        return new DocumentFieldUpdateResult(updatedFieldCount, refreshedGeneratedRegionCount);
    }

    public DocumentReferenceEditResult InsertTableOfContents(
        int insertionIndex,
        Func<int, string?>? pageTextResolver) =>
        InsertTableOfContents(insertionIndex, () => pageTextResolver);

    public DocumentReferenceEditResult InsertTableOfContents(
        int insertionIndex,
        Func<Func<int, string?>?> pageTextResolverFactory,
        Action? refreshLayout = null,
        int maxStabilizationPasses = 8) =>
        ApplyStabilizedTableOfContentsRegion(
            insertionIndex,
            replaceExisting: false,
            "Insert Table of Contents",
            pageTextResolverFactory,
            refreshLayout,
            maxStabilizationPasses);

    public DocumentReferenceEditResult RefreshTableOfContents(
        Func<int, string?>? pageTextResolver) =>
        RefreshTableOfContents(() => pageTextResolver);

    public DocumentReferenceEditResult RefreshTableOfContents(
        Func<Func<int, string?>?> pageTextResolverFactory,
        Action? refreshLayout = null,
        int maxStabilizationPasses = 8) =>
        ApplyStabilizedTableOfContentsRegion(
            insertionIndex: 0,
            replaceExisting: true,
            "Update Table of Contents",
            pageTextResolverFactory,
            refreshLayout,
            maxStabilizationPasses);

    private DocumentReferenceEditResult ApplyStabilizedTableOfContentsRegion(
        int insertionIndex,
        bool replaceExisting,
        string undoLabel,
        Func<Func<int, string?>?> pageTextResolverFactory,
        Action? refreshLayout,
        int maxStabilizationPasses)
    {
        ArgumentNullException.ThrowIfNull(pageTextResolverFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(undoLabel);
        if (maxStabilizationPasses < 1)
            throw new ArgumentOutOfRangeException(nameof(maxStabilizationPasses));

        TableOfContents.EnsureStyles(_session.Document);
        var existing = GeneratedRegionIndices(TableOfContents.IsTocParagraph);
        var insertAt = replaceExisting && existing.Count > 0
            ? existing[0]
            : Math.Clamp(insertionIndex, 0, _session.Document.Blocks.Count);
        var paragraphs = TableOfContents.Build(_session.Document, pageTextResolverFactory(), insertAt);
        var commands = new List<IDocumentCommand>(existing.Count + paragraphs.Count);
        if (replaceExisting)
        {
            for (var index = existing.Count - 1; index >= 0; index--)
                commands.Add(new DeleteParagraphCommand(existing[index]));
        }
        commands.AddRange(paragraphs.Select((paragraph, offset) =>
            (IDocumentCommand)new InsertParagraphCommand(insertAt + offset, paragraph)));
        if (commands.Count == 0)
            return new DocumentReferenceEditResult(false, -1, insertAt);

        _session.Commands.BeginUndoGroup();
        try
        {
            ExecuteCommands(commands);
            var regionCount = paragraphs.Count;
            var isStable = false;
            for (var pass = 0; pass < maxStabilizationPasses; pass++)
            {
                refreshLayout?.Invoke();
                var stabilized = TableOfContents.Build(_session.Document, pageTextResolverFactory(), insertAt);
                if (TableOfContents.MatchesGeneratedRegionAt(_session.Document, insertAt, stabilized))
                {
                    isStable = true;
                    break;
                }

                ReplaceTableOfContentsRegion(insertAt, regionCount, stabilized);
                regionCount = stabilized.Count;
            }

            if (!isStable)
            {
                refreshLayout?.Invoke();
                var finalCheck = TableOfContents.Build(_session.Document, pageTextResolverFactory(), insertAt);
                if (!TableOfContents.MatchesGeneratedRegionAt(_session.Document, insertAt, finalCheck))
                    throw new InvalidOperationException("Table of Contents pagination did not stabilize.");
            }

            _session.Commands.CommitUndoGroup(undoLabel);
            return new DocumentReferenceEditResult(true, -1, insertAt);
        }
        catch
        {
            if (_session.Commands.IsUndoGroupOpen)
                _session.Commands.RollbackUndoGroup();
            throw;
        }
    }

    private void ReplaceTableOfContentsRegion(
        int insertAt,
        int currentCount,
        IReadOnlyList<Paragraph> paragraphs)
    {
        for (var offset = currentCount - 1; offset >= 0; offset--)
            _session.Commands.Execute(new DeleteParagraphCommand(insertAt + offset));
        for (var offset = 0; offset < paragraphs.Count; offset++)
            _session.Commands.Execute(new InsertParagraphCommand(insertAt + offset, paragraphs[offset]));
    }

    public DocumentReferenceEditResult InsertCaption(
        int caretBlockIndex,
        string labelText,
        string text)
    {
        var normalizedLabel = Captions.NormalizeLabelText(labelText);
        Captions.EnsureStyles(_session.Document);
        var insertAt = Math.Clamp(caretBlockIndex + 1, 0, _session.Document.Blocks.Count);
        var number = Captions.NextCaptionNumber(_session.Document, normalizedLabel, insertAt);
        var caption = Captions.BuildCaption(normalizedLabel, number, text);
        _session.Commands.Execute(new InsertParagraphCommand(insertAt, caption));
        return new DocumentReferenceEditResult(true, -1, insertAt);
    }

    /// <summary>
    /// The paragraph that would receive the hidden <c>_Ref</c> bookmark when this cross-reference is
    /// inserted, so a host can check that it may change it first: null when no bookmark is needed
    /// (<paramref name="needsBookmark"/> false), or when the target paragraph cannot be found.
    /// </summary>
    public Paragraph? CrossReferenceBookmarkOwner(
        int sourceBlockIndex,
        CrossRefType type,
        CrossRefTarget target,
        CrossRefInsertAs insertAs,
        bool hyperlink,
        out bool needsBookmark)
    {
        var document = _session.Document;
        var plan = CrossReferences.PlanInsertion(document, type, target, insertAs, hyperlink, sourceBlockIndex);
        needsBookmark = plan.BookmarkNameToAdd is not null;
        if (!needsBookmark)
            return null;
        return BookmarkOwner(document, plan);
    }

    private static Paragraph? BookmarkOwner(TextDocument document, CrossReferenceInsertionPlan plan)
    {
        if (plan.TargetNoteId is { } noteId && plan.TargetIsFootnote is { } footnote)
            return TextDocumentStoryTraversal.EnumerateBlockParagraphs(document.Blocks,
                    TextDocumentStoryTraversalOptions.IncludeNestedTables
                    | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs)
                .FirstOrDefault(p => p.Runs.Any(r => (footnote ? r.FootnoteId : r.EndnoteId) == noteId));
        return plan.Target.BlockIndex is { } index && index >= 0 && index < document.Blocks.Count
            ? document.Blocks[index] as Paragraph : null;
    }

    public DocumentReferenceEditResult InsertCrossReference(
        int sourceBlockIndex,
        int preferredHostBlockIndex,
        CrossRefType type,
        CrossRefTarget target,
        CrossRefInsertAs insertAs,
        bool hyperlink,
        string? revisionAuthor = null,
        string? revisionDateXml = null,
        int? hostTextOffset = null,
        Paragraph? hostBeforeReplacement = null)
    {
        var plan = CrossReferences.PlanInsertion(
            _session.Document,
            type,
            target,
            insertAs,
            hyperlink,
            sourceBlockIndex);
        if (plan.BookmarkNameToAdd is not null
            && (BookmarkOwner(_session.Document, plan) is not { } owner
                || InsertCrossReferenceCommand.IsParagraphLocked(_session.Document, owner)))
            return new DocumentReferenceEditResult(false, -1, -1);

        var hostBlockIndex = ResolveHostParagraph(preferredHostBlockIndex);
        if (revisionAuthor is not null)
        {
            plan.FieldRun.Revision = RevisionKind.Inserted;
            plan.FieldRun.RevisionAuthor = revisionAuthor;
            plan.FieldRun.RevisionDateXml = revisionDateXml;
        }
        var commands = new List<IDocumentCommand>();
        if (hostBlockIndex < 0)
        {
            hostBlockIndex = _session.Document.Blocks.Count;
            commands.Add(new InsertParagraphCommand(hostBlockIndex, new Paragraph()));
        }
        var insertion = new InsertCrossReferenceCommand(
            hostBlockIndex,
            plan.FieldRun,
            plan.Target.BlockIndex,
            plan.BookmarkNameToAdd,
            plan.TargetRunIndex,
            plan.TargetNoteId,
            plan.TargetIsFootnote,
            plan.TargetTextStartOffset,
            plan.TargetTextEndOffset,
            hostTextOffset,
            hostBeforeReplacement);
        commands.Add(insertion);
        DocumentUndoGroupExecutor.Execute(_session.Commands, commands, "Insert Cross-reference");
        return new DocumentReferenceEditResult(true, hostBlockIndex, -1, insertion.InsertedEndOffset);
    }

    public DocumentGeneratedReferenceEditResult InsertBibliography(DocumentTextPosition caret)
    {
        var plan = BibliographyRegionPlanner.BuildInsertPlan(
            _session.Document,
            ResolveGeneratedReferenceInsertionIndex(caret.BlockIndex),
            _session.Document.BibliographyStyle);
        return ApplyGeneratedReferenceRegion(
            caret,
            plan.DeleteIndicesDescending,
            plan.InsertIndex,
            plan.Paragraphs,
            InsertBibliographyUndoLabel);
    }

    public DocumentGeneratedReferenceEditResult RefreshBibliography(DocumentTextPosition caret)
    {
        var document = _session.Document;
        var owners = BibliographyRegionPlanner.BuildNativeRefreshPlans(document).Select(plan => plan.Owner!).ToArray();
        if (owners.Length > 0)
        {
            var ownsGroup = !_session.Commands.IsUndoGroupOpen;
            if (ownsGroup) _session.Commands.BeginUndoGroup();
            var deleted = 0;
            var inserted = 0;
            var first = document.Blocks.Count;
            try
            {
                foreach (var owner in owners)
                {
                    var nativePlan = BibliographyRegionPlanner.BuildNativeRefreshPlans(document)
                        .First(item => ReferenceEquals(item.Owner, owner));
                    var result = ApplyGeneratedReferenceRegion(caret, nativePlan.DeleteIndicesDescending,
                        nativePlan.InsertIndex, nativePlan.Paragraphs, UpdateBibliographyUndoLabel);
                    if (!result.Applied) continue;
                    caret = result.Caret;
                    deleted += result.Region.DeletedCount;
                    inserted += result.Region.InsertedCount;
                    first = Math.Min(first, result.Region.InsertIndex);
                }
                if (ownsGroup) _session.Commands.CommitUndoGroup("Update Bibliographies");
            }
            catch
            {
                if (ownsGroup && _session.Commands.IsUndoGroupOpen) _session.Commands.RollbackUndoGroup();
                throw;
            }
            return new(new(deleted > 0 || inserted > 0, first, deleted, inserted), caret);
        }
        if (HasNativeBibliography(document))
            return new(new(false, -1, 0, 0), caret);

        var plan = BibliographyRegionPlanner.BuildRefreshPlan(
            document, document.BibliographyStyle);
        return ApplyGeneratedReferenceRegion(
            caret,
            plan.DeleteIndicesDescending,
            plan.InsertIndex,
            plan.Paragraphs,
            UpdateBibliographyUndoLabel);
    }

    private static bool HasNativeBibliography(TextDocument document) => document.Blocks.OfType<Paragraph>()
        .Any(paragraph => paragraph.SpanningFieldOwner?.Keyword == "BIBLIOGRAPHY"
            || paragraph.Runs.Any(run => run.ComplexField?.Keyword == "BIBLIOGRAPHY"));

    public DocumentGeneratedReferenceEditResult InsertIndex(
        DocumentTextPosition caret,
        string? identifier,
        Func<int, IndexPageReferenceAddress?>? pageReferenceOf)
    {
        DocumentIndex.EnsureStyles(_session.Document, identifier);
        var paragraphs = DocumentIndex.Build(
            _session.Document,
            identifier: identifier,
            pageReferenceOf: pageReferenceOf);
        return ApplyGeneratedReferenceRegion(
            caret,
            Array.Empty<int>(),
            ResolveGeneratedReferenceInsertionIndex(caret.BlockIndex),
            paragraphs,
            InsertIndexUndoLabel);
    }

    public DocumentGeneratedReferenceEditResult RefreshIndex(
        DocumentTextPosition caret,
        string? identifier,
        Func<int, IndexPageReferenceAddress?>? pageReferenceOf)
    {
        DocumentIndex.EnsureStyles(_session.Document, identifier);
        var deleteIndices = GeneratedRegionIndices(
            block => DocumentIndex.IsIndexParagraph(block, identifier));
        var insertIndex = deleteIndices.Count > 0
            ? deleteIndices[0]
            : _session.Document.Blocks.Count;
        var paragraphs = DocumentIndex.Build(
            _session.Document,
            identifier: identifier,
            pageReferenceOf: pageReferenceOf);
        return ApplyGeneratedReferenceRegion(
            caret,
            deleteIndices,
            insertIndex,
            paragraphs,
            UpdateIndexUndoLabel);
    }

    public DocumentGeneratedReferenceEditResult InsertTableOfFigures(
        DocumentTextPosition caret,
        string labelText,
        Func<int, TableParagraphAddress?, string?>? pageTextResolver)
    {
        var normalizedLabel = Captions.NormalizeLabelText(labelText);
        TableOfFigures.EnsureStyles(_session.Document, normalizedLabel);
        var insertIndex = ResolveGeneratedReferenceInsertionIndex(caret.BlockIndex);
        var paragraphs = TableOfFigures.BuildWithTableAddresses(
            _session.Document,
            normalizedLabel,
            pageTextResolver,
            insertIndex);
        return ApplyGeneratedReferenceRegion(
            caret,
            Array.Empty<int>(),
            insertIndex,
            paragraphs,
            InsertTableOfFiguresUndoLabel);
    }

    public DocumentGeneratedReferenceEditResult RefreshTableOfFigures(
        DocumentTextPosition caret,
        string labelText,
        Func<int, TableParagraphAddress?, string?>? pageTextResolver)
    {
        var normalizedLabel = Captions.NormalizeLabelText(labelText);
        TableOfFigures.EnsureStyles(_session.Document, normalizedLabel);
        var deleteIndices = GeneratedRegionIndices(
            block => TableOfFigures.IsTableOfFiguresParagraph(block, normalizedLabel));
        var insertIndex = deleteIndices.Count > 0
            ? deleteIndices[0]
            : _session.Document.Blocks.Count;
        var paragraphs = TableOfFigures.BuildWithTableAddresses(
            _session.Document,
            normalizedLabel,
            pageTextResolver,
            insertIndex);
        return ApplyGeneratedReferenceRegion(
            caret,
            deleteIndices,
            insertIndex,
            paragraphs,
            UpdateTableOfFiguresUndoLabel);
    }

    public DocumentGeneratedReferenceEditResult InsertTableOfAuthorities(
        DocumentTextPosition caret,
        ToaOptions options,
        Func<ToaCitationPageAddressResolver?> pageResolverFactory,
        Action? refreshLayout = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pageResolverFactory);
        var plan = TableOfAuthoritiesRegionPlanner.BuildInsertPlanWithTableAddresses(
            _session.Document,
            ResolveGeneratedReferenceInsertionIndex(caret.BlockIndex),
            options,
            pageResolverFactory());
        return ApplyStabilizedTableOfAuthoritiesRegion(
            caret,
            plan,
            pageResolverFactory,
            InsertTableOfAuthoritiesUndoLabel,
            refreshLayout);
    }

    public DocumentGeneratedReferenceEditResult RefreshTableOfAuthorities(
        DocumentTextPosition caret,
        ToaOptions? options,
        Func<ToaCitationPageAddressResolver?> pageResolverFactory,
        Action? refreshLayout = null)
    {
        ArgumentNullException.ThrowIfNull(pageResolverFactory);
        var plan = TableOfAuthoritiesRegionPlanner.BuildRefreshPlanWithTableAddresses(
            _session.Document,
            options,
            pageResolverFactory());
        return ApplyStabilizedTableOfAuthoritiesRegion(
            caret,
            plan,
            pageResolverFactory,
            UpdateTableOfAuthoritiesUndoLabel,
            refreshLayout);
    }

    public DocumentReferenceRegionEditResult InsertGeneratedRegion(
        int insertIndex,
        IReadOnlyList<Paragraph> paragraphs,
        string undoLabel) =>
        ApplyGeneratedRegion(Array.Empty<int>(), insertIndex, paragraphs, undoLabel);

    public bool SetBookmark(int blockIndex, string? name) =>
        TrySetBookmark(blockIndex, name) == BookmarkInsertOutcome.Applied;

    /// <summary>
    /// Names the paragraph at <paramref name="blockIndex"/> as a bookmark target, matching Word's
    /// unique-name rule: when a <em>different</em> paragraph already carries this exact name, the insert
    /// is rejected (<see cref="BookmarkInsertOutcome.DuplicateName"/>) rather than creating a second
    /// instance sharing the name — re-applying the same name to its own current paragraph is not a
    /// duplicate and still succeeds.
    /// </summary>
    public BookmarkInsertOutcome TrySetBookmark(int blockIndex, string? name)
    {
        var normalized = name?.Trim();
        if (string.IsNullOrEmpty(normalized)
            || blockIndex < 0
            || blockIndex >= _session.Document.Blocks.Count
            || _session.Document.Blocks[blockIndex] is not Paragraph)
        {
            return BookmarkInsertOutcome.Invalid;
        }

        var target = (Paragraph)_session.Document.Blocks[blockIndex];
        var isDuplicate = BookmarkNameUsedElsewhere(target, normalized);
        if (isDuplicate)
            return BookmarkInsertOutcome.DuplicateName;

        _session.Commands.Execute(new SetParagraphBookmarkNameCommand(blockIndex, normalized));
        return BookmarkInsertOutcome.Applied;
    }

    public BookmarkInsertOutcome TrySetBookmark(Paragraph target, string? name)
    {
        var normalized = name?.Trim();
        if (string.IsNullOrEmpty(normalized) || !Bookmarks.ContainsParagraph(_session.Document, target))
            return BookmarkInsertOutcome.Invalid;
        if (BookmarkNameUsedElsewhere(target, normalized))
            return BookmarkInsertOutcome.DuplicateName;

        _session.Commands.Execute(new SetParagraphBookmarkNameCommand(target, normalized));
        return BookmarkInsertOutcome.Applied;
    }

    private bool BookmarkNameUsedElsewhere(Paragraph target, string name) =>
        Bookmarks.List(_session.Document).Any(location =>
            string.Equals(location.Name, name, StringComparison.Ordinal)
            && !ReferenceEquals(Bookmarks.ResolveLocation(_session.Document, location), target));

    public BookmarkInsertOutcome TryInsertBookmark(
        Paragraph start, int startOffset, Paragraph end, int endOffset, string? name)
    {
        var normalized = name?.Trim();
        if (string.IsNullOrEmpty(normalized) || !Bookmarks.IsOrderedRange(_session.Document, start, end)
            || startOffset < 0 || startOffset > start.PlainText.Length
            || endOffset < 0 || endOffset > end.PlainText.Length
            || (ReferenceEquals(start, end) && endOffset < startOffset))
            return BookmarkInsertOutcome.Invalid;
        if (BookmarkNameUsedElsewhere(start, normalized))
            return BookmarkInsertOutcome.DuplicateName;
        if (start.BookmarkNames.Contains(normalized, StringComparer.Ordinal))
            return BookmarkInsertOutcome.Applied;

        _session.Commands.Execute(new InsertBookmarkRangeCommand(start, startOffset, end, endOffset, normalized));
        return BookmarkInsertOutcome.Applied;
    }

    public DocumentReferenceTextEditResult InsertNote(
        int blockIndex,
        int textOffset,
        string? text,
        bool footnote)
    {
        var commands = new List<IDocumentCommand>();
        Paragraph paragraph;
        if (blockIndex < 0
            || blockIndex >= _session.Document.Blocks.Count
            || _session.Document.Blocks[blockIndex] is not Paragraph resolved)
        {
            blockIndex = _session.Document.Blocks.Count;
            paragraph = new Paragraph();
            commands.Add(new InsertParagraphCommand(blockIndex, paragraph));
        }
        else
        {
            paragraph = resolved;
        }

        var offset = Math.Clamp(textOffset, 0, paragraph.PlainText.Length);
        var id = footnote
            ? _session.Document.NextFootnoteId()
            : _session.Document.NextEndnoteId();
        var noteCommand = new InsertNoteCommand(
            id,
            footnote,
            text ?? string.Empty,
            blockIndex,
            offset);
        commands.Add(noteCommand);
        DocumentUndoGroupExecutor.Execute(
            _session.Commands,
            commands,
            footnote ? "Insert Footnote" : "Insert Endnote");
        var markerLength = id.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        return new DocumentReferenceTextEditResult(
            true,
            blockIndex,
            noteCommand.EffectiveInsertionOffset + markerLength,
            id);
    }

    public void DeleteNote(int id, bool footnote) =>
        _session.Commands.Execute(new DeleteNoteCommand(id, footnote));

    public void ReplaceNoteContent(
        int id,
        bool footnote,
        IReadOnlyList<Block> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        _session.Commands.Execute(new ReplaceNoteContentCommand(id, footnote, blocks));
    }

    public void ApplyNoteNumberingOptions(FootnoteEndnoteOptionsDialogResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _session.Commands.Execute(new SetNoteNumberingOptionsCommand(
            result.FootnoteFormat,
            result.FootnoteStartAt,
            result.FootnoteRestart,
            result.EndnoteFormat,
            result.EndnoteStartAt,
            result.EndnoteRestart));
    }

    public bool ApplyCitationStyle(CitationStyle style)
    {
        if (_session.Document.BibliographyStyle == style)
            return false;
        _session.Commands.Execute(new ApplyCitationStyleCommand(style));
        return true;
    }

    public RefreshNumericCitationsCommand? RefreshNumericCitations()
    {
        if (_session.Document.BibliographyStyle is not (CitationStyle.Ieee or CitationStyle.Vancouver))
            return null;
        var command = new RefreshNumericCitationsCommand();
        _session.Commands.Execute(command);
        return command;
    }

    public void ReplaceSources(IReadOnlyList<Source> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        _session.Commands.Execute(new ReplaceSourcesCommand(sources));
    }

    public bool ReplaceContentControlRun(int blockIndex, int runIndex, Run updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (blockIndex < 0
            || blockIndex >= _session.Document.Blocks.Count
            || _session.Document.Blocks[blockIndex] is not Paragraph paragraph
            || runIndex < 0
            || runIndex >= paragraph.Runs.Count)
        {
            return false;
        }

        _session.Commands.Execute(new ReplaceContentControlRunCommand(blockIndex, runIndex, updated));
        return true;
    }

    public DocumentReferenceTextEditResult InsertIndexEntry(
        int blockIndex,
        int textOffset,
        IndexMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var markRun = DocumentIndex.MarkRun(mark);
        if (DocumentIndex.MarkedEntry(markRun) is not { MainEntry.Length: > 0 } normalized
            || !TryGetParagraph(blockIndex, out var paragraph)
            || paragraph.Runs.Any(run =>
                DocumentIndex.MarksEquivalent(DocumentIndex.MarkedEntry(run), normalized)))
        {
            return new DocumentReferenceTextEditResult(false, blockIndex, textOffset, 0);
        }

        var offset = Math.Clamp(textOffset, 0, paragraph.PlainText.Length);
        var effectiveOffset = offset;
        _session.Commands.Execute(new ReplaceParagraphRunsCommand(blockIndex, target =>
            effectiveOffset = RevisionEditPlanner.InsertRunAtOffset(target, offset, markRun)));
        return new DocumentReferenceTextEditResult(true, blockIndex, effectiveOffset, 0);
    }

    public int MarkAllIndexEntries(string sourceText, IndexMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var markRun = DocumentIndex.MarkRun(mark);
        if (DocumentIndex.MarkedEntry(markRun) is not { MainEntry.Length: > 0 } normalized)
            return 0;
        var targets = DocumentIndex.MarkAllTargets(_session.Document, sourceText, normalized);
        if (targets.Count == 0)
            return 0;

        DocumentUndoGroupExecutor.Execute(
            _session.Commands,
            targets.Select(target => target.TableParagraph is { } tableParagraph
                ? (IDocumentCommand)new ReplaceTableCellParagraphRunsCommand(
                    target.BlockIndex,
                    tableParagraph,
                    paragraph => RevisionEditPlanner.InsertRunAtOffset(
                        paragraph,
                        target.TextOffset,
                        DocumentIndex.MarkRun(normalized)))
                : new ReplaceParagraphRunsCommand(
                    target.BlockIndex,
                    paragraph => RevisionEditPlanner.InsertRunAtOffset(
                        paragraph,
                        target.TextOffset,
                        DocumentIndex.MarkRun(normalized)))).ToArray(),
            "Mark All Index Entries");
        return targets.Count;
    }

    public DocumentReferenceTextEditResult InsertAuthorityCitation(
        int blockIndex,
        int textOffset,
        Citation citation)
    {
        ArgumentNullException.ThrowIfNull(citation);
        if (citation.LongCitation.Length == 0 || !TryGetParagraph(blockIndex, out var paragraph))
            return new DocumentReferenceTextEditResult(false, blockIndex, textOffset, 0);

        var offset = Math.Clamp(textOffset, 0, paragraph.PlainText.Length);
        var effectiveOffset = offset;
        _session.Commands.Execute(new ReplaceParagraphRunsCommand(blockIndex, target =>
            effectiveOffset = RevisionEditPlanner.InsertRunAtOffset(
                target,
                offset,
                Run.CitationMark(citation))));
        return new DocumentReferenceTextEditResult(true, blockIndex, effectiveOffset, 0);
    }

    public DocumentReferenceRegionEditResult RefreshGeneratedRegion(
        Func<Block, bool> isGeneratedBlock,
        int fallbackInsertIndex,
        IReadOnlyList<Paragraph> paragraphs,
        string undoLabel)
    {
        ArgumentNullException.ThrowIfNull(isGeneratedBlock);
        var deleteIndices = GeneratedRegionIndices(isGeneratedBlock);
        var insertIndex = deleteIndices.Count > 0
            ? deleteIndices[0]
            : fallbackInsertIndex;
        return ApplyGeneratedRegion(deleteIndices, insertIndex, paragraphs, undoLabel);
    }

    public DocumentReferenceRegionEditResult ApplyGeneratedRegion(
        IReadOnlyList<int> deleteIndicesDescending,
        int insertIndex,
        IReadOnlyList<Paragraph> paragraphs,
        string undoLabel)
    {
        ArgumentNullException.ThrowIfNull(deleteIndicesDescending);
        ArgumentNullException.ThrowIfNull(paragraphs);
        ArgumentException.ThrowIfNullOrWhiteSpace(undoLabel);
        var edit = BuildGeneratedRegionEdit(deleteIndicesDescending, insertIndex, paragraphs);
        if (edit.Commands.Count == 0)
            return edit.Result;

        DocumentUndoGroupExecutor.Execute(_session.Commands, edit.Commands, undoLabel);
        return edit.Result;
    }

    public DocumentReferenceRegionEditResult ApplyStabilizedTableOfAuthoritiesRegion(
        TableOfAuthoritiesRegionPlan initialPlan,
        Func<ToaCitationPageAddressResolver?> pageResolverFactory,
        string undoLabel,
        Action? refreshLayout = null,
        int maxStabilizationPasses = 8)
    {
        ArgumentNullException.ThrowIfNull(initialPlan);
        ArgumentNullException.ThrowIfNull(pageResolverFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(undoLabel);
        if (maxStabilizationPasses < 1)
            throw new ArgumentOutOfRangeException(nameof(maxStabilizationPasses));

        var initialEdit = BuildGeneratedRegionEdit(
            initialPlan.DeleteIndicesDescending,
            initialPlan.InsertIndex,
            initialPlan.Paragraphs);
        if (initialEdit.Commands.Count == 0)
            return initialEdit.Result;

        _session.Commands.BeginUndoGroup();
        try
        {
            ExecuteCommands(initialEdit.Commands);
            var finalInsertedCount = initialEdit.Result.InsertedCount;
            var isStable = false;
            for (var pass = 0; pass < maxStabilizationPasses; pass++)
            {
                refreshLayout?.Invoke();
                var stabilized = TableOfAuthoritiesRegionPlanner.BuildRefreshPlanWithTableAddresses(
                    _session.Document,
                    pageResolver: pageResolverFactory());
                if (TableOfAuthoritiesRegionPlanner.MatchesGeneratedRegion(
                        _session.Document,
                        stabilized.Paragraphs))
                {
                    isStable = true;
                    break;
                }

                var stabilizedEdit = BuildGeneratedRegionEdit(
                    stabilized.DeleteIndicesDescending,
                    stabilized.InsertIndex,
                    stabilized.Paragraphs);
                ExecuteCommands(stabilizedEdit.Commands);
                finalInsertedCount = stabilizedEdit.Result.InsertedCount;
            }

            if (!isStable)
            {
                refreshLayout?.Invoke();
                var finalCheck = TableOfAuthoritiesRegionPlanner.BuildRefreshPlanWithTableAddresses(
                    _session.Document,
                    pageResolver: pageResolverFactory());
                if (!TableOfAuthoritiesRegionPlanner.MatchesGeneratedRegion(
                        _session.Document,
                        finalCheck.Paragraphs))
                {
                    throw new InvalidOperationException("Table of Authorities pagination did not stabilize.");
                }
            }

            _session.Commands.CommitUndoGroup(undoLabel);
            return initialEdit.Result with { InsertedCount = finalInsertedCount };
        }
        catch
        {
            if (_session.Commands.IsUndoGroupOpen)
                _session.Commands.RollbackUndoGroup();
            throw;
        }
    }

    private DocumentGeneratedReferenceEditResult ApplyGeneratedReferenceRegion(
        DocumentTextPosition caret,
        IReadOnlyList<int> deleteIndices,
        int insertIndex,
        IReadOnlyList<Paragraph> paragraphs,
        string undoLabel)
    {
        var originalBlockCount = _session.Document.Blocks.Count;
        var region = ApplyGeneratedRegion(deleteIndices, insertIndex, paragraphs, undoLabel);
        return CompleteGeneratedReferenceEdit(caret, originalBlockCount, deleteIndices, region);
    }

    private DocumentGeneratedReferenceEditResult ApplyStabilizedTableOfAuthoritiesRegion(
        DocumentTextPosition caret,
        TableOfAuthoritiesRegionPlan plan,
        Func<ToaCitationPageAddressResolver?> pageResolverFactory,
        string undoLabel,
        Action? refreshLayout)
    {
        var originalBlockCount = _session.Document.Blocks.Count;
        var region = ApplyStabilizedTableOfAuthoritiesRegion(
            plan,
            pageResolverFactory,
            undoLabel,
            refreshLayout);
        return CompleteGeneratedReferenceEdit(
            caret,
            originalBlockCount,
            plan.DeleteIndicesDescending,
            region);
    }

    private DocumentGeneratedReferenceEditResult CompleteGeneratedReferenceEdit(
        DocumentTextPosition caret,
        int originalBlockCount,
        IReadOnlyList<int> deleteIndices,
        DocumentReferenceRegionEditResult region)
    {
        if (!region.Applied)
            return new DocumentGeneratedReferenceEditResult(region, caret);

        var deletes = deleteIndices
            .Where(index => index >= 0 && index < originalBlockCount)
            .Distinct()
            .Order()
            .ToArray();
        var finalBlockCount = originalBlockCount - deletes.Length + region.InsertedCount;
        if (finalBlockCount == 0)
        {
            return new DocumentGeneratedReferenceEditResult(
                region,
                new DocumentTextPosition(-1, 0));
        }

        if (originalBlockCount == 0 || caret.BlockIndex < 0)
        {
            return new DocumentGeneratedReferenceEditResult(
                region,
                new DocumentTextPosition(Math.Clamp(region.InsertIndex, 0, finalBlockCount - 1), 0));
        }

        var originalCaretBlock = Math.Clamp(caret.BlockIndex, 0, originalBlockCount - 1);
        if (deletes.Contains(originalCaretBlock))
        {
            return new DocumentGeneratedReferenceEditResult(
                region,
                new DocumentTextPosition(Math.Clamp(region.InsertIndex, 0, finalBlockCount - 1), 0));
        }

        var targetBlock = originalCaretBlock - deletes.Count(index => index < originalCaretBlock);
        if (region.InsertedCount > 0 && region.InsertIndex <= targetBlock)
            targetBlock += region.InsertedCount;
        targetBlock = Math.Clamp(targetBlock, 0, finalBlockCount - 1);
        return new DocumentGeneratedReferenceEditResult(
            region,
            new DocumentTextPosition(targetBlock, Math.Max(0, caret.Offset)));
    }

    /// <summary>
    /// Model indices of the generated region a refresh targets. The r142 label/identifier parameters
    /// separate regions generated for *different* labels, but a document can legitimately hold two
    /// independent regions sharing one label (a Table of Figures per volume, an index repeated per
    /// part) and <paramref name="isGeneratedBlock"/> matches every one of them indiscriminately -- so
    /// without narrowing, "Update Table of Figures"/"Update Index" deleted them all and reinserted a
    /// single merged region at the first. This scopes the result to the region the first match belongs
    /// to, identified by the spanning field that owns it.
    /// <para>
    /// <see cref="Paragraph.SpanningFieldOwner"/> is the region's real identity: every generated-region
    /// builder (<see cref="DocumentIndex.Build"/>, <see cref="TableOfFigures.Build"/>,
    /// <see cref="TableOfContents.Build"/>, <see cref="TableOfAuthorities"/>, <see cref="Citations"/>)
    /// stamps its paragraphs with one freshly constructed <see cref="ComplexField"/>, so two separately
    /// inserted regions hold two distinct instances even when their instruction text is identical.
    /// DocxReader/DocxWriter round-trip it and DocumentModelCloner preserves it, so the identity
    /// survives save/load rather than living only inside one session.
    /// </para>
    /// <para>
    /// Reference identity is what makes this work where the two obvious structural rules fail.
    /// Contiguity (the rule the TOC path used before it moved onto this one) is wrong because a region
    /// is not necessarily contiguous -- the user can type an ordinary paragraph into the middle of one,
    /// and cutting at that gap strands
    /// every entry past it as undeleted stale text (IndexRefreshRemapsCaretsAcrossSparseGeneratedRegion
    /// pins exactly that shape). Cutting at the next heading-styled paragraph is wrong because an index
    /// reuses its heading style for each letter-group heading inside a single region. Owner identity
    /// spans the gaps and ignores the internal headings, because it does not infer structure at all.
    /// </para>
    /// <para>
    /// Blocks with no owner are absorbed rather than treated as boundaries, for two reasons. A region's
    /// title paragraph is deliberately unowned -- <see cref="TableOfFigures.Build"/>,
    /// <see cref="TableOfContents.Build"/> and <see cref="Citations"/> all start the spanning field at
    /// the paragraph *after* the heading, matching where Word's field actually begins -- so the search
    /// starts at the first owned block and, on finding the next region, backs up over that region's own
    /// unowned title so the title is cut away with the region it introduces rather than left behind.
    /// And when nothing in the match set is owned at all, the whole set is returned: legacy and
    /// hand-built documents carry the styles without the spanning field, and they keep the previous
    /// whole-document behaviour instead of silently refreshing only their first block.
    /// </para>
    /// </summary>
    private IReadOnlyList<int> GeneratedRegionIndices(Func<Block, bool> isGeneratedBlock)
    {
        ArgumentNullException.ThrowIfNull(isGeneratedBlock);
        var blocks = _session.Document.Blocks;
        var matched = blocks
            .Select((block, index) => (block, index))
            .Where(item => isGeneratedBlock(item.block))
            .Select(item => item.index)
            .ToArray();

        var first = Array.FindIndex(matched, blockIndex => RegionOwner(blocks[blockIndex]) is not null);
        if (first < 0)
            return matched;

        var owner = RegionOwner(blocks[matched[first]]);
        for (var position = first + 1; position < matched.Length; position++)
        {
            var next = RegionOwner(blocks[matched[position]]);
            if (next is null || ReferenceEquals(next, owner))
                continue;

            var cut = position;
            while (cut > first + 1 && RegionOwner(blocks[matched[cut - 1]]) is null)
                cut--;
            return matched[..cut];
        }

        return matched;
    }

    private static ComplexField? RegionOwner(Block block) =>
        block is Paragraph paragraph ? paragraph.SpanningFieldOwner : null;

    /// <summary>
    /// The index of the first block matching <paramref name="isGeneratedBlock"/>, or
    /// <paramref name="fallbackIndex"/> when the document has no such block — the same insert-index rule
    /// <see cref="RefreshGeneratedRegion"/> applies, exposed so a caller can build the replacement
    /// paragraphs against the section that region sits in before the edit is planned.
    /// </summary>
    private static int FirstIndexOrFallback(
        TextDocument document,
        Func<Block, bool> isGeneratedBlock,
        int fallbackIndex)
    {
        for (var index = 0; index < document.Blocks.Count; index++)
            if (isGeneratedBlock(document.Blocks[index]))
                return index;

        return fallbackIndex;
    }

    private int ResolveGeneratedReferenceInsertionIndex(int caretBlockIndex) =>
        caretBlockIndex < 0 || caretBlockIndex > _session.Document.Blocks.Count
            ? _session.Document.Blocks.Count
            : caretBlockIndex;

    private GeneratedRegionEdit BuildGeneratedRegionEdit(
        IReadOnlyList<int> deleteIndicesDescending,
        int insertIndex,
        IReadOnlyList<Paragraph> paragraphs)
    {
        var deletes = deleteIndicesDescending
            .Where(index => index >= 0 && index < _session.Document.Blocks.Count)
            .Distinct()
            .OrderDescending()
            .ToArray();
        var insertAt = Math.Clamp(
            insertIndex,
            0,
            Math.Max(0, _session.Document.Blocks.Count - deletes.Length));
        var commands = new List<IDocumentCommand>(deletes.Length + paragraphs.Count);
        commands.AddRange(deletes.Select(index => (IDocumentCommand)new DeleteParagraphCommand(index)));
        commands.AddRange(paragraphs.Select((paragraph, offset) =>
            (IDocumentCommand)new InsertParagraphCommand(insertAt + offset, paragraph)));
        return new GeneratedRegionEdit(
            new DocumentReferenceRegionEditResult(
                commands.Count > 0,
                insertAt,
                deletes.Length,
                paragraphs.Count),
            commands);
    }

    private void ExecuteCommands(IReadOnlyList<IDocumentCommand> commands)
    {
        foreach (var command in commands)
            _session.Commands.Execute(command);
    }

    private int ResolveHostParagraph(int preferredHostBlockIndex)
    {
        if (preferredHostBlockIndex >= 0
            && preferredHostBlockIndex < _session.Document.Blocks.Count
            && _session.Document.Blocks[preferredHostBlockIndex] is Paragraph)
        {
            return preferredHostBlockIndex;
        }

        for (var index = _session.Document.Blocks.Count - 1; index >= 0; index--)
        {
            if (_session.Document.Blocks[index] is Paragraph)
                return index;
        }
        return -1;
    }

    private bool TryGetParagraph(int blockIndex, out Paragraph paragraph)
    {
        paragraph = null!;
        if (blockIndex < 0
            || blockIndex >= _session.Document.Blocks.Count
            || _session.Document.Blocks[blockIndex] is not Paragraph resolved)
        {
            return false;
        }

        paragraph = resolved;
        return true;
    }

    private DocumentComplexFieldEditResult MutateComplexFields(
        IReadOnlyCollection<ComplexField> fields,
        Func<ComplexField, ComplexField> mutate)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(mutate);
        var targets = ComplexFieldRuns(fields);
        foreach (var target in targets)
            target.ComplexField = mutate(target.ComplexField!);

        return new DocumentComplexFieldEditResult(
            targets.Count > 0,
            targets.Count,
            targets.Count);
    }

    private List<Run> ComplexFieldRuns(IEnumerable<ComplexField> fields)
    {
        var selected = new HashSet<ComplexField>(fields, ReferenceEqualityComparer.Instance);
        return selected.Count == 0
            ? []
            : DocumentFieldStories.Enumerate(_session.Document)
                .SelectMany(item => item.Paragraph.Runs)
                .Where(run => run.ComplexField is { } field && selected.Contains(field))
                .ToList();
    }

    private int UpdateFieldRuns(
        IReadOnlyList<DocumentFieldStoryParagraph> fieldParagraphs,
        Func<Run, bool>? include,
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory,
        string? fileName,
        DateTime? evaluatedAt,
        TextDocument? evaluationDocument)
    {
        var document = _session.Document;
        var fieldDocument = evaluationDocument ?? document;
        var fieldPages = RequiresBlockPageResolution(fieldParagraphs, include)
            ? ResolveBlockPages(blockPageResolutionFactory)
            : null;
        var fieldPageText = BuildPageTextResolver(fieldPages);
        var now = evaluatedAt ?? DateTime.Now;
        var updatedFieldCount = 0;
        Dictionary<Run, (Table Table, int Row, int Column)>? formulaLocations = null;

        foreach (var storyParagraph in fieldParagraphs)
        {
            var blockIndex = storyParagraph.BodyBlockIndex;
            var paragraph = storyParagraph.Paragraph;
            for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
            {
                var run = paragraph.Runs[runIndex];
                if (include is not null && !include(run))
                    continue;

                string resolved;
                var allowEmptyResult = false;
                if (run.TableFormula is { } formula)
                {
                    if (run.FieldLocked)
                        continue;
                    formulaLocations ??= TableFormulaStories.Enumerate(document).ToDictionary(
                        item => item.Run, item => (item.Table, item.Row, item.Column));
                    if (!formulaLocations.TryGetValue(run, out var location))
                        continue;
                    resolved = TableFormulaEvaluator.TryEvaluateDocument(fieldDocument, location.Table,
                        location.Row, location.Column, formula, out var formulaResult) ? formulaResult : run.Text;
                }
                else if (run.CrossReference is { } crossReference)
                {
                    if (run.FieldLocked)
                        continue;
                    resolved = CrossReferences.ResolveField(
                        document,
                        crossReference,
                        run.Text,
                        blockIndex,
                        fieldPages?.PageNumberAtBlock,
                        fieldPageText,
                        sourceRunIndex: runIndex,
                        sourceParagraph: paragraph);
                }
                else if (run.ComplexField is { } complexField)
                {
                    if (complexField.IsLocked || run.FieldLocked)
                        continue;

                    allowEmptyResult = DocumentFieldStories.CanRecomputeComplexField(
                        storyParagraph.StoryKind,
                        complexField);
                    resolved = storyParagraph.StoryKind == DocumentFieldStoryKind.HeaderFooter
                        && complexField.Keyword == "STYLEREF"
                        ? StyleReferencePageResolver.ResolveWithoutPageContext(fieldDocument, complexField, run.Text)
                        : allowEmptyResult && ReferenceEquals(fieldDocument, document)
                        ? ComplexFieldEngine.Recompute(
                            fieldDocument,
                            blockIndex,
                            run,
                            paragraph,
                            runIndex,
                            fieldPages?.PageNumberAtBlock,
                            fieldPageText)
                        : allowEmptyResult
                            ? ComplexFieldEngine.Recompute(
                                fieldDocument,
                                blockIndex,
                                run,
                                fieldPages?.PageNumberAtBlock,
                                fieldPageText)
                            : ComplexFieldDisplayPlanner.ApplyTemporalPicture(
                                complexField,
                                now,
                                (run.Formatting ?? document.DefaultRun).LanguageTag,
                                CultureInfo.CurrentCulture,
                                ResolveLiveFieldResult(
                                    fieldDocument,
                                    ComplexFieldDisplayPlanner.ResolveLiveKind(complexField.Keyword),
                                    run.Text,
                                    blockIndex,
                                    fieldPages,
                                    fieldPageText,
                                    fileName,
                                    now));
                }
                else if (run.FieldKind != RunFieldKind.None)
                {
                    // A locked simple field (Ctrl+F11) must not recompute on F9, mirroring the
                    // complexField.IsLocked gate above -- this is the production F9 path DocumentView.
                    // UpdateFields() drives (via ReferenceEdits.UpdateFields), so without this a locked
                    // DATE/TIME/PAGE/AUTHOR/FILENAME/NUMPAGES field silently recomputed anyway.
                    if (run.FieldLocked)
                        continue;

                    resolved = ResolveLiveFieldResult(
                        fieldDocument,
                        run.FieldKind,
                        run.Text,
                        blockIndex,
                        fieldPages,
                        fieldPageText,
                        fileName,
                        now);
                }
                else
                {
                    continue;
                }

                if ((!allowEmptyResult && resolved.Length == 0)
                    || string.Equals(resolved, run.Text, StringComparison.Ordinal))
                {
                    continue;
                }

                run.Text = resolved;
                updatedFieldCount++;
            }
        }

        return updatedFieldCount;
    }

    private int RefreshGeneratedReferenceRegions(
        Func<DocumentReferenceBlockPageResolution>? blockPageResolutionFactory,
        Func<ToaCitationPageResolver?>? authorityPageResolverFactory,
        Func<Func<int, TableParagraphAddress?, string?>?>? figurePageTextResolverFactory,
        Func<ToaCitationPageAddressResolver?>? authorityPageAddressResolverFactory)
    {
        var document = _session.Document;
        var refreshedCount = 0;

        if (document.Blocks.Any(TableOfContents.IsTocParagraph))
        {
            var pages = ResolveBlockPages(blockPageResolutionFactory);
            if (RefreshTableOfContents(BuildPageTextResolver(pages)).Applied)
                refreshedCount++;
        }

        var bibliographyCount = BibliographyRegionPlanner.BuildNativeRefreshPlans(document).Count;
        if ((HasNativeBibliography(document) || document.Blocks.Any(Citations.IsBibliographyParagraph))
            && RefreshBibliography(new DocumentTextPosition(-1, 0)).Applied)
            refreshedCount += Math.Max(1, bibliographyCount);

        if (document.Blocks.Any(TableOfFigures.IsTableOfFiguresParagraph))
        {
            // A document can hold more than one distinct-label caption table at once (e.g. a Table of
            // Figures AND a Table of Tables), so every distinct label present must be refreshed here, not
            // just the first one encountered -- otherwise Update Fields silently leaves every region past
            // the first stale. ExistingLabelTexts can come back empty for a malformed/legacy region that
            // IsTableOfFiguresParagraph still recognises (e.g. a bare entry-style paragraph with neither a
            // native field nor a heading); fall back to the default Figure label in that case, mirroring
            // the single-label code this replaces.
            var labelTexts = TableOfFigures.ExistingLabelTexts(document);
            if (labelTexts.Count == 0)
                labelTexts = [Captions.FigureLabelText];

            foreach (var labelText in labelTexts)
            {
                TableOfFigures.EnsureStyles(document, labelText);
                // Mirror RefreshGeneratedRegion's own insert-index choice so the rebuilt entries' tab stop
                // is sized from the section the existing region actually lives in. Recomputed fresh for
                // each label since an earlier label's own refresh in this loop can shift block indices.
                var figuresInsertIndex = FirstIndexOrFallback(
                    document,
                    block => TableOfFigures.IsTableOfFiguresParagraph(block, labelText),
                    document.Blocks.Count);
                var paragraphs = figurePageTextResolverFactory is null
                    ? TableOfFigures.Build(
                        document,
                        labelText,
                        BuildPageTextResolver(ResolveBlockPages(blockPageResolutionFactory)),
                        figuresInsertIndex)
                    : TableOfFigures.BuildWithTableAddresses(
                        document,
                        labelText,
                        figurePageTextResolverFactory(),
                        figuresInsertIndex);
                if (RefreshGeneratedRegion(
                        block => TableOfFigures.IsTableOfFiguresParagraph(block, labelText),
                        document.Blocks.Count,
                        paragraphs,
                        "Update Table of Figures").Applied)
                {
                    refreshedCount++;
                }
            }
        }

        if (TableOfAuthoritiesRegionPlanner.ContainsRegion(document))
        {
            var plan = authorityPageAddressResolverFactory is null
                ? TableOfAuthoritiesRegionPlanner.BuildRefreshPlan(
                    document,
                    pageResolver: authorityPageResolverFactory?.Invoke())
                : TableOfAuthoritiesRegionPlanner.BuildRefreshPlanWithTableAddresses(
                    document,
                    pageResolver: authorityPageAddressResolverFactory());
            if (ApplyGeneratedRegion(
                    plan.DeleteIndicesDescending,
                    plan.InsertIndex,
                    plan.Paragraphs,
                    "Update Table of Authorities").Applied)
            {
                refreshedCount++;
            }
        }

        return refreshedCount;
    }

    private Func<int, string?>? BuildPageTextResolver(DocumentReferenceBlockPageResolution? pages) =>
        pages?.PageNumberAtBlock is null
            ? null
            : PageNumberFormatDialogPlanner.BuildBlockPageReferenceResolver(
                _session.Document,
                pages.PageNumberAtBlock);

    private static DocumentReferenceBlockPageResolution? ResolveBlockPages(
        Func<DocumentReferenceBlockPageResolution>? factory) =>
        factory?.Invoke();

    private static bool RequiresBlockPageResolution(
        IReadOnlyList<DocumentFieldStoryParagraph> fieldParagraphs,
        Func<Run, bool>? include = null) =>
        fieldParagraphs
            .SelectMany(item => item.Paragraph.Runs)
            .Where(run => include is null || include(run))
            .Any(run =>
                run.CrossReference?.Kind == CrossRefFieldKind.PageRef
                || run.ComplexField?.Keyword is "PAGE" or "NUMPAGES" or "PAGEREF"
                || run.FieldKind is RunFieldKind.PageNumber or RunFieldKind.NumPages);

    private static string ResolveLiveFieldResult(
        TextDocument document,
        RunFieldKind kind,
        string cached,
        int blockIndex,
        DocumentReferenceBlockPageResolution? pages,
        Func<int, string?>? pageTextAtBlock,
        string? fileName,
        DateTime evaluatedAt)
    {
        return DocumentFieldDisplayPlanner.Resolve(
            kind,
            cached,
            document,
            new DocumentFieldDisplayContext(
                evaluatedAt,
                fileName,
                pageTextAtBlock?.Invoke(blockIndex),
                pages?.PageCount));
    }

    private sealed record GeneratedRegionEdit(
        DocumentReferenceRegionEditResult Result,
        IReadOnlyList<IDocumentCommand> Commands);
}
