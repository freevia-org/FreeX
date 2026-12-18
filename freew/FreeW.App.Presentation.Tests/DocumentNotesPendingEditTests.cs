using FreeW.App.Presentation.Panes;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentNotesPendingEditTests
{
    [Fact]
    public void Commit_RequiresDirtyMatchingNote_AndRejectsReentrancy()
    {
        var pending = new DocumentNotesPendingEdit();
        var document = TextDocument.CreateEmpty();
        var key = new DocumentNoteKey(true, 1);
        pending.Loaded(document, key);
        Assert.False(pending.Commit(document, key, () => throw new InvalidOperationException()));
        pending.Changed();
        Assert.False(pending.Commit(TextDocument.CreateEmpty(), key, () => true));
        Assert.False(pending.Commit(document, new DocumentNoteKey(false, 1), () => true));
        Assert.True(pending.Commit(document, key, () =>
        {
            Assert.False(pending.Commit(document, key, () => true));
            pending.Changed();
            return true;
        }));
        Assert.False(pending.Commit(document, key, () => true));
    }

    [Fact]
    public void FailedCommit_RemainsPending_UntilReload()
    {
        var pending = new DocumentNotesPendingEdit();
        var document = TextDocument.CreateEmpty();
        var key = new DocumentNoteKey(false, 2);
        pending.Loaded(document, key);
        pending.Changed();
        Assert.False(pending.Commit(document, key, () => false));
        Assert.True(pending.Commit(document, key, () => true));
        pending.Changed();
        pending.Loaded(document, null);
        Assert.False(pending.Commit(document, key, () => true));
    }
}
