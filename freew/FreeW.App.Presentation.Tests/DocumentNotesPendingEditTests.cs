using FreeW.App.Presentation.Panes;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentNotesPendingEditTests
{
    [Fact]
    public void Commit_RequiresDirtyMatchingNote_AndRejectsReentrancy()
    {
        var pending = new DocumentNotesPendingEdit();
        var key = new DocumentNoteKey(true, 1);
        pending.Loaded(key);
        Assert.False(pending.Commit(key, () => throw new InvalidOperationException()));
        pending.Changed();
        Assert.False(pending.Commit(new DocumentNoteKey(false, 1), () => true));
        Assert.True(pending.Commit(key, () =>
        {
            Assert.False(pending.Commit(key, () => true));
            pending.Changed();
            return true;
        }));
        Assert.False(pending.Commit(key, () => true));
    }

    [Fact]
    public void FailedCommit_RemainsPending_UntilReload()
    {
        var pending = new DocumentNotesPendingEdit();
        var key = new DocumentNoteKey(false, 2);
        pending.Loaded(key);
        pending.Changed();
        Assert.False(pending.Commit(key, () => false));
        Assert.True(pending.Commit(key, () => true));
        pending.Changed();
        pending.Loaded(null);
        Assert.False(pending.Commit(key, () => true));
    }
}
