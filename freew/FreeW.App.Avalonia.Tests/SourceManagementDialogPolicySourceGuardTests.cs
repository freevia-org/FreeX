using System.IO;

namespace FreeW.App.Avalonia.Tests;

public sealed class SourceManagementDialogPolicySourceGuardTests
{
    [Fact]
    public void ReferencesDialogs_DelegatesSourceAuthorPolicyToPresentationPlanner()
    {
        var source = ReadReferencesDialogsSource();

        source.Should().Contain("SourceManagementDialogPlanner.BuildSourceTypeChoices(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildEntryFieldPlans(");
        source.Should().Contain("SourceManagementDialogPlanner.CreateEntry(");
        source.Should().Contain("new SourceManagementAuthorEditorSession(entry)");
        source.Should().Contain("session.AddPersonalAuthorRow(");
        source.Should().Contain("session.RemoveFinalPersonalAuthorRow(");
        source.Should().Contain("session.SelectMode(");
        source.Should().Contain("session.Accept(");
        source.Should().Contain("plan.PersonalAuthorFieldsEnabled");
        source.Should().Contain("plan.CorporateAuthorFieldEnabled");
        source.Should().Contain("SourceManagementDialogPlanner.ApplyPrimaryAuthorEditorState(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildLocaleChoices(");
        source.Should().Contain("_fields.ToDictionary(pair => pair.Key, pair => (string?)pair.Value.Text)");
        source.Should().Contain("values[SourceManagementSourceField.LocaleId]");
        source.Should().Contain("SourceManagementDialogPlanner.CreateEntry(SelectedType, values, _entryBaseline)");
    }

    [Fact]
    public void MainWindow_DelegatesCitationAddNewPolicyToPresentationPlanner()
    {
        var source = ReadMainWindowSource();

        source.Should().Contain("SourceManagementDialogPlanner.BuildInitialState(");
        source.Should().Contain("SourceManagementDialogPlanner.AddCitationSource(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildResult(");
        source.Should().Contain("MasterSourceStore.Load()");
        source.Should().Contain("MasterSourceStore.Save(");
    }

    [Fact]
    public void ReferencesDialogs_DelegatesManageSourcesPolicyToPresentationPlanner()
    {
        var source = ReadReferencesDialogsSource();

        source.Should().Contain("SourceManagementDialogPlanner.BuildInitialState(");
        source.Should().Contain("SourceManagementDialogPlanner.AddMasterSource(");
        source.Should().Contain("SourceManagementDialogPlanner.EditMasterSource(");
        source.Should().Contain("SourceManagementDialogPlanner.DeleteMasterSource(");
        source.Should().Contain("SourceManagementDialogPlanner.CopyMasterToCurrent(");
        source.Should().Contain("SourceManagementDialogPlanner.CopyCurrentToMaster(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildSourceConflictMessage(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildSourceConflictResolutionChoices(");
        source.Should().Contain("SourceManagementDialogPlanner.ResolveSourceConflict(");
        source.Should().Contain("SourceManagementDialogPlanner.AddCurrentSource(");
        source.Should().Contain("SourceManagementDialogPlanner.EditCurrentSource(");
        source.Should().Contain("SourceManagementDialogPlanner.DeleteCurrentSource(");
        source.Should().Contain("SourceManagementDialogPlanner.BuildResult(");
        source.Should().Contain("_masterList.DoubleTapped += (_, _) => RunUiTask(EditMasterAsync);");
        source.Should().Contain("_currentList.DoubleTapped += (_, _) => RunUiTask(EditCurrentAsync);");
    }

    [Fact]
    public void ReferencesDialogs_DoesNotOwnSourceAuthorOrConflictPolicy()
    {
        var source = ReadReferencesDialogsSource();

        source.Should().NotContain(".Split(';')");
        source.Should().NotContain("PersonalAuthors =");
        source.Should().NotContain("CorporateAuthor =");
        source.Should().NotContain("SourceAuthorPerson.Create(");
        source.Should().NotContain("SourcePayloadEquals(");
        source.Should().NotContain("SourcePeopleEqual(");
        source.Should().NotContain("SourceValueEquals(");
        source.Should().NotContain("SourceManagementTagIdentity");
        source.Should().NotContain("FindSourceIndexByTag(");
        source.Should().NotContain("rowControls.Count <= 1");
        source.Should().NotContain("new SourceManagementAuthorEditorState(");
        source.Should().NotContain("SourceManagementDialogPlanner.NormalizePrimaryAuthorEditorState(");
    }

    [Fact]
    public void ReferencesDialogs_PreservesWpfManageSourcesSizingAndCopyControlAuthority()
    {
        var source = ReadReferencesDialogsSource();

        source.Should().Contain("SizeToContent = SizeToContent.WidthAndHeight;");
        source.Should().NotContain("Width = 620;");
        source.Should().Contain("Button(text.CopyToCurrentButtonLabel, () => RunUiTask(CopyMasterToCurrentAsync))");
        source.Should().Contain("Button(text.CopyToMasterButtonLabel, () => RunUiTask(CopyCurrentToMasterAsync))");
        source.Should().Contain("minWidth: ManageSourcesDialogVisualMetrics.ButtonMinimumWidth");
    }

    private static string ReadReferencesDialogsSource()
    {
        var path = Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx"),
            "freew",
            "FreeW.App.Avalonia",
            "ReferencesDialogs.cs");
        return File.ReadAllText(path);
    }

    private static string ReadMainWindowSource()
    {
        var path = Path.Combine(
            TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx"),
            "freew",
            "FreeW.App.Avalonia",
            "MainWindow.cs");
        return File.ReadAllText(path);
    }

}
