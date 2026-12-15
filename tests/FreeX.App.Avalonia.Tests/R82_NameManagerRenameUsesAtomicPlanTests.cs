using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Regression tests for Name Manager rename. The Avalonia editor delegates to the shared
/// <see cref="FreeX.App.Presentation.DefinedNames.DefinedNamesSession"/> plan, which uses an atomic
/// <see cref="FreeX.Core.Commands.RenameDefinedNameCommand"/> to rewrite references before replacing
/// the definition. The handler must not independently delete the old name.
/// </summary>
public sealed class R82_NameManagerRenameUsesAtomicPlanTests
{
    private static string ReadDefinedNamesSource() =>
        TestWorkspaceFileLocator.ReadAllTextFromWorkspaceRoot("src", "FreeX.App.Avalonia", "MainWindow.DefinedNames.cs");

    /// <summary>Isolates the Define Name editor's OK handler body (from the "okButton.Click +="
    /// assignment through the paired "cancelButton.Click" line right after it), so assertions about
    /// what the rename path does/doesn't call are anchored to that handler specifically rather than
    /// matching an unrelated occurrence elsewhere in the file.</summary>
    private static string ExtractOkHandlerSource(string source)
    {
        const string start = "okButton.Click += (_, _) =>";
        const string end = "cancelButton.Click += (_, _) => dialog.Close();";

        var startIndex = source.IndexOf(start, StringComparison.Ordinal);
        startIndex.Should().BeGreaterThanOrEqualTo(0, "the Define Name dialog's OK handler must still exist");

        var endIndex = source.IndexOf(end, startIndex, StringComparison.Ordinal);
        endIndex.Should().BeGreaterThan(startIndex, "the OK handler must still be immediately followed by the Cancel handler");

        return source[startIndex..endIndex];
    }

    [Fact]
    public void OkHandler_RenameBranch_DoesNotDeleteTheOldNameBeforeDefiningTheNew()
    {
        var handlerSource = ExtractOkHandlerSource(ReadDefinedNamesSource());

        // This is the exact regression: before the fix, the rename branch called
        // a delete command for the seed's OLD name before ever defining the
        // new one, which — since RemoveNamedRangeCommand actually removes the name and reports the
        // referencing formula cells as affected — recalculates any live formula referencing the old
        // name to #NAME? the instant the rename commits.
        handlerSource.Should().NotContain(
            "definedNames.BuildDeleteCommand(",
            "renaming a defined name must not delete the old entry first — FreeX resolves names in " +
            "formulas by literal text, so removing the old entry before the new one is defined turns " +
            "every formula still referencing the old name into #NAME? the instant the rename commits");
    }

    [Fact]
    public void OkHandler_StillDefinesTheNewNameOrFormula_NoRegression()
    {
        // No-regression sibling: removing the delete-then-recreate step must not have also removed
        // the actual define step — the OK handler must still commit the new name (as a range or a
        // named formula/constant) through the shared session command path either way.
        var handlerSource = ExtractOkHandlerSource(ReadDefinedNamesSource());

        handlerSource.Should().Contain("definedNames.PlanSave(draft, seed?.Identity)");
        handlerSource.Should().Contain("_session.ExecuteReviewCommand(plan.Command!)");
    }

    [Fact]
    public void SharedPlan_UsesTheAtomicRenameCommand()
    {
        var sessionSource = TestWorkspaceFileLocator.ReadAllTextFromWorkspaceRoot(
            "src", "FreeX.App.Presentation", "DefinedNames", "DefinedNamesSession.cs");

        sessionSource.Should().Contain("new RenameDefinedNameCommand(");
        sessionSource.Should().Contain("original.Value.Scope.SheetId");
    }
}
