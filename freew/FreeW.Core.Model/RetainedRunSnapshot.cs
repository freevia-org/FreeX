namespace FreeW.Core.Model;

// Detached values protect the history from later edits; the admitted identities let a following
// source-bound command address the same runs again after Undo/Redo, without numeric retargeting.
internal sealed class RetainedRunSnapshot
{
    private readonly Run[] _owners;
    private readonly Run[] _values;

    internal RetainedRunSnapshot(IEnumerable<Run> runs)
    {
        _owners = runs.ToArray();
        _values = _owners.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)).ToArray();
    }

    internal long EstimatedBytes => 64L + _owners.LongLength * IntPtr.Size * 2
        + _values.Sum(run => 384L + run.Text.Length * 2L);

    internal Run[] Restore()
    {
        for (var index = 0; index < _owners.Length; index++)
            RevisionEditPlanner.RestoreRunWithText(_values[index], _owners[index], _values[index].Text);
        return _owners;
    }
}
