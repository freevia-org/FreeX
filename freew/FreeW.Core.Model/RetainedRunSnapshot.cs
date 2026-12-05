namespace FreeW.Core.Model;

// Detached values protect the history from later edits; the admitted identities let a following
// source-bound command address the same runs again after Undo/Redo, without numeric retargeting.
internal sealed class RetainedRunSnapshot(IEnumerable<Run> runs)
{
    private readonly Run[] _owners = runs.ToArray();
    private readonly Run[] _values = runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)).ToArray();

    internal Run[] Restore()
    {
        for (var index = 0; index < _owners.Length; index++)
            RevisionEditPlanner.RestoreRunWithText(_values[index], _owners[index], _values[index].Text);
        return _owners;
    }
}
