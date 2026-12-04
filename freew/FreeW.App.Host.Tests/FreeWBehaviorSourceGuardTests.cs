using System.IO;
using FluentAssertions;
using Xunit;

namespace FreeW.App.Host.Tests;

public sealed class FreeWBehaviorSourceGuardTests
{
    [Fact]
    public void ChartHosts_ConsumeSharedSignedAxisPlan()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "Editing", "DocumentView.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs");

        wpf.Should().Contain("ChartValueAxisPlan ValueAxis");
        wpf.Should().Contain("settings.ValueAxis");
        wpf.Should().Contain("axis.ValueFraction");
        avalonia.Should().Contain("ChartValueAxisPlan ValueAxis");
        avalonia.Should().Contain("cd.ValueAxis");
        avalonia.Should().Contain("axis.ValueFraction");
        wpf.Should().NotContain("ChartMax");
        avalonia.Should().NotContain("ComputeAxisRange");
    }

    [Fact]
    public void WpfOptionsDialog_ConsumesSharedSurfaceSpecification()
    {
        var source = ReadSource("freew", "FreeW.App.Host", "OptionsDialog.cs");

        source.Should().Contain("new OptionsDialogSession(");
        source.Should().Contain("_surface = _session.Surface");
        source.Should().Contain("_surface.General");
        source.Should().Contain("_surface.AutoFormat");
        source.Should().Contain("_surface.AutoCorrect");
        source.Should().NotContain("OptionsDialogPlanner.BuildSurface(");
        source.Should().NotContain("AddRow(grid, 0, \"Recent files\"");
        source.Should().NotContain("AddRow(grid, 2, \"Default save format\"");
    }

    [Fact]
    public void FindReplaceHosts_DelegateWorkflowToSharedSessionAndKeepNativeTraversalLocal()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "FindReplaceDialog.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "FindReplaceDialog.cs");
        var avaloniaCommandHost = ReadSource(
            "freew",
            "FreeW.App.Avalonia",
            "Editing",
            "AvaloniaFindReplaceCommandHost.cs");

        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain("new FindReplaceDialogSession(");
            source.Should().Contain("SyncSessionInput()");
            source.Should().Contain("private FindReplaceDialogInput ReadInput()");
            source.Should().Contain("_session.Execute(action, ReadInput())");
            source.Should().NotContain("_session.FindNext()");
            source.Should().NotContain("_session.ReplaceNext()");
            source.Should().NotContain("_session.ReplaceAll()");
            source.Should().NotContain("FindReplaceDialogPlanner.TryCreateSearchRequest(");
            source.Should().NotContain("FindReplaceDialogPlanner.TryCreateReplaceRequest(");
            source.Should().NotContain("FindReplaceDialogPlanner.BuildFindStatus(");
            source.Should().NotContain("FindReplaceDialogPlanner.BuildReplaceStatus(");
            source.Should().NotContain("FindReplaceDialogPlanner.BuildReplaceAllStatus(");
        }

        wpf.Should().Contain("class WpfFindReplaceCommandHost");
        // The body is matched by the shared segment search over a native projection of the rendered
        // story (special codes and formatting need whole-paragraph context, which a per-run
        // TextPointer scan never had); every other story is searched and edited by the shared
        // story planner.
        wpf.Should().Contain("FindReplaceDialogPlanner.FindAllInSegments(");
        wpf.Should().Contain("FindReplaceDialogPlanner.PlanReplacement(");
        wpf.Should().Contain("FindReplaceStoryPlanner.ReplaceAll(");
        // Replace All over the body is ONE model pass and one command, never a per-match loop.
        wpf.Should().Contain("FindReplaceBodyPlanner.PlanReplaceAll(");
        wpf.Should().Contain("editor.BuildFindReplaceProjection(");
        wpf.Should().NotContain("TextSearch.FindAll(");
        wpf.Should().Contain("restrictToSelection");
        avaloniaCommandHost.Should().Contain("class AvaloniaFindReplaceCommandHost");
        avaloniaCommandHost.Should().Contain("editor.FindNext(request)");
        avaloniaCommandHost.Should().Contain("editor.ReplaceNext(request)");
        avaloniaCommandHost.Should().Contain("editor.ReplaceAll(request)");
        wpf.Should().NotContain("TextSearch.FindAll(");
        avaloniaCommandHost.Should().NotContain("TextSearch.FindAll(");

        var session = ReadSource("freew", "FreeW.App.Presentation", "Dialogs", "FindReplaceDialogSession.cs");
        session.Should().Contain("IFindReplaceDialogCommandHost");
        session.Should().Contain("public FindReplaceDialogState Execute(");
        session.Should().Contain("FindReplaceDialogPlanner.TryCreateSearchRequest(");
        session.Should().Contain("FindReplaceDialogPlanner.TryCreateReplaceRequest(");

        var planner = ReadSource("freew", "FreeW.App.Presentation", "Dialogs", "FindReplaceDialogPlanner.cs");
        planner.Should().Contain(".Any(match => match.Start == 0 && match.Length == text.Length)");
    }

    [Fact]
    public void AutosaveFacades_DelegateNeutralLifecyclePlanningAndWorkflowToSharedServices()
    {
        var session = ReadSource("freew", "FreeW.App.Presentation", "Shell", "FreeWAutosaveSession.cs");
        var snapshotCodec = ReadSource("freew", "FreeW.Core.IO", "DocxSnapshotCodec.cs");
        var sharedProfile = ReadSource(
            "shared", "Free.Shared.AppServices", "AutosaveApplicationProfile.cs");
        var sharedSession = ReadSource(
            "shared", "Free.Shared.AppServices", "AutosaveDocumentSession.cs");
        var sharedPlanner = ReadSource(
            "shared", "Free.Shared.AppServices", "AutosaveRecoveryPlannerCore.cs");
        var sharedWorkflow = ReadSource(
            "shared", "Free.Shared.AppServices", "AutosaveRecoveryWorkflow.cs");
        var sharedWpfHost = ReadSource(
            "shared", "Free.Shared.Shell.Wpf", "WpfAutosaveRecoveryHost.cs");
        var wpf = ReadSource("freew", "FreeW.App.Host", "AutosaveCoordinator.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "AutosaveAdapter.cs");
        var sharedWpfAutosaveHost = ReadSource(
            "shared", "Free.Shared.Shell.Wpf", "WpfAutosaveHost.cs");
        var sharedAvaloniaAutosaveHost = ReadSource(
            "shared", "Free.Shared.Shell.Avalonia", "AvaloniaAutosaveHost.cs");

        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain("new FreeWAutosaveSession(");
            source.Should().Contain("FreeWAutosaveProfile.Session");
            source.Should().NotContain("AutosaveSnapshotCoordinator");
            source.Should().NotContain("AutosaveRecoveryPlanner");
            source.Should().NotContain("AutosaveSnapshotStore");
            source.Should().NotContain("IAutosaveSnapshotSource");
            source.Should().NotContain("TimeSpan.FromSeconds(30)");
            source.Should().NotContain("DocxWriter");
        }

        var wpfStartupOffer = Between(wpf, "public bool OfferRecovery", "public bool RecoverUnsavedDocuments");
        var wpfManualOffer = wpf[wpf.IndexOf("public bool RecoverUnsavedDocuments", StringComparison.Ordinal)..];
        var avaloniaStartupOffer = Between(avalonia, "public Task OfferRecoveryAsync", "public void Dispose");
        foreach (var nativeOffer in new[] { wpfStartupOffer, wpfManualOffer, avaloniaStartupOffer })
        {
            nativeOffer.Should().NotContain("for (var index = 0; index < recoveries.Count; index++)");
            nativeOffer.Should().NotContain("unsaved documents found");
        }

        session.Should().Contain(": AutosaveApplicationSession<TextDocument>");
        session.Should().Contain("AutosaveApplicationProfile<TextDocument>");
        session.Should().Contain("WriteSnapshot: WriteSnapshot");
        session.Should().Contain("DocxSnapshotCodec.Write(document, path)");
        session.Should().Contain("ReadSnapshot: DocxSnapshotCodec.Read");
        session.Should().NotContain("DocxWriter.Write(");
        session.Should().NotContain("ReadSnapshot: DocxReader.Read");
        // Recovery uses the snapshot adapter so private story contracts survive the shared lifecycle.
        snapshotCodec.Should().Contain("public static IDocumentFileAdapter FileAdapter { get; } = new SnapshotAdapter();");
        snapshotCodec.Should().Contain("FileAdapter.Save(document, buffer)");
        snapshotCodec.Should().Contain("return FileAdapter.Load(file)");
        snapshotCodec.Should().Contain("DocxWriter.WriteSnapshotDocument(document, buffer,");
        snapshotCodec.Should().Contain("return DocxReader.Read(clean, DocxReadOptions.Legacy with { SnapshotStories = profiles })");
        session.Should().Contain("new AutosaveRecoveryPromptText(\"FreeW\", \"documents\")");
        session.Should().NotContain("new AutosaveSnapshotCoordinator(");
        session.Should().NotContain("new AutosaveDocumentSession<");
        session.Should().NotContain("class SnapshotSource : IAutosaveSnapshotSource");
        session.Should().NotContain("AutosaveRecoveryPlannerCore");
        session.Should().NotContain("AutosaveRecoveryPolicy");

        sharedProfile.Should().Contain("new AutosaveDocumentSession<TDocument>(");
        sharedProfile.Should().Contain("AutosaveRecoveryPlannerCore.PlanAll(");
        sharedProfile.Should().Contain("AutosaveRecoveryPlannerCore.Complete(");
        sharedProfile.Should().Contain(": IAutosaveRecoveryPlan");
        sharedProfile.Should().Contain("AutosaveRecoveryWorkflow.RunAsync(");
        sharedProfile.Should().Contain("AutosaveRecoveryPromptFormatter.Format(");
        sharedProfile.Should().NotContain("for (var index = 0; index < recoveries.Count; index++)");

        sharedSession.Should().Contain("new AutosaveSnapshotCoordinator(store, snapshotId)");
        sharedSession.Should().Contain("class SnapshotSource : IAutosaveSnapshotSource");
        sharedPlanner.Should().Contain(".OrderNewestFirst(PrepareCandidates(store))");
        sharedPlanner.Should().Contain("AutosaveRecoveryCandidateProcessor.PrepareForRecovery(");
        sharedWorkflow.Should().Contain("for (var index = 0; index < recoveries.Count; index++)");
        sharedWorkflow.Should().Contain("var useCurrentWindow = !anyAccepted;");
        sharedWorkflow.Should().Contain("AutosaveRecoveryPromptMode.Manual");

        sharedWpfAutosaveHost.Should().Contain("Session.PlanRecoveries");
        sharedWpfAutosaveHost.Should().Contain("WpfAutosaveRecoveryHost.OfferStartup(");
        sharedWpfAutosaveHost.Should().Contain("WpfAutosaveRecoveryHost.RecoverManually(");
        sharedWpfAutosaveHost.Should().Contain("Session.CompleteRecovery(");
        wpf.Should().Contain("file.OpenSnapshot");
        wpf.Should().Contain("editor.CommitToModel()");
        sharedWpfHost.Should().Contain("AutosaveRecoveryWorkflow.RunAsync(");
        sharedWpfHost.Should().Contain("DialogMessageHelper.AskYesNo(");
        sharedAvaloniaAutosaveHost.Should().Contain("Session.PlanRecoveries,");
        sharedAvaloniaAutosaveHost.Should().Contain("AvaloniaAutosaveRecoveryHost.OfferStartupAsync(");
        sharedAvaloniaAutosaveHost.Should().Contain("AvaloniaAutosaveRecoveryHost.RecoverManuallyAsync(");
        avalonia.Should().NotContain("Recovery.RunAsync(");
        sharedAvaloniaAutosaveHost.Should().Contain("AvaloniaAutosaveRecoveryPromptDialog.ShowAsync(");
        sharedAvaloniaAutosaveHost.Should().Contain("AvaloniaBoundedDispatcherTransaction.TryExecute(");
        // r172: repointed from the old "_session.CompleteDocumentRecovery(" +
        // "_editor.LoadDocument(document)" pair, which pinned the exact call the recovery
        // fix legitimately replaced. The contract is that the Avalonia adapter completes a
        // recovery through the shared session and restores the snapshot through the GUARDED
        // document-file workflow -- which is what arms the external-modification baseline --
        // rather than hand-rolling a load beside it. Pinning the method NAME made that fix
        // look like a regression; pinning the route is what this guard is actually for.
        avalonia.Should().Contain("AutosaveRecoveryRestore<TextDocument>.FromSnapshotPath(");
        sharedAvaloniaAutosaveHost.Should().Contain("RestoreIntoCurrentWindow.Complete(");
        avalonia.Should().Contain("documentFiles.OpenSnapshotAsync(");
        avalonia.Should().NotContain("DocxReader");
        sharedAvaloniaAutosaveHost.Should().Contain("AutosaveRecoveryRestoreExceptionPolicy.QuarantineCandidate");
    }

    [Fact]
    public void CustomDictionaryPersistence_IsNeutralAndRegistrationRemainsWpfLocal()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        File.Exists(Path.Combine(root, "freew", "FreeW.App.Presentation", "Proofing", "CustomDictionaryStore.cs"))
            .Should().BeTrue();
        File.Exists(Path.Combine(root, "freew", "FreeW.App.Host", "CustomDictionaryStore.cs"))
            .Should().BeFalse();
        File.Exists(Path.Combine(root, "freew", "FreeW.App.Avalonia", "CustomDictionaryStore.cs"))
            .Should().BeFalse();

        ReadSource("freew", "FreeW.App.Host", "Ribbon", "FreeWRibbonCommands.cs")
            .Should().Contain("customDictionary.EnsurePersisted()");
        ReadSource("freew", "FreeW.App.Host", "Editing", "DocumentView.cs")
            .Should().Contain("RegisterCustomDictionary");

        var dictionaryStore = ReadSource(
            "freew", "FreeW.App.Presentation", "Proofing", "CustomDictionaryStore.cs");
        dictionaryStore.Should().Contain(": CustomDictionaryFileStore");
        dictionaryStore.Should().NotContain("AtomicFileWriter.WriteAllText(");

        var sharedFileStore = ReadSource(
            "shared", "Free.Shared.AppServices", "CustomDictionaryFileStore.cs");
        sharedFileStore.Should().Contain("AtomicLineSetStore");
        sharedFileStore.Should().NotContain("AtomicFileWriter.WriteAllText(");

        var sharedLineSetStore = ReadSource(
            "shared", "Free.Shared.AppServices", "AtomicLineSetStore.cs");
        sharedLineSetStore.Should().Contain("AtomicFileWriter.WriteAllText(");

        var quickParts = ReadSource(
            "freew", "FreeW.App.Presentation", "QuickParts", "QuickPartLibrary.cs");
        quickParts.Should().Contain("JsonSettingsStore<List<PersistedQuickPart>>");
        quickParts.Should().NotContain("JsonSerializer.");
        quickParts.Should().NotContain("File.WriteAllText(");
    }

    [Fact]
    public void WpfReviewCommands_DelegateCompareAndCombinePolicyToPresentation()
    {
        var source = ReadSource("freew", "FreeW.App.Host", "Ribbon", "FreeWRibbonCommands.cs");

        source.Should().Contain("ReviewCompareCombineWorkflow.BuildComparePrompt(");
        source.Should().Contain("ReviewCompareCombineWorkflow.ExecuteCompare(");
        source.Should().Contain("ReviewCompareCombineWorkflow.BuildCombinePrompt(");
        source.Should().Contain("ReviewCompareCombineWorkflow.ExecuteCombine(");
        source.Should().Contain("ReviewCompareCombineWorkflow.CreateRevisionDateXml(");
        source.Should().NotContain("DocumentCompare.Compare(");
        source.Should().NotContain("DocumentCombine.Combine(");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx") }.Concat(parts).ToArray()));

    private static string Between(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        end.Should().BeGreaterThan(start);
        return source[start..end];
    }

}
