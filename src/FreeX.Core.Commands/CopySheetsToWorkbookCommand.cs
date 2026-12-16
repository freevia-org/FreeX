using FreeX.Core.Model;
using FreeX.Core.Formula;

namespace FreeX.Core.Commands;

/// <summary>
/// Copies an ordered sheet selection from a read-only source workbook into the command-context
/// workbook. The destination workbook owns one undo entry for the whole copied group.
/// </summary>
public sealed class CopySheetsToWorkbookCommand : IWorkbookCommand, IWholeWorkbookRecalcCommand, IEstimatesMemory
{
    private readonly Workbook _sourceWorkbook;
    private readonly IReadOnlyList<SheetId> _sourceSheetIds;
    private readonly int _insertBeforeIndex;
    private readonly List<DuplicateSheetCommand> _copies = [];
    private List<(SheetId Id, string Name)>? _sourceSheetSnapshot;
    private List<(SheetId HostSheetId, int PivotIndex, int SourceCacheId)>? _crossSheetPivotCacheBindings;
    private List<(SheetId HostSheetId, int PivotIndex, int SourceCacheId)>? _pivotCacheBindings;
    private Dictionary<int, (SheetId SourceSheetId, PivotCacheModel Cache)>? _crossSheetPivotCacheSnapshots;
    private List<ExternalLinkModel>? _copiedExternalLinks;
    private IReadOnlyDictionary<int, int>? _externalOrdinalMap;
    private ExternalLinkModel? _sourceWorkbookExternalLink;
    private int? _sourceWorkbookExternalOrdinal;
    private bool _sourceWorkbookHasDurablePath;

    public CopySheetsToWorkbookCommand(
        Workbook sourceWorkbook,
        IReadOnlyList<SheetId> sourceSheetIds,
        int insertBeforeIndex)
    {
        ArgumentNullException.ThrowIfNull(sourceWorkbook);
        ArgumentNullException.ThrowIfNull(sourceSheetIds);
        _sourceWorkbook = sourceWorkbook;
        _sourceSheetIds = sourceSheetIds.ToArray();
        _insertBeforeIndex = insertBeforeIndex;
    }

    public string Label => _sourceSheetIds.Count == 1 ? "Copy Sheet to Workbook" : "Copy Sheets to Workbook";

    public IReadOnlyList<SheetId> CopySheetIds => _copies
        .Select(static copy => copy.CopySheetId)
        .Where(static id => id.HasValue)
        .Select(static id => id!.Value)
        .ToArray();

    public int EstimatedBytes
    {
        get
        {
            long total = _copies.Sum(static copy => (long)copy.EstimatedBytes);
            if (_copiedExternalLinks is not null)
            {
                foreach (var link in _copiedExternalLinks)
                {
                    total += 256L + (link.TargetUri?.Length ?? 0) * sizeof(char);
                    total += link.SheetNames.Sum(static name => 24L + name.Length * sizeof(char));
                    total += link.DefinedNames.Sum(static name =>
                        48L + name.Name.Length * sizeof(char) + (name.RefersTo?.Length ?? 0) * sizeof(char));
                    foreach (var sheetData in link.CachedSheetData)
                    {
                        total += 64L + sheetData.Values.Count * 64L;
                        foreach (var value in sheetData.Values.Values)
                        {
                            total += value switch
                            {
                                TextValue text => text.Value.Length * sizeof(char),
                                ErrorValue error => error.Code.Length * sizeof(char),
                                _ => 0
                            };
                        }
                    }
                }
            }

            return total >= int.MaxValue ? int.MaxValue : (int)total;
        }
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var destinationWorkbook = ctx.Workbook;
        if (ReferenceEquals(_sourceWorkbook, destinationWorkbook))
            return new CommandOutcome(false, "Use the in-workbook sheet-copy command for this workbook.");
        if (_insertBeforeIndex < 0 || _insertBeforeIndex > destinationWorkbook.Sheets.Count)
            return new CommandOutcome(false, "Sheet index is out of range.");

        if (_copies.Count == 0)
        {
            _sourceSheetSnapshot = _sourceWorkbook.Sheets
                .Where(sheet => _sourceSheetIds.Contains(sheet.Id))
                .Select(static sheet => (sheet.Id, sheet.Name))
                .ToList();
            if (_sourceSheetSnapshot.Count == 0)
                return CommandGuards.RejectSourceSheetNotFound();

            if (CaptureCrossSheetPivotCacheBindings() is { } pivotOutcome)
                return pivotOutcome;

            for (var index = 0; index < _sourceSheetSnapshot.Count; index++)
            {
                _copies.Add(new DuplicateSheetCommand(
                    _sourceWorkbook,
                    _sourceSheetSnapshot[index].Id,
                    _insertBeforeIndex + index));
            }

            PrepareExternalLinkCopies(destinationWorkbook);
        }
        else if (_sourceSheetSnapshot is null || _copies.Count != _sourceSheetSnapshot.Count)
        {
            return new CommandOutcome(false, "The source sheet selection changed during copy history replay.");
        }

        EnsureExternalLinkCopiesPresent(destinationWorkbook);

        // The source is read-only. Each child is recorded before Apply so a partial throw can
        // still be unwound by this command, including the child that was in progress.
        for (var index = 0; index < _copies.Count; index++)
        {
            var copy = _copies[index];

            CommandOutcome outcome;
            try
            {
                outcome = copy.Apply(ctx);
            }
            catch (Exception ex)
            {
                RevertCopies(ctx);
                _copies.Clear();
                return new CommandOutcome(false, $"{Label}: {ex.Message}");
            }

            if (!outcome.Success)
            {
                RevertCopies(ctx);
                _copies.Clear();
                return outcome;
            }
        }

        try
        {
            RewriteReferencesBetweenCopiedSheets(destinationWorkbook);
        }
        catch (Exception ex)
        {
            RevertCopies(ctx);
            return new CommandOutcome(false, $"{Label}: {ex.Message}");
        }

        return new CommandOutcome(true);
    }

