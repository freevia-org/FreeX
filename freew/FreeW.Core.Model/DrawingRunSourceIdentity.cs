using System.Runtime.CompilerServices;

namespace FreeW.Core.Model;

/// <summary>
/// Runtime-only continuity for drawing anchors rebuilt by run formatting/history. It is absent from
/// Run fields and serialization; a new anchor gets a new identity even when its payload is equal.
/// </summary>
internal static class DrawingRunSourceIdentity
{
    private sealed class Identity { }
    private static readonly ConditionalWeakTable<Run, Identity> Identities = new();
    internal static object Get(Run run) => Identities.GetValue(run, static _ => new Identity());

    internal static Run PreserveCopy(Run source, Run copy)
    {
        // Do not allocate lineage for ordinary text/field copies. Payload and canonical ancestry
        // remain independently checked by the owner; lineage alone never authorizes an edit.
        if ((source.Shape is not null || source.DrawingGroup is not null)
            && ReferenceEquals(source.Shape, copy.Shape) && ReferenceEquals(source.DrawingGroup, copy.DrawingGroup))
            Identities.Add(copy, Identities.GetValue(source, static _ => new Identity()));
        return copy;
    }
}
