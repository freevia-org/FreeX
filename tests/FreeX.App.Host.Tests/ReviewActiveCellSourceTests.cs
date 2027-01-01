using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class ReviewActiveCellSourceTests
{
    [Fact]
    public void CommentAndNoteEnablement_UsesActiveCellWithinSelection()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.ReviewCommands.cs");
        source.Should().Contain("SheetGrid.ActiveCell is { } active && selection.Contains(active) ? active : selection.Start");
    }
}