    public void Revert(ICommandContext ctx) => RevertCopies(ctx);

    private void RevertCopies(ICommandContext ctx)
    {
        if (_crossSheetPivotCacheSnapshots is { Count: > 0 })
        {
            foreach (var (_, cache) in _crossSheetPivotCacheSnapshots.Values)
                ctx.Workbook.PivotCaches.Remove(cache);
        }

        for (var index = _copies.Count - 1; index >= 0; index--)
        {
            try
            {
                _copies[index].Revert(ctx);
            }
            catch
            {
                // Continue best-effort rollback of earlier copied sheets.
            }
        }

        if (_copiedExternalLinks is { Count: > 0 })
        {
            var copied = _copiedExternalLinks.ToHashSet(ReferenceEqualityComparer.Instance);
            ctx.Workbook.ExternalLinks.RemoveAll(link => copied.Contains(link));
        }
    }

    private void PrepareExternalLinkCopies(Workbook destinationWorkbook)
    {
        if (_copiedExternalLinks is not null)
            return;

        _copiedExternalLinks = [];
        var sourceLinks = _sourceWorkbook.ExternalLinks;
        var firstDestinationOrdinal = destinationWorkbook.ExternalLinks.Count + 1;
        var ordinalMap = new Dictionary<int, int>(sourceLinks.Count);
        for (var index = 0; index < sourceLinks.Count; index++)
        {
            var clone = CloneExternalLink(sourceLinks[index]);
            _copiedExternalLinks.Add(clone);
            ordinalMap[index + 1] = firstDestinationOrdinal + index;
        }

        _externalOrdinalMap = ordinalMap;

        var sourceWorkbookUri = GetSourceWorkbookUri(_sourceWorkbook.FilePath);
        if (sourceWorkbookUri is null)
        {
            _sourceWorkbookHasDurablePath = false;
            // The source may be an untitled workbook. Its external-link ordinal is only committed
            // if a copied formula actually refers to an omitted source sheet; keep the candidate
            // ordinal available so the rewrite can reject that case without inventing a path.
            _sourceWorkbookExternalOrdinal = firstDestinationOrdinal + _copiedExternalLinks.Count;
            return;
        }
        _sourceWorkbookHasDurablePath = true;

        _sourceWorkbookExternalLink = CreateSourceWorkbookExternalLink(_sourceWorkbook, sourceWorkbookUri);
        for (var index = 0; index < destinationWorkbook.ExternalLinks.Count; index++)
        {
            if (IsSameExternalWorkbook(destinationWorkbook.ExternalLinks[index], _sourceWorkbookExternalLink))
            {
                _sourceWorkbookExternalOrdinal = index + 1;
                _sourceWorkbookExternalLink = null;
                return;
            }
        }

        for (var index = 0; index < _copiedExternalLinks.Count; index++)
        {
            if (IsSameExternalWorkbook(_copiedExternalLinks[index], _sourceWorkbookExternalLink))
            {
                _sourceWorkbookExternalOrdinal = firstDestinationOrdinal + index;
                _sourceWorkbookExternalLink = null;
                return;
            }
        }

        _sourceWorkbookExternalOrdinal = firstDestinationOrdinal + _copiedExternalLinks.Count;
    }

