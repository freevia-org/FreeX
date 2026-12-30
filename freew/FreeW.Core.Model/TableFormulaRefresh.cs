namespace FreeW.Core.Model;

/// <summary>Tracks evaluated results across a table edit without changing field instructions.</summary>
public static class TableFormulaRefresh
{
    public sealed class Snapshot
    {
        internal readonly Dictionary<TableFormulaField, string> Results = new(ReferenceEqualityComparer.Instance);
    }

    public static Snapshot Capture(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var snapshot = new Snapshot();
        foreach (var (run, table, row, column) in TableFormulaStories.Enumerate(document))
        {
            if (run.FieldLocked || run.TableFormula is not { } formula)
                continue;
            var result = TableFormulaEvaluator.Evaluate(table, row, column, formula);
            // Unknown instructions must keep their imported cached display text.
            if (result != "!Syntax Error")
                snapshot.Results[formula] = result;
        }
        return snapshot;
    }

    /// <summary>Refresh only fields whose evaluated result changed since the edit began.</summary>
    public static IReadOnlyList<(Run Run, string Previous)> Refresh(TextDocument document, Snapshot before)
    {
        ArgumentNullException.ThrowIfNull(before);
        var changes = new List<(Run, string)>();
        foreach (var (run, table, row, column) in TableFormulaStories.Enumerate(document))
        {
            if (run.FieldLocked || run.TableFormula is not { } formula
                || !before.Results.TryGetValue(formula, out var previousResult))
                continue;
            var result = TableFormulaEvaluator.Evaluate(table, row, column, formula);
            if (result == "!Syntax Error" || result == previousResult || result == run.Text)
                continue;
            changes.Add((run, run.Text));
            run.Text = result;
        }
        return changes;
    }
}

// Keep the cached results in the same history entry as the cell edit.
internal sealed class RefreshTableFormulaCommand(IDocumentCommand inner) : IDocumentCommand
{
    private IReadOnlyList<(Run Run, string Previous)> _changes = [];
    public string Label => inner.Label;
    public int EstimatedBytes => inner.EstimatedBytes + _changes.Count * 64;
    public DocumentCommandMutationKind MutationKind => inner.MutationKind;
    public bool HasEffect(IDocumentCommandContext context) => inner.HasEffect(context);

    public void Apply(IDocumentCommandContext context)
    {
        var before = TableFormulaRefresh.Capture(context.Document);
        inner.Apply(context);
        _changes = TableFormulaRefresh.Refresh(context.Document, before);
    }

    public void Revert(IDocumentCommandContext context)
    {
        foreach (var (run, previous) in _changes)
            run.Text = previous;
        inner.Revert(context);
        _changes = [];
    }
}
