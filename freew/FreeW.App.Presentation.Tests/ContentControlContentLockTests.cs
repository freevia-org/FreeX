using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class ContentControlContentLockTests
{
    [Theory]
    [InlineData(ContentControlLockMode.NotSpecified, false)]
    [InlineData(ContentControlLockMode.Unlocked, false)]
    [InlineData(ContentControlLockMode.ControlLocked, false)]
    [InlineData(ContentControlLockMode.ContentLocked, true)]
    [InlineData(ContentControlLockMode.ControlAndContentLocked, true)]
    public void ContentLockRemainsDistinctFromTheDeleteOnlyLock(ContentControlLockMode mode, bool locked)
    {
        var control = new ContentControl(ContentControlKind.DatePicker, LockMode: mode);
        ContentControlInteractionPlanner.IsContentControlLocked(control).Should().Be(locked);
    }

    [Fact]
    public void MissingControlDoesNotAddAContentLock() =>
        ContentControlInteractionPlanner.IsContentControlLocked(null).Should().BeFalse();
}