    private void EnsureExternalLinkCopiesPresent(Workbook destinationWorkbook)
    {
        if (_copiedExternalLinks is not { Count: > 0 })
            return;

        var present = destinationWorkbook.ExternalLinks.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var link in _copiedExternalLinks)
        {
            if (present.Add(link))
                destinationWorkbook.ExternalLinks.Add(link);
        }
    }

    private static ExternalLinkModel CloneExternalLink(ExternalLinkModel source)
    {
        var copy = new ExternalLinkModel
        {
            PackagePart = string.Empty,
            TargetUri = source.TargetUri,
            TargetMode = source.TargetMode
        };
        copy.SheetNames.AddRange(source.SheetNames);
        copy.DefinedNames.AddRange(source.DefinedNames.Select(static name => new ExternalDefinedNameModel
        {
            Name = name.Name,
            RefersTo = name.RefersTo,
            SheetId = name.SheetId
        }));
        foreach (var sourceSheet in source.CachedSheetData)
        {
            var cachedSheet = new ExternalCachedSheetModel { SheetId = sourceSheet.SheetId };
            foreach (var (address, value) in sourceSheet.Values)
                cachedSheet.Values[address] = value;
            copy.CachedSheetData.Add(cachedSheet);
        }

        return copy;
    }

    private static string? GetSourceWorkbookUri(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return null;

        try
        {
            var fullPath = Path.GetFullPath(path);
            return new Uri(fullPath).AbsoluteUri;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or UriFormatException)
        {
            return null;
        }
    }

    private static bool IsSameExternalWorkbook(ExternalLinkModel existing, ExternalLinkModel expected)
    {
        if (!SameExternalTarget(existing.TargetUri, expected.TargetUri) ||
            !existing.SheetNames.SequenceEqual(expected.SheetNames, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var expectedName in expected.DefinedNames)
        {
            if (!existing.DefinedNames.Any(candidate =>
                    string.Equals(candidate.Name, expectedName.Name, StringComparison.OrdinalIgnoreCase) &&
                    candidate.SheetId == expectedName.SheetId &&
                    string.Equals(candidate.RefersTo, expectedName.RefersTo, StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameExternalTarget(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        if (Uri.TryCreate(left, UriKind.Absolute, out var leftUri) &&
            Uri.TryCreate(right, UriKind.Absolute, out var rightUri) &&
            leftUri.IsFile && rightUri.IsFile)
        {
            try
            {
                return string.Equals(
                    Path.GetFullPath(leftUri.LocalPath),
                    Path.GetFullPath(rightUri.LocalPath),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static ExternalLinkModel CreateSourceWorkbookExternalLink(Workbook sourceWorkbook, string targetUri)
    {
        var link = new ExternalLinkModel
        {
            PackagePart = string.Empty,
            TargetUri = targetUri,
            TargetMode = "External"
        };
        link.SheetNames.AddRange(sourceWorkbook.Sheets.Select(static sheet => sheet.Name));

        foreach (var (name, range) in sourceWorkbook.NamedRanges)
        {
            link.DefinedNames.Add(new ExternalDefinedNameModel
            {
                Name = name,
                RefersTo = FormatExternalDefinedNameRange(sourceWorkbook, range)
            });
        }

        foreach (var (name, formula) in sourceWorkbook.NamedFormulas)
        {
            link.DefinedNames.Add(new ExternalDefinedNameModel { Name = name, RefersTo = formula });
        }

        foreach (var ((name, scopeSheetId), range) in sourceWorkbook.ScopedNamedRanges)
        {
            var scopeIndex = FindSourceSheetIndex(sourceWorkbook, scopeSheetId);
            if (scopeIndex < 0)
                continue;
            link.DefinedNames.Add(new ExternalDefinedNameModel
            {
                Name = name,
                RefersTo = FormatExternalDefinedNameRange(sourceWorkbook, range),
                SheetId = scopeIndex
            });
        }

        foreach (var ((name, scopeSheetId), formula) in sourceWorkbook.ScopedNamedFormulas)
        {
            var scopeIndex = FindSourceSheetIndex(sourceWorkbook, scopeSheetId);
            if (scopeIndex < 0)
                continue;
            link.DefinedNames.Add(new ExternalDefinedNameModel
            {
                Name = name,
                RefersTo = formula,
                SheetId = scopeIndex
            });
        }

        return link;
    }

    private static int FindSourceSheetIndex(Workbook workbook, SheetId sheetId)
    {
        for (var index = 0; index < workbook.Sheets.Count; index++)
        {
            if (workbook.Sheets[index].Id == sheetId)
                return index;
        }

        return -1;
    }

    private static string FormatExternalDefinedNameRange(Workbook workbook, GridRange range)
    {
        var startSheet = workbook.GetSheet(range.Start.Sheet)
            ?? throw new InvalidOperationException("A source defined name refers to a missing worksheet.");
        var endSheet = workbook.GetSheet(range.End.Sheet)
            ?? throw new InvalidOperationException("A source defined name refers to a missing worksheet.");
        var start = new CellRefNode(
            CellAddress.NumberToColumnName(range.Start.Col),
            range.Start.Row,
            IsColAbsolute: true,
            IsRowAbsolute: true);
        var end = new CellRefNode(
            CellAddress.NumberToColumnName(range.End.Col),
            range.End.Row,
            IsColAbsolute: true,
            IsRowAbsolute: true);
        var reference = new RangeRefNode(
            start,
            end,
            startSheet.Name,
            startSheet.Id == endSheet.Id ? null : endSheet.Name);
        return FormulaSerializer.Serialize(reference);
    }

    private void RewriteReferencesBetweenCopiedSheets(Workbook destinationWorkbook)
    {
        if (_sourceSheetSnapshot is null)
            return;

        var mappings = new List<(SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName)>(_copies.Count);
        for (var index = 0; index < _copies.Count; index++)
        {
            if (_copies[index].CopySheetId is not { } destinationId ||
                destinationWorkbook.GetSheet(destinationId) is not { } destinationSheet)
                throw new InvalidOperationException("A copied worksheet is missing from the destination workbook.");

            var (sourceId, sourceName) = _sourceSheetSnapshot[index];
            mappings.Add((sourceId, sourceName, destinationId, destinationSheet.Name));
        }

        EnsureCrossSheetPivotCacheCopies(destinationWorkbook, mappings);

        var temporaryNames = CreateTemporarySheetNames(mappings);
        var rewriteOperations = new List<((SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName) Mapping, RenameSheetOp Operation)>(mappings.Count * 2);
        for (var index = 0; index < mappings.Count; index++)
            rewriteOperations.Add((mappings[index], new RenameSheetOp(mappings[index].SourceName, temporaryNames[index])));
        for (var index = 0; index < mappings.Count; index++)
            rewriteOperations.Add((mappings[index], new RenameSheetOp(temporaryNames[index], mappings[index].DestinationName)));

        foreach (var mapping in mappings)
        {
            var copiedSheet = destinationWorkbook.GetSheet(mapping.DestinationId)!;
            foreach (var (other, operation) in rewriteOperations)
            {
                foreach (var address in copiedSheet.EnumerateFormulaCells())
                {
                    var cell = copiedSheet.GetCell(address);
                    if (cell?.FormulaText is not { } formula)
                        continue;
                    var rewritten = FormulaRewriter.Rewrite(formula, operation, copiedSheet.Name);
                    if (rewritten is not null && rewritten != formula)
                        RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(cell, rewritten);
                }

                var conditionalFormatSnapshot = new Dictionary<Guid, string?>();
                var thresholdSnapshot = new Dictionary<(Guid Id, int Slot), string?>();
                var validationSnapshot = new Dictionary<(Guid Id, int Slot), string?>();
                RowColumnShiftHelpers.RewriteRuleFormulas(
                    copiedSheet,
                    operation,
                    conditionalFormatSnapshot,
                    thresholdSnapshot,
                    validationSnapshot);
                if (conditionalFormatSnapshot.Count > 0 || thresholdSnapshot.Count > 0)
                    copiedSheet.ConditionalFormats.NotifyRulesChanged();

                DuplicateSheetDrawingCloner.RewriteSheetQualifiedReferences(copiedSheet, operation, copiedSheet.Name);

                foreach (var address in copiedSheet.Hyperlinks.Keys.ToList())
                {
                    var linkType = copiedSheet.HyperlinkMetadata.TryGetValue(address, out var metadata)
                        ? metadata.LinkType
                        : HyperlinkTargetKind.ExistingFileOrWebPage;
                    if (linkType != HyperlinkTargetKind.PlaceInThisDocument)
                        continue;

                    var target = copiedSheet.Hyperlinks[address];
                    var rewrittenTarget = FormulaRewriter.Rewrite(target, operation, copiedSheet.Name);
                    if (rewrittenTarget is not null && rewrittenTarget != target)
                        copiedSheet.Hyperlinks[address] = rewrittenTarget;
                }

                foreach (var (address, metadata) in copiedSheet.HyperlinkMetadata.ToList())
                {
                    if (metadata.LinkType != HyperlinkTargetKind.PlaceInThisDocument)
                        continue;

                    var rewrittenBookmark = FormulaRewriter.Rewrite(metadata.Bookmark, operation, copiedSheet.Name);
                    if (rewrittenBookmark is not null && rewrittenBookmark != metadata.Bookmark)
                        copiedSheet.HyperlinkMetadata[address] = metadata with { Bookmark = rewrittenBookmark };
                }

                foreach (var control in copiedSheet.FormControls)
                {
                    if (control.LinkedCell is { } linkedCell && FormulaRewriter.Rewrite(linkedCell, operation, copiedSheet.Name) is { } newLinkedCell)
                        control.LinkedCell = newLinkedCell;
                    if (control.ListFillRange is { } listFillRange && FormulaRewriter.Rewrite(listFillRange, operation, copiedSheet.Name) is { } newListFillRange)
                        control.ListFillRange = newListFillRange;
                }

                foreach (var table in copiedSheet.StructuredTables)
                {
                    for (var columnIndex = 0; columnIndex < table.Columns.Count; columnIndex++)
                    {
                        var column = table.Columns[columnIndex];
                        var calculated = RewriteFormula(column.CalculatedColumnFormula, operation, copiedSheet.Name);
                        var totals = RewriteFormula(column.TotalsRowFormula, operation, copiedSheet.Name);
                        if (calculated != column.CalculatedColumnFormula || totals != column.TotalsRowFormula)
                            table.Columns[columnIndex] = column with { CalculatedColumnFormula = calculated, TotalsRowFormula = totals };
                    }
                }

                RewriteScopedNames(destinationWorkbook, copiedSheet.Id, other, operation, copiedSheet.Name);
            }

            foreach (var other in mappings)
            {
                foreach (var chart in copiedSheet.Charts)
                {
                    if (chart.DataRange.Start.Sheet == other.SourceId)
                        chart.DataRange = RemapRange(chart.DataRange, other.SourceId, other.DestinationId);
                }

                foreach (var pivot in copiedSheet.PivotTables)
                {
                    if (pivot.SourceRange.Start.Sheet == other.SourceId)
                        pivot.SourceRange = RemapRange(pivot.SourceRange, other.SourceId, other.DestinationId);
                }

                foreach (var picture in copiedSheet.Pictures)
                {
                    if (picture.LinkedSourceRange is { } linkedRange && linkedRange.Start.Sheet == other.SourceId)
                        picture.LinkedSourceRange = RemapRange(linkedRange, other.SourceId, other.DestinationId);
                }

                foreach (var sparkline in copiedSheet.Sparklines)
                {
                    if (sparkline.DataRange.Start.Sheet == other.SourceId)
                        sparkline.DataRange = RemapRange(sparkline.DataRange, other.SourceId, other.DestinationId);
                    if (sparkline.DateAxisRange is { } dateAxisRange && dateAxisRange.Start.Sheet == other.SourceId)
                        sparkline.DateAxisRange = RemapRange(dateAxisRange, other.SourceId, other.DestinationId);
                }
            }

            EnsureCopiedObjectsDoNotReferenceUncopiedSourceSheets(copiedSheet, mappings);

            var externalized = RewriteExternalSourceReferences(
                destinationWorkbook,
                copiedSheet,
                mapping,
                mappings);
            if (externalized)
            {
                if (!_sourceWorkbookHasDurablePath)
                {
                    throw new InvalidOperationException(
                        "Copying formulas that reference other source-workbook sheets requires the source workbook to be saved first.");
                }

                if (_sourceWorkbookExternalLink is not null &&
                    _copiedExternalLinks is not null &&
                    !_copiedExternalLinks.Contains(_sourceWorkbookExternalLink, ReferenceEqualityComparer.Instance))
                    _copiedExternalLinks.Add(_sourceWorkbookExternalLink);
                if (_sourceWorkbookExternalLink is not null &&
                    !destinationWorkbook.ExternalLinks.Contains(_sourceWorkbookExternalLink, ReferenceEqualityComparer.Instance))
                    destinationWorkbook.ExternalLinks.Add(_sourceWorkbookExternalLink);
            }

            if (_externalOrdinalMap is { Count: > 0 })
                RewriteExternalLinkOrdinals(destinationWorkbook, copiedSheet, _externalOrdinalMap);
        }
    }

    private bool RewriteExternalSourceReferences(
        Workbook destinationWorkbook,
        Sheet copiedSheet,
        (SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName) mapping,
        IReadOnlyList<(SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName)> mappings)
    {
        if (_sourceWorkbookExternalOrdinal is not { } externalOrdinal)
            return false;

        var selectedSourceSheets = mappings.Select(static item => item.SourceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sheetQualifiers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sourceSheet in _sourceWorkbook.Sheets)
        {
            if (!selectedSourceSheets.Contains(sourceSheet.Name))
                sheetQualifiers[sourceSheet.Name] = $"[{externalOrdinal}]{sourceSheet.Name}";
        }

        var copiedSheetNames = mappings.ToDictionary(
            static item => item.DestinationName,
            static item => item.SourceName,
            StringComparer.OrdinalIgnoreCase);
        var globalNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var copiedScopedNames = destinationWorkbook.ScopedNamedRanges.Keys
            .Where(key => key.Sheet == copiedSheet.Id)
            .Select(static key => key.Name)
            .Concat(destinationWorkbook.ScopedNamedFormulas.Keys
                .Where(key => key.Sheet == copiedSheet.Id)
                .Select(static key => key.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _sourceWorkbook.NamedRanges.Keys.Concat(_sourceWorkbook.NamedFormulas.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!copiedScopedNames.Contains(name))
                globalNames[name] = $"[{externalOrdinal}]!{name}";
        }

        var scopedNameQualifiers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _sourceWorkbook.ScopedNamedRanges.Keys
                     .Where(key => key.Sheet == mapping.SourceId)
                     .Where(key => !destinationWorkbook.ScopedNamedRanges.ContainsKey((key.Name, copiedSheet.Id)) &&
                                   !destinationWorkbook.ScopedNamedFormulas.ContainsKey((key.Name, copiedSheet.Id)))
                     .Select(static key => key.Name)
                     .Concat(_sourceWorkbook.ScopedNamedFormulas.Keys
                         .Where(key => key.Sheet == mapping.SourceId)
                         .Where(key => !destinationWorkbook.ScopedNamedRanges.ContainsKey((key.Name, copiedSheet.Id)) &&
                                       !destinationWorkbook.ScopedNamedFormulas.ContainsKey((key.Name, copiedSheet.Id)))
                         .Select(static key => key.Name))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            scopedNameQualifiers[name] = $"[{externalOrdinal}]{mapping.SourceName}";
        }

        var operation = new ExternalizeLocalSheetReferencesOp(
            sheetQualifiers,
            globalNames,
            scopedNameQualifiers,
            copiedSheetNames,
            _sourceWorkbook.Sheets.Select(static sheet => sheet.Name).ToArray(),
            selectedSourceSheets,
            externalOrdinal);

        var changed = RewriteFormulaReferences(destinationWorkbook, copiedSheet, operation);
        if (changed && !_sourceWorkbookHasDurablePath)
            throw new InvalidOperationException(
                "Copying formulas that reference other source-workbook sheets requires the source workbook to be saved first.");

        return changed;
    }

    private void EnsureCopiedObjectsDoNotReferenceUncopiedSourceSheets(
        Sheet copiedSheet,
        IReadOnlyList<(SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName)> mappings)
    {
        var selectedSourceSheets = mappings.Select(static mapping => mapping.SourceId).ToHashSet();
        bool IsUncopiedSourceSheet(SheetId sheetId) =>
            _sourceWorkbook.GetSheet(sheetId) is not null && !selectedSourceSheets.Contains(sheetId);

        bool IncludesUncopiedSourceSheet(GridRange range) =>
            IsUncopiedSourceSheet(range.Start.Sheet) || IsUncopiedSourceSheet(range.End.Sheet);

        foreach (var chart in copiedSheet.Charts)
        {
            if (IncludesUncopiedSourceSheet(chart.DataRange) ||
                chart.PivotSourceSheetName is { } pivotSourceSheetName &&
                _sourceWorkbook.GetSheet(pivotSourceSheetName) is { } pivotSourceSheet &&
                !selectedSourceSheets.Contains(pivotSourceSheet.Id))
            {
                throw new InvalidOperationException(
                    "Copy the worksheet used as a chart data source or PivotChart source in the same operation before copying this chart.");
            }
        }

        foreach (var picture in copiedSheet.Pictures)
        {
            if (picture.LinkedSourceRange is { } linkedRange && IncludesUncopiedSourceSheet(linkedRange) ||
                picture.LinkedSourceSheetName is { } linkedSheetName &&
                _sourceWorkbook.GetSheet(linkedSheetName) is { } linkedSourceSheet &&
                !selectedSourceSheets.Contains(linkedSourceSheet.Id))
            {
                throw new InvalidOperationException(
                    "Copy the worksheet used by a linked picture source in the same operation before copying this picture.");
            }
        }

        foreach (var sparkline in copiedSheet.Sparklines)
        {
            if (IncludesUncopiedSourceSheet(sparkline.DataRange) ||
                sparkline.DateAxisRange is { } dateAxisRange && IncludesUncopiedSourceSheet(dateAxisRange))
            {
                throw new InvalidOperationException(
                    "Copy the worksheet used by a sparkline source in the same operation before copying this sparkline.");
            }
        }
    }

    private static void RewriteExternalLinkOrdinals(
        Workbook workbook,
        Sheet copiedSheet,
        IReadOnlyDictionary<int, int> ordinalMap)
    {
        var operation = new RemapExternalWorkbookOrdinalsOp(ordinalMap);
        RewriteFormulaReferences(workbook, copiedSheet, operation);
    }

    private static bool RewriteFormulaReferences(
        Workbook workbook,
        Sheet copiedSheet,
        RewriteOperation operation)
    {
        var changed = false;
        foreach (var address in copiedSheet.EnumerateFormulaCells())
        {
            var cell = copiedSheet.GetCell(address);
            if (cell?.FormulaText is not { } formula)
                continue;
            var rewritten = FormulaRewriter.Rewrite(formula, operation, copiedSheet.Name);
            if (rewritten is not null && rewritten != formula)
            {
                RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(cell, rewritten);
                changed = true;
            }
        }

        var conditionalFormatSnapshot = new Dictionary<Guid, string?>();
        var thresholdSnapshot = new Dictionary<(Guid Id, int Slot), string?>();
        var validationSnapshot = new Dictionary<(Guid Id, int Slot), string?>();
        RowColumnShiftHelpers.RewriteRuleFormulas(
            copiedSheet,
            operation,
            conditionalFormatSnapshot,
            thresholdSnapshot,
            validationSnapshot);
        changed |= conditionalFormatSnapshot.Count > 0 || thresholdSnapshot.Count > 0 || validationSnapshot.Count > 0;
        if (conditionalFormatSnapshot.Count > 0 || thresholdSnapshot.Count > 0)
            copiedSheet.ConditionalFormats.NotifyRulesChanged();

        changed |= DuplicateSheetDrawingCloner.RewriteFormulaReferences(copiedSheet, operation, copiedSheet.Name);

        foreach (var control in copiedSheet.FormControls)
        {
            if (control.LinkedCell is { } linkedCell && FormulaRewriter.Rewrite(linkedCell, operation, copiedSheet.Name) is { } newLinkedCell)
            {
                changed |= newLinkedCell != linkedCell;
                control.LinkedCell = newLinkedCell;
            }
            if (control.ListFillRange is { } listFillRange && FormulaRewriter.Rewrite(listFillRange, operation, copiedSheet.Name) is { } newListFillRange)
            {
                changed |= newListFillRange != listFillRange;
                control.ListFillRange = newListFillRange;
            }
        }

        foreach (var table in copiedSheet.StructuredTables)
        {
            for (var columnIndex = 0; columnIndex < table.Columns.Count; columnIndex++)
            {
                var column = table.Columns[columnIndex];
                var calculated = RewriteFormula(column.CalculatedColumnFormula, operation, copiedSheet.Name);
                var totals = RewriteFormula(column.TotalsRowFormula, operation, copiedSheet.Name);
                changed |= calculated != column.CalculatedColumnFormula || totals != column.TotalsRowFormula;
                if (calculated != column.CalculatedColumnFormula || totals != column.TotalsRowFormula)
                    table.Columns[columnIndex] = column with { CalculatedColumnFormula = calculated, TotalsRowFormula = totals };
            }
        }

        for (var pivotIndex = 0; pivotIndex < copiedSheet.PivotTables.Count; pivotIndex++)
        {
            var pivot = copiedSheet.PivotTables[pivotIndex];
            for (var index = 0; index < pivot.CalculatedFields.Count; index++)
            {
                var field = pivot.CalculatedFields[index];
                if (FormulaRewriter.Rewrite(field.Formula, operation, copiedSheet.Name) is { } rewritten && rewritten != field.Formula)
                {
                    changed = true;
                    pivot.CalculatedFields[index] = field with { Formula = rewritten };
                }
            }
            for (var index = 0; index < pivot.CalculatedItems.Count; index++)
            {
                var item = pivot.CalculatedItems[index];
                if (FormulaRewriter.Rewrite(item.Formula, operation, copiedSheet.Name) is { } rewritten && rewritten != item.Formula)
                {
                    changed = true;
                    pivot.CalculatedItems[index] = item with { Formula = rewritten };
                }
            }
        }

        foreach (var ((name, scopeSheetId), formula) in workbook.ScopedNamedFormulas
                     .Where(pair => pair.Key.Sheet == copiedSheet.Id)
                     .ToList())
        {
            var rewritten = FormulaRewriter.Rewrite(formula, operation, copiedSheet.Name);
            if (rewritten is not null && rewritten != formula)
            {
                changed = true;
                workbook.DefineNamedFormula(name, rewritten, scopeSheetId);
            }
        }

        return changed;
    }

    private CommandOutcome? CaptureCrossSheetPivotCacheBindings()
    {
        if (_sourceSheetSnapshot is null)
            return new CommandOutcome(false, "The source sheet selection is unavailable.");

        var selectedSheetIds = _sourceSheetSnapshot.Select(static sheet => sheet.Id).ToHashSet();
        var crossSheetBindings = new List<(SheetId HostSheetId, int PivotIndex, int SourceCacheId)>();
        var allBindings = new List<(SheetId HostSheetId, int PivotIndex, int SourceCacheId)>();
        var cacheSources = new Dictionary<int, SheetId>();
        foreach (var (hostSheetId, _) in _sourceSheetSnapshot)
        {
            if (_sourceWorkbook.GetSheet(hostSheetId) is not { } hostSheet)
                return CommandGuards.RejectSourceSheetNotFound();

            for (var pivotIndex = 0; pivotIndex < hostSheet.PivotTables.Count; pivotIndex++)
            {
                var pivot = hostSheet.PivotTables[pivotIndex];
                var sourceSheetId = pivot.SourceRange.Start.Sheet;
                var isCrossSheetSource = sourceSheetId != hostSheetId;
                if (isCrossSheetSource &&
                    (pivot.SourceRange.End.Sheet != sourceSheetId || !selectedSheetIds.Contains(sourceSheetId)))
                {
                    return new CommandOutcome(
                        false,
                        "Copy the pivot table's source worksheet in the same operation to preserve its cache and data source.");
                }

                var cache = _sourceWorkbook.PivotCaches.FirstOrDefault(candidate => candidate.CacheId == pivot.CacheId);
                if (cache is null)
                    return new CommandOutcome(false, "A copied pivot table has no registered source cache.");
                if (isCrossSheetSource && cache.SourceType is not (PivotCacheSourceType.WorksheetRange or PivotCacheSourceType.Table))
                    return new CommandOutcome(false, "Cross-sheet pivot caches must use a worksheet range or table source to be copied.");

                Sheet? sourceDataSheet = null;
                if (cache.SourceType is PivotCacheSourceType.WorksheetRange or PivotCacheSourceType.Table)
                {
                    sourceDataSheet = _sourceWorkbook.GetSheet(sourceSheetId);
                    if (sourceDataSheet is null)
                        return new CommandOutcome(false, "A copied pivot table's source worksheet is unavailable.");
                    if (cache.SourceSheetName is { Length: > 0 } cacheSourceSheetName &&
                        (_sourceWorkbook.GetSheet(cacheSourceSheetName) is not { } cacheSourceSheet ||
                         cacheSourceSheet.Id != sourceDataSheet.Id))
                    {
                        return new CommandOutcome(false, "A copied pivot cache points to a different source worksheet than its pivot table.");
                    }

                    if (!string.IsNullOrWhiteSpace(cache.SourceReference))
                    {
                        GridRange cacheSourceRange;
                        try
                        {
                            cacheSourceRange = GridRange.Parse(NormalizePivotCacheSourceReference(cache.SourceReference), sourceDataSheet.Id);
                        }
                        catch (Exception ex) when (ex is FormatException or ArgumentException)
                        {
                            return new CommandOutcome(false, "A copied pivot cache has an invalid source range.");
                        }

                        if (cacheSourceRange != pivot.SourceRange)
                            return new CommandOutcome(false, "A copied pivot cache source range does not match its pivot table.");
                    }
                    else if (cache.SourceType == PivotCacheSourceType.WorksheetRange)
                    {
                        return new CommandOutcome(false, "A copied worksheet pivot cache has no source range.");
                    }
                }
                if (cache.SourceType == PivotCacheSourceType.Table && sourceDataSheet!.StructuredTables.All(table =>
                        cache.SourceTableId is { } sourceTableId
                            ? table.Id != sourceTableId
                            : !string.Equals(table.Name, cache.SourceTableName, StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(table.DisplayName, cache.SourceTableName, StringComparison.OrdinalIgnoreCase)))
                    return new CommandOutcome(false, "A copied pivot cache's source table could not be matched.");
                if (cacheSources.TryGetValue(cache.CacheId, out var priorSourceId) && priorSourceId != sourceSheetId)
                    return new CommandOutcome(false, "The selected pivot tables use one cache for different source worksheets.");

                cacheSources[cache.CacheId] = sourceSheetId;
                allBindings.Add((hostSheetId, pivotIndex, cache.CacheId));
                if (isCrossSheetSource)
                    crossSheetBindings.Add((hostSheetId, pivotIndex, cache.CacheId));
            }
        }

        _crossSheetPivotCacheBindings = crossSheetBindings;
        _pivotCacheBindings = allBindings;
        _crossSheetPivotCacheSnapshots = null;
        return null;
    }

    private void EnsureCrossSheetPivotCacheCopies(
        Workbook destinationWorkbook,
        IReadOnlyList<(SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName)> mappings)
    {
        if (_crossSheetPivotCacheBindings is not { Count: > 0 })
            return;

        var destinationIds = mappings.ToDictionary(static mapping => mapping.SourceId, static mapping => mapping.DestinationId);
        if (_crossSheetPivotCacheSnapshots is null)
        {
            var snapshots = _crossSheetPivotCacheSnapshots = new Dictionary<int, (SheetId SourceSheetId, PivotCacheModel Cache)>();
            foreach (var binding in _crossSheetPivotCacheBindings)
            {
                if (snapshots.ContainsKey(binding.SourceCacheId))
                    continue;
                if (_sourceWorkbook.GetSheet(binding.HostSheetId) is not { } sourceHostSheet ||
                    binding.PivotIndex < 0 || binding.PivotIndex >= sourceHostSheet.PivotTables.Count)
                    throw new InvalidOperationException("A copied pivot cache source sheet is unavailable.");

                var sourceDataSheetId = sourceHostSheet.PivotTables[binding.PivotIndex].SourceRange.Start.Sheet;
                if (_sourceWorkbook.PivotCaches.FirstOrDefault(cache => cache.CacheId == binding.SourceCacheId) is not { } sourceCache ||
                    !destinationIds.TryGetValue(sourceDataSheetId, out var destinationSourceId) ||
                    _sourceWorkbook.GetSheet(sourceDataSheetId) is not { } sourceDataSheet ||
                    destinationWorkbook.GetSheet(destinationSourceId) is not { } destinationDataSheet)
                    throw new InvalidOperationException("A copied pivot cache source sheet is unavailable.");

                var clone = DuplicateSheetCommand.CloneRedirectedPivotCache(destinationWorkbook, sourceCache, sourceDataSheet, destinationDataSheet);
                snapshots.Add(binding.SourceCacheId, (sourceDataSheet.Id, clone));
                destinationWorkbook.PivotCaches.Add(clone);
            }
        }
        else
        {
            foreach (var (_, cache) in _crossSheetPivotCacheSnapshots.Values)
            {
                if (!destinationWorkbook.PivotCaches.Contains(cache))
                    destinationWorkbook.PivotCaches.Add(cache);
            }
        }

        foreach (var copy in _copies)
        {
            foreach (var (sourceCacheId, cache) in copy.ClonedPivotCachesBySourceId)
            {
                if (_crossSheetPivotCacheSnapshots.ContainsKey(sourceCacheId))
                    destinationWorkbook.PivotCaches.Remove(cache);
            }
        }

        foreach (var binding in _pivotCacheBindings ?? [])
        {
            if (!_crossSheetPivotCacheSnapshots.TryGetValue(binding.SourceCacheId, out var cacheSnapshot))
                continue;
            var hostDestinationId = destinationIds[binding.HostSheetId];
            if (destinationWorkbook.GetSheet(hostDestinationId) is not { } hostCopy ||
                binding.PivotIndex < 0 || binding.PivotIndex >= hostCopy.PivotTables.Count)
            {
                throw new InvalidOperationException("A copied pivot table cache binding is incomplete.");
            }

            hostCopy.PivotTables[binding.PivotIndex].CacheId = cacheSnapshot.Cache.CacheId;
        }
    }

    private static IReadOnlyList<string> CreateTemporarySheetNames(
        IReadOnlyList<(SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName)> mappings)
    {
        var occupiedNames = mappings
            .SelectMany(static mapping => new[] { mapping.SourceName, mapping.DestinationName })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>(mappings.Count);
        for (var index = 0; index < mappings.Count; index++)
        {
            string name;
            do
            {
                name = $"__fxcopy_{Guid.NewGuid():N}";
            }
            while (!occupiedNames.Add(name));
            names.Add(name);
        }
        return names;
    }

    private static void RewriteScopedNames(
        Workbook workbook,
        SheetId copiedScopeSheetId,
        (SheetId SourceId, string SourceName, SheetId DestinationId, string DestinationName) mapping,
        RewriteOperation operation,
        string hostSheetName)
    {
        foreach (var ((name, scopeSheetId), range) in workbook.ScopedNamedRanges
                     .Where(pair => pair.Key.Sheet == copiedScopeSheetId)
                     .ToList())
        {
            if (range.Start.Sheet != mapping.SourceId)
                continue;
            workbook.TryGetScopedNamedRangeMetadata(name, scopeSheetId, out var metadata);
            workbook.DefineNamedRange(name, RemapRange(range, mapping.SourceId, mapping.DestinationId), metadata, scopeSheetId);
        }

        foreach (var ((name, scopeSheetId), formula) in workbook.ScopedNamedFormulas
                     .Where(pair => pair.Key.Sheet == copiedScopeSheetId)
                     .ToList())
        {
            var rewritten = FormulaRewriter.Rewrite(formula, operation, hostSheetName);
            if (rewritten is not null && rewritten != formula)
                workbook.DefineNamedFormula(name, rewritten, scopeSheetId);
        }
    }

    private static string? RewriteFormula(string? formula, RewriteOperation operation, string hostSheetName)
    {
        if (formula is null)
            return null;
        return FormulaRewriter.Rewrite(formula, operation, hostSheetName) ?? formula;
    }

    private static GridRange RemapRange(GridRange range, SheetId oldSheetId, SheetId newSheetId) =>
        new(
            new CellAddress(newSheetId, range.Start.Row, range.Start.Col),
            new CellAddress(newSheetId, range.End.Row, range.End.Col));

    private static string NormalizePivotCacheSourceReference(string reference)
    {
        var normalized = reference.Trim();
        var sheetSeparator = normalized.LastIndexOf('!');
        if (sheetSeparator >= 0 && sheetSeparator + 1 < normalized.Length)
            normalized = normalized[(sheetSeparator + 1)..];

        return normalized.Replace("$", "", StringComparison.Ordinal);
    }
}
