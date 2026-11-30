using System.Runtime.CompilerServices;

namespace FreeW.Core.Model;

/// <summary>
/// Runtime-only witnesses for the source runs a planned story edit covers. They let a transaction
/// check current content locks before earlier children change its later children's text offsets.
/// They are not persistent document identifiers or permission to retarget an arbitrary text edit.
/// </summary>
public sealed class StoryParagraphContentLockWitness
{
    private sealed class Identity(Identity? parent = null)
    { internal Identity? Parent { get; } = parent; }
    private static readonly ConditionalWeakTable<Run, Identity> Identities = new();
    private readonly HashSet<Identity> _targets;
    private StoryParagraphContentLockWitness(HashSet<Identity> targets) => _targets = targets;

    /// <summary>Captures text runs in a plain-text span and any explicitly selected object marks.</summary>
    public static StoryParagraphContentLockWitness Capture(Paragraph paragraph, int start, int length,
        int firstMarkRunIndex = -1, int lastMarkRunIndex = -1)
    {
        var targets = new HashSet<Identity>();
        var offset = 0;
        for (var i = 0; i < paragraph.Runs.Count; i++)
        {
            var run = paragraph.Runs[i];
            // Register this paragraph before any child snapshots it. A later Replace All match
            // can cover a different run whose pre-transaction snapshot has already been taken.
            var identity = Identities.GetValue(run, static _ => new Identity());
            if (Math.Min(start + length, offset + run.Text.Length) > Math.Max(start, offset)
                || (firstMarkRunIndex >= 0 && i >= firstMarkRunIndex && i <= lastMarkRunIndex))
                targets.Add(identity);
            offset += run.Text.Length;
        }
        return new(targets);
    }

    /// <summary>
    /// False for newly locked targets or absent/ambiguous exact-copy witnesses. An external run
    /// split/rebuild is deliberately not retargeted by ordinal or matched text.
    /// </summary>
    public bool IsAvailable(Paragraph paragraph) => IsAvailable(paragraph, prospective: false);

    // A later transaction child may have been planned against a split produced by an earlier
    // child. Before that child runs, only its unique ancestor source exists. Current descendants
    // are never substitutes: an unrelated external split/rebuild must still refuse the edit.
    internal bool IsProspectivelyAvailable(Paragraph paragraph) => IsAvailable(paragraph, prospective: true);

    private bool IsAvailable(Paragraph paragraph, bool prospective)
    {
        foreach (var target in _targets)
        {
            var matches = 0;
            foreach (var run in paragraph.Runs)
            {
                if (!Identities.TryGetValue(run, out var current)) continue;
                var node = target;
                while (!ReferenceEquals(node, current) && prospective && node.Parent is not null) node = node.Parent;
                if (!ReferenceEquals(node, current)) continue;
                if (++matches > 1
                    || run.Control?.LockMode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked)
                    return false;
            }
            if (matches != 1) return false;
        }
        return _targets.Count > 0;
    }

    internal static Run PreserveCopy(Run source, Run copy)
    {
        // Exact copies retain the identity; a changed-text copy gets only a prospective parent.
        // Neither relation adds persistent Run data. Unregistered copies allocate no identity.
        if (ReferenceEquals(source.Control, copy.Control) && Identities.TryGetValue(source, out var identity))
            Identities.Add(copy, source.Text == copy.Text ? identity : new Identity(identity));
        return copy;
    }
}
