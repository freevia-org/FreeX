using FluentAssertions;

namespace FreeX.App.Presentation.Tests.Comments;

public sealed class PresentationReviewSessionControllerSourceGuardTests
{
    [Fact]
    public void SharedReviewController_UsesMutationServiceAndHasNoRendererDependency()
    {
        var directory = RepositoryFileLocator.FindDirectory("src", "FreeX.App.Presentation", "Comments");
        var source = File.ReadAllText(Path.Combine(directory, "PresentationReviewSessionController.cs"));
        var mutationSource = File.ReadAllText(Path.Combine(directory, "PresentationCommentMutationService.cs"));

        source.Should().Contain("PresentationCommentMutationService");
        source.Should().Contain("CreateRefreshPlan");
        source.Should().Contain("PresentationReviewRefreshPlan");
        source.Should().NotContain("Avalonia");
        source.Should().NotContain("System.Windows");
        mutationSource.Should().Contain("PlanThreadedComment");
        mutationSource.Should().Contain("ApplyThreadedCommentChangesCommand");
        mutationSource.Should().Contain("PlanToggleNoteVisibility");
        mutationSource.Should().Contain("PlanToggleAllNotesVisibility");
    }

    [Fact]
    public void ActiveNoteVisibilityUsesSharedController_AndContextMenuKeepsRepeatableTargeting()
    {
        var repository = RepositoryFileLocator.FindDirectory("src");
        var wpfSource = File.ReadAllText(Path.Combine(
            repository,
            "FreeX.App.Host",
            "MainWindow.ReviewCommands.cs"));
        var avaloniaSource = File.ReadAllText(Path.Combine(
            repository,
            "FreeX.App.Avalonia",
            "MainWindow.Comments.cs"));

        wpfSource.Should().Contain("ReviewSessionController.ToggleNoteVisibility");
        wpfSource.Should().Contain("ReviewSessionController.ToggleAllNotesVisibility");
        avaloniaSource.Should().Contain("ReviewSessionController.ToggleNoteVisibility");
        avaloniaSource.Should().Contain("ReviewSessionController.ToggleAllNotesVisibility");
        avaloniaSource.Should().Contain("target => new ShowHideCommentCommand(target.Sheet, target)",
            "the context menu routes through the repeatable command helper using the clicked cell");
        avaloniaSource.Should().Contain("_session.ExecuteRepeatableCommandPreservingSelection",
            "Repeat Last targets the current selection after the initial clicked-cell execution");
    }
}
