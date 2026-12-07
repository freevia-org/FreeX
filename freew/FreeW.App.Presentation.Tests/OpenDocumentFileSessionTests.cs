using System.Runtime.CompilerServices;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests;

public sealed class OpenDocumentFileSessionTests : IDisposable
{
    private readonly TestTemporaryDirectory _temporary = new(nameof(OpenDocumentFileSessionTests));
    public void Dispose() => _temporary.Dispose();

    [Fact]
    public async Task TwoWindowsShareTypedSavepointAndUndoToItButNotASameDepthBranch()
    {
        using var f = Create(); var path = FilePath("shared.docx");
        f.Edit(f.First, "A"); var saved = await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(path));
        saved.Written.Should().BeTrue(); saved.Adopted.Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse();
        var identity = f.Owner.SavedIdentity; var time = f.Owner.SourceLastWriteTimeUtc;
        f.Edit(f.Second, "B"); f.Owner.IsDirty.Should().BeTrue();
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse();
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.IsDirty.Should().BeTrue();
        f.Edit(f.Second, "branch"); f.Owner.IsDirty.Should().BeTrue();
        f.Owner.SavedIdentity.Should().Be(identity); f.Owner.SourceLastWriteTimeUtc.Should().Be(time);
        f.Owner.CurrentPath.Should().Be(path); Paragraphs(DocxReader.Read(path)).Should().Equal("base", "A");
        f.Owner.Document.Should().BeSameAs(f.First.Document).And.BeSameAs(f.Second.Document);
    }

    [Fact]
    public async Task InitialRecoveredOrImportedDispositionStaysDirtyUntilARealStableSave()
    {
        using var f = Create(origin: new(InitiallyDirty: true)); f.Owner.IsDirty.Should().BeTrue();
        f.Owner.SavedIdentity.Should().BeNull();
        var result = await f.Owner.SaveTargetAsync(f.Host(f.B), f.Target(FilePath("recovered-or-imported.docx")));
        result.Succeeded.Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse(); f.Owner.SavedIdentity.Should().NotBeNull();
    }

    [Fact]
    public void NewUntitledDocumentHasACleanTypedBaselineWithoutAPath()
    {
        using var f = Create(); f.Owner.CurrentPath.Should().BeNull(); f.Owner.IsDirty.Should().BeFalse();
        f.Owner.SavedIdentity.Should().Be(f.Owner.Editing.GetCommittedState().Identity);
    }

    [Fact]
    public async Task CompatibilityAwaitCapturesTheLateAcceptedEditAtActualWrite()
    {
        var adapter = new PlainTextFileAdapter(); using var f = Create(adapter);
        var target = f.Target(FilePath("late.txt"));
        f.Persistence.BuildSaveCompatibilityPlan(f.Owner.Document, target).RequiresConfirmation.Should().BeTrue();
        f.Edit(f.First, "before");
        var entered = Ready(); var answer = Answer<bool>();
        var host = f.Host(f.A) with { ConfirmCompatibilityAsync = async (_, _) => { entered.SetResult(); return await answer.Task; } };
        var save = f.Owner.SaveTargetAsync(host, target); await entered.Task;
        f.Edit(f.Second, "late"); var actual = f.Owner.Editing.GetCommittedState().Identity; answer.SetResult(true);
        (await save).Written.Should().BeTrue(); f.Owner.SavedIdentity.Should().Be(actual); f.Owner.IsDirty.Should().BeFalse();
        File.ReadAllText(target.Path).Should().Contain("before").And.Contain("late");
    }

    [Fact]
    public async Task ASecondWindowEditDuringExternalOverwriteConfirmationIsIncludedAndRebasesOneFence()
    {
        using var f = Create(); var target = f.Target(FilePath("external.docx"));
        (await f.Owner.SaveTargetAsync(f.Host(f.A), target)).Succeeded.Should().BeTrue();
        var prior = f.Owner.SourceLastWriteTimeUtc!.Value; f.Edit(f.First, "before");
        DocxWriter.Write(Document("external"), target.Path); File.SetLastWriteTimeUtc(target.Path, prior.AddMinutes(1));
        var entered = Ready(); var answer = Answer<bool>(); var prompts = 0;
        var host = f.Host(f.B) with { ConfirmExternalOverwriteAsync = async (_, _) => { prompts++; entered.SetResult(); return await answer.Task; } };
        var save = f.Owner.SaveAsync(host); await entered.Task; f.Edit(f.Second, "late"); answer.SetResult(true);
        (await save).Succeeded.Should().BeTrue(); prompts.Should().Be(1); f.Owner.IsDirty.Should().BeFalse();
        f.Owner.SourceLastWriteTimeUtc.Should().Be(File.GetLastWriteTimeUtc(target.Path));
        Paragraphs(DocxReader.Read(target.Path)).Should().Equal("base", "before", "late");
    }

    [Fact]
    public async Task LaterAcceptedEditDuringSavePublicationRemainsDirtyAndUndoReturnsToWrittenPosition()
    {
        using var f = Create(); f.Edit(f.First, "written"); var once = false;
        using var subscription = f.B.ObserveState(state =>
        {
            if (state.Path is null || once) return; once = true; f.Edit(f.Second, "after");
        });
        var path = FilePath("late-publication.docx"); var result = await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(path));
        result.Written.Should().BeTrue(); f.Owner.IsDirty.Should().BeTrue();
        Paragraphs(DocxReader.Read(path)).Should().Equal("base", "written");
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task WriterReentrancyInvalidatesTheOptimisticCheckpointRatherThanCertifyingUndoAsClean()
    {
        Action? mutate = null; var adapter = new HookedAdapter(() => mutate?.Invoke()); using var f = Create(adapter);
        f.Edit(f.First, "before"); var old = f.Owner.Editing.GetCommittedState().Identity;
        mutate = () => { mutate = null; f.Edit(f.Second, "inside-writer"); };
        var path = FilePath("reentrant.docx"); (await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(path))).Written.Should().BeTrue();
        Paragraphs(DocxReader.Read(path)).Should().Equal("base", "before", "inside-writer");
        f.Owner.SavedIdentity.Should().BeNull(); f.Owner.IsDirty.Should().BeTrue();
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.Editing.GetCommittedState().Identity.Should().Be(old);
        f.Owner.IsDirty.Should().BeTrue("the written file contains the reentrant edit, so the pre-write position was not attested");
    }

    [Fact]
    public async Task PendingGroupCannotWriteOrDiscardAndDoesNotCompareNullIdentitiesAsClean()
    {
        using var f = Create(); f.First.Commands.BeginUndoGroup(); f.Edit(f.First, "pending");
        f.Owner.State.Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        var target = f.Target(FilePath("pending.docx"));
        var saved = await f.Owner.SaveTargetAsync(f.Host(f.A), target);
        saved.Written.Should().BeFalse(); File.Exists(target.Path).Should().BeFalse(); f.Owner.IsDirty.Should().BeTrue();
        (await f.Owner.CloseAsync(f.Host(f.A))).Should().BeTrue("non-last close does not discard the shared source");
        (await f.Owner.CloseAsync(f.Host(f.B))).Should().BeFalse(); f.Owner.IsDisposed.Should().BeFalse();
        f.Second.Commands.CommitUndoGroup("accepted"); f.Owner.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task UncertainSourceCanBePreservedButSaveDoesNotInventATrustedCheckpoint()
    {
        using var f = Create(); Action fail = () => f.First.Commands.Execute(new PartialFailure());
        fail.Should().Throw<InvalidOperationException>();
        var before = f.Owner.Editing.GetCommittedState(); before.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        var result = await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(FilePath("uncertain.docx")));
        result.Written.Should().BeTrue(); f.Owner.IsDirty.Should().BeTrue(); f.Owner.SavedIdentity.Should().BeNull();
        f.Owner.Editing.GetCommittedState().Should().Be(before, "saving is not a trusted external mutation attestation");
        f.Owner.Editing.RecordExternalMutation();
        (await f.Owner.SaveAsync(f.Host(f.B))).Written.Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCopyLeavesCanonicalPathFenceAndSavepointUntouched()
    {
        using var f = Create(); var original = FilePath("original.docx");
        await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(original)); var identity = f.Owner.SavedIdentity; var fence = f.Owner.SourceLastWriteTimeUtc;
        f.Edit(f.Second, "copy"); var copy = FilePath("copy.docx");
        var result = await f.Owner.SaveTargetAsync(f.Host(f.B), f.Target(copy), DocumentSaveExecutionKind.SaveCopy);
        result.Written.Should().BeTrue(); result.Adopted.Should().BeFalse(); f.Owner.CurrentPath.Should().Be(original);
        f.Owner.SourceLastWriteTimeUtc.Should().Be(fence); f.Owner.SavedIdentity.Should().Be(identity); f.Owner.IsDirty.Should().BeTrue();
        Paragraphs(DocxReader.Read(original)).Should().Equal("base"); Paragraphs(DocxReader.Read(copy)).Should().Equal("base", "copy");
    }

    [Fact]
    public async Task RetiredOrForeignOperationHostNeverWritesAndPickerIsRecheckedAfterAwait()
    {
        using var f = Create(); using var other = Create(); var target = f.Target(FilePath("stale.docx"));
        (await f.Owner.SaveTargetAsync(f.Host(other.A), target)).Written.Should().BeFalse();
        var entered = Ready(); var answer = Answer<DocumentSaveTarget?>(); var live = true;
        var host = f.Host(f.A) with { IsCurrent = () => live, ChooseSaveTargetAsync = async _ => { entered.SetResult(); return await answer.Task; } };
        var save = f.Owner.SaveAsAsync(host); await entered.Task; live = false; answer.SetResult(target);
        (await save).Outcome.Should().Be(DocumentFileExecutionOutcome.Canceled); File.Exists(target.Path).Should().BeFalse(); f.Owner.CurrentPath.Should().BeNull();
    }

    [Fact]
    public async Task CancellationAfterDiskWritePreservesAdoptionButDoesNotCompleteLastClose()
    {
        using var cancel = new CancellationTokenSource(); var adapter = new HookedAdapter(cancel.Cancel); using var f = Create(adapter);
        await f.Owner.CloseAsync(f.Host(f.A)); f.Edit(f.Second, "written"); var path = FilePath("late-cancel.docx");
        var host = f.Host(f.B) with { ConfirmCloseAsync = _ => ValueTask.FromResult(SaveChangesPrompt.Save),
            ChooseSaveTargetAsync = _ => ValueTask.FromResult<DocumentSaveTarget?>(f.Target(path)) };
        (await f.Owner.CloseAsync(host, cancel.Token)).Should().BeFalse(); f.Owner.CurrentPath.Should().Be(path);
        f.Owner.IsDirty.Should().BeFalse(); f.Owner.WindowCount.Should().Be(1); f.Owner.IsDisposed.Should().BeFalse();
        Paragraphs(DocxReader.Read(path)).Should().Equal("base", "written");
    }

    [Fact]
    public async Task NonLastCloseDoesNotPromptOrStopAutosaveAndTheLastCancelKeepsTheOwner()
    {
        using var f = Create(); f.Edit(f.First, "unsaved"); var prompts = 0;
        var first = f.Host(f.A) with { ConfirmCloseAsync = _ => { prompts++; return ValueTask.FromResult(SaveChangesPrompt.Cancel); } };
        (await f.Owner.CloseAsync(first)).Should().BeTrue(); prompts.Should().Be(0); f.DisposedRegistrations.Should().Be(0);
        var last = f.Host(f.B) with { ConfirmCloseAsync = _ => { prompts++; return ValueTask.FromResult(SaveChangesPrompt.Cancel); } };
        (await f.Owner.CloseAsync(last)).Should().BeFalse(); prompts.Should().Be(1); f.Owner.WindowCount.Should().Be(1);
        f.Owner.IsDisposed.Should().BeFalse(); f.DisposedRegistrations.Should().Be(0);
        (await f.Owner.CloseAsync(f.Host(f.B))).Should().BeTrue(); f.Owner.IsDisposed.Should().BeTrue(); f.DisposedRegistrations.Should().Be(1);
    }

    [Fact]
    public async Task LastCloseCurrentnessCallbackCannotIntroduceAnUnconfirmedAcceptedEdit()
    {
        using var baseline = Create(); (await baseline.Owner.CloseAsync(baseline.Host(baseline.A))).Should().BeTrue();
        var baselineReads = 0;
        (await baseline.Owner.CloseAsync(baseline.Host(baseline.B) with
        { IsCurrent = () => { baselineReads++; return true; } })).Should().BeTrue();
        baselineReads.Should().BeGreaterThan(0);
        var unconfirmedLateInjections = 0;
        for (var injectAt = 1; injectAt <= baselineReads; injectAt++)
        {
            using var f = Create(); (await f.Owner.CloseAsync(f.Host(f.A))).Should().BeTrue();
            f.Owner.IsDirty.Should().BeFalse(); var reads = 0; var injected = false;
            string[]? approvedParagraphs = null;
            var host = f.Host(f.B) with
            {
                IsCurrent = () =>
                {
                    if (++reads == injectAt) { f.Edit(f.Second, "late-currentness-edit"); injected = true; }
                    return true;
                },
                ConfirmCloseAsync = _ =>
                {
                    // This is the actual discard decision, not a guessed lifetime-check count.
                    approvedParagraphs = Paragraphs(f.Owner.Document).ToArray();
                    return ValueTask.FromResult(SaveChangesPrompt.DontSave);
                }
            };
            var closed = await f.Owner.CloseAsync(host);
            injected.Should().BeTrue($"the measured currentness read {injectAt} must actually run");
            var currentParagraphs = Paragraphs(f.Owner.Document).ToArray();
            currentParagraphs.Should().Equal("base", "late-currentness-edit");
            var editWasApproved = approvedParagraphs?.SequenceEqual(currentParagraphs) == true;
            if (!editWasApproved) unconfirmedLateInjections++;
            closed.Should().Be(editWasApproved, $"currentness read {injectAt} introduced an edit that requires explicit confirmation");
            f.Owner.IsDisposed.Should().Be(editWasApproved);
            f.Owner.WindowCount.Should().Be(editWasApproved ? 0 : 1);
            f.DisposedRegistrations.Should().Be(editWasApproved ? 1 : 0);
            if (!closed) f.Owner.IsDirty.Should().BeTrue();
        }
        unconfirmedLateInjections.Should().BeGreaterThan(0, "at least one late injection must be refused without a new discard decision");
    }

    [Fact]
    public async Task DelayedDiscardCannotDropNewAcceptedEditsOrStopTheRecoverySession()
    {
        using var f = Create(); await f.Owner.CloseAsync(f.Host(f.A)); f.Edit(f.Second, "before");
        var entered = Ready(); var answer = Answer<SaveChangesPrompt>();
        var close = f.Owner.CloseAsync(f.Host(f.B) with { ConfirmCloseAsync = async _ => { entered.SetResult(); return await answer.Task; } });
        await entered.Task; f.Edit(f.Second, "later"); answer.SetResult(SaveChangesPrompt.DontSave);
        (await close).Should().BeFalse(); f.Owner.IsDisposed.Should().BeFalse(); f.Owner.WindowCount.Should().Be(1);
        f.DisposedRegistrations.Should().Be(0); f.Owner.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task AcceptedEditAfterLastCloseSavePreventsClosingAndLeavesItsActualCheckpoint()
    {
        using var f = Create(); await f.Owner.CloseAsync(f.Host(f.A)); f.Edit(f.Second, "before"); var once = false;
        using var subscription = f.B.ObserveState(state => { if (state.Path is null || once) return; once = true; f.Edit(f.Second, "late"); });
        var path = FilePath("close-save.docx");
        var close = await f.Owner.CloseAsync(f.Host(f.B) with { ConfirmCloseAsync = _ => ValueTask.FromResult(SaveChangesPrompt.Save),
            ChooseSaveTargetAsync = _ => ValueTask.FromResult<DocumentSaveTarget?>(f.Target(path)) });
        close.Should().BeFalse(); f.Owner.IsDirty.Should().BeTrue(); f.Owner.IsDisposed.Should().BeFalse();
        Paragraphs(DocxReader.Read(path)).Should().Equal("base", "before");
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task ClosingTheOriginalWindowKeepsOneAutosaveAndCanonicalHistoryWithoutItsObserver()
    {
        using var f = Create(); f.CreatedSessions.Should().Be(1); f.CreatedRegistrations.Should().Be(1);
        f.Owner.WindowCount.Should().Be(2); var extra = new DocumentEditingSession();
        using var split = f.Owner.Editing.AttachBodyView(extra); f.Owner.WindowCount.Should().Be(2);
        var weak = InstallObserver(f.A); f.Edit(f.First, "A");
        (await f.Owner.CloseAsync(f.Host(f.A))).Should().BeTrue(); f.FirstLease.Dispose(); f.First.LoadDocument(Document("other"));
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); weak.IsAlive.Should().BeFalse();
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.Document.PlainText.Should().Be("base");
        f.Second.Commands.Redo().Should().BeTrue(); f.Owner.Document.PlainText.Should().Contain("A");
        f.CreatedSessions.Should().Be(1); f.DisposedRegistrations.Should().Be(0);
        f.Owner.Snapshot(); File.Exists(f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId)).Should().BeTrue();
        (await f.Owner.CloseAsync(f.Host(f.B))).Should().BeTrue(); f.DisposedRegistrations.Should().Be(1);
        File.Exists(f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId)).Should().BeFalse(); split.IsCurrent.Should().BeFalse();
    }

    [Fact]
    public async Task BusyOrPendingAutosaveDoesNotAdvanceTheSuccessfulSnapshotGeneration()
    {
        using var f = Create(new PlainTextFileAdapter()); f.Edit(f.First, "dirty"); var entered = Ready(); var answer = Answer<bool>();
        var target = f.Target(FilePath("busy.txt")); f.Persistence.BuildSaveCompatibilityPlan(f.Owner.Document, target).RequiresConfirmation.Should().BeTrue();
        var saving = f.Owner.SaveTargetAsync(f.Host(f.A) with { ConfirmCompatibilityAsync = async (_, _) => { entered.SetResult(); return await answer.Task; } }, target);
        await entered.Task; f.Tick!(); File.Exists(f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId)).Should().BeFalse(); answer.SetResult(false);
        (await saving).Succeeded.Should().BeFalse(); f.Tick!();
        Paragraphs(DocxReader.Read(f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId))).Should().Equal("base", "dirty");
    }

    [Fact]
    public async Task StableUncertainSourceCanBeExplicitlyDiscardedWithoutCallingItClean()
    {
        using var f = Create(); await f.Owner.CloseAsync(f.Host(f.A));
        Action fail = () => f.Second.Commands.Execute(new PartialFailure()); fail.Should().Throw<InvalidOperationException>();
        f.Owner.State.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); f.Owner.IsDirty.Should().BeTrue();
        (await f.Owner.CloseAsync(f.Host(f.B))).Should().BeTrue(); f.Owner.IsDisposed.Should().BeTrue();
        f.DisposedRegistrations.Should().Be(1);
    }

    [Fact]
    public async Task AnotherUncertainReceiptDuringDiscardPromptPreventsDiscard()
    {
        using var f = Create(); await f.Owner.CloseAsync(f.Host(f.A));
        Action fail = () => f.Second.Commands.Execute(new PartialFailure()); fail.Should().Throw<InvalidOperationException>();
        var before = f.Owner.Editing.GetCommittedState(); var entered = Ready(); var answer = Answer<SaveChangesPrompt>();
        var closing = f.Owner.CloseAsync(f.Host(f.B) with { ConfirmCloseAsync = async _ => { entered.SetResult(); return await answer.Task; } });
        await entered.Task; f.Edit(f.Second, "more");
        var after = f.Owner.Editing.GetCommittedState(); after.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        after.Identity.Should().BeNull(); before.Identity.Should().BeNull(); answer.SetResult(SaveChangesPrompt.DontSave);
        (await closing).Should().BeFalse(); f.Owner.IsDisposed.Should().BeFalse(); f.DisposedRegistrations.Should().Be(0);
    }

    [Fact]
    public async Task MetadataFailureAfterRealWriteIsReportedWithoutPartialPathAdoptionOrFalseClean()
    {
        var probeFailure = false; using var f = Create(metadata: path => probeFailure ? throw new IOException("metadata unavailable") : File.GetLastWriteTimeUtc(path));
        var original = FilePath("metadata-original.docx"); await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(original));
        var fence = f.Owner.SourceLastWriteTimeUtc; f.Edit(f.Second, "written"); probeFailure = true;
        var destination = FilePath("metadata-saved.docx"); var result = await f.Owner.SaveTargetAsync(f.Host(f.B), f.Target(destination));
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed); result.Written.Should().BeTrue(); result.Adopted.Should().BeFalse();
        result.Exception.Should().BeOfType<IOException>(); f.Owner.CurrentPath.Should().Be(original); f.Owner.SourceLastWriteTimeUtc.Should().Be(fence);
        f.Owner.SavedIdentity.Should().BeNull(); f.Owner.IsDirty.Should().BeTrue();
        Paragraphs(DocxReader.Read(destination)).Should().Equal("base", "written");
        f.Second.Commands.Undo().Should().BeTrue(); f.Owner.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task ExplicitCleanSaveStillChecksTheExistingExternalWriteFence()
    {
        using var f = Create(); var path = FilePath("clean-save.docx"); await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(path));
        f.Owner.IsDirty.Should().BeFalse(); var stamp = f.Owner.SourceLastWriteTimeUtc!.Value;
        DocxWriter.Write(Document("external"), path); File.SetLastWriteTimeUtc(path, stamp.AddMinutes(1));
        var result = await f.Owner.SaveAsync(f.Host(f.B)); result.Outcome.Should().Be(DocumentFileExecutionOutcome.ExternalWriteConflict);
        result.Written.Should().BeFalse(); Paragraphs(DocxReader.Read(path)).Should().Equal("external");
        f.Owner.SourceLastWriteTimeUtc.Should().Be(stamp);
    }

    [Fact]
    public async Task FailedWriterKeepsTheOriginalPathFenceAndSavedIdentity()
    {
        var fail = false; var adapter = new HookedAdapter(() => { if (fail) throw new IOException("writer failed"); }); using var f = Create(adapter);
        var original = FilePath("error-original.docx"); await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(original));
        var identity = f.Owner.SavedIdentity; var stamp = f.Owner.SourceLastWriteTimeUtc; f.Edit(f.Second, "unsaved"); fail = true;
        var target = FilePath("error-new.docx"); var result = await f.Owner.SaveTargetAsync(f.Host(f.B), f.Target(target));
        result.Outcome.Should().Be(DocumentFileExecutionOutcome.Failed); result.Written.Should().BeFalse(); result.Adopted.Should().BeFalse();
        f.Owner.CurrentPath.Should().Be(original); f.Owner.SourceLastWriteTimeUtc.Should().Be(stamp); f.Owner.SavedIdentity.Should().Be(identity);
        File.Exists(target).Should().BeFalse(); Paragraphs(DocxReader.Read(original)).Should().Equal("base"); f.Owner.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task ReadOnlyExistingSaveUsesTheCurrentInvocationsPickerForAWritableNewTarget()
    {
        var source = FilePath("read-only-source.docx"); DocxWriter.Write(Document("base"), source);
        using var f = Create(origin: new(source, IsReadOnly: true, LastWriteTimeUtc: File.GetLastWriteTimeUtc(source)));
        f.Edit(f.First, "changed"); var picked = FilePath("writable.docx"); var pickerCalls = 0;
        var result = await f.Owner.SaveAsync(f.Host(f.B) with { ChooseSaveTargetAsync = _ =>
        { pickerCalls++; return ValueTask.FromResult<DocumentSaveTarget?>(f.Target(picked)); } });
        result.Succeeded.Should().BeTrue(); pickerCalls.Should().Be(1); f.Owner.CurrentPath.Should().Be(picked); f.Owner.IsReadOnly.Should().BeFalse();
        Paragraphs(DocxReader.Read(source)).Should().Equal("base"); Paragraphs(DocxReader.Read(picked)).Should().Equal("base", "changed");
    }

    [Fact]
    public async Task AChosenDuplicateExtensionWriterRemainsTheCanonicalSaveAffinity()
    {
        var firstWrites = 0; var chosenWrites = 0;
        var first = new HookedAdapter(() => firstWrites++); var chosen = new HookedAdapter(() => chosenWrites++);
        using var f = Create(first); var path = FilePath("affinity.docx");
        var target = new DocumentSaveTarget(path, chosen, ((IDocumentFileAdapter)chosen).Formats.Single());
        (await f.Owner.SaveTargetAsync(f.Host(f.A), target)).Succeeded.Should().BeTrue();
        f.Edit(f.Second, "later"); (await f.Owner.SaveAsync(f.Host(f.B))).Succeeded.Should().BeTrue();
        firstWrites.Should().Be(0); chosenWrites.Should().Be(2); Paragraphs(DocxReader.Read(path)).Should().Equal("base", "later");
    }

    [Fact]
    public async Task SuccessfulStrictSavePreservesItsFormatAndFutureWriterChoice()
    {
        var strict = DocxFileAdapter.Strict(); using var f = Create(strict); var path = FilePath("strict.docx");
        (await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(path))).Succeeded.Should().BeTrue();
        f.Owner.Document.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        f.Edit(f.Second, "strict"); (await f.Owner.SaveAsync(f.Host(f.B))).Succeeded.Should().BeTrue();
        DocxReader.Read(path).Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
    }

    [Fact]
    public async Task TwoWindowSavesSerializeTheirActualWritesAndPathAdoption()
    {
        using var f = Create(new PlainTextFileAdapter()); f.Edit(f.First, "written");
        var firstPath = FilePath("serialized-first.txt"); var secondPath = FilePath("serialized-second.txt");
        var entered = Ready(); var answer = Answer<bool>(); var secondPrompts = 0;
        var first = f.Owner.SaveTargetAsync(f.Host(f.A) with { ConfirmCompatibilityAsync = async (_, _) =>
        { entered.SetResult(); return await answer.Task; } }, f.Target(firstPath));
        await entered.Task;
        var second = f.Owner.SaveTargetAsync(f.Host(f.B) with { ConfirmCompatibilityAsync = (_, _) =>
        { secondPrompts++; File.Exists(firstPath).Should().BeTrue(); return ValueTask.FromResult(true); } }, f.Target(secondPath));
        second.IsCompleted.Should().BeFalse(); secondPrompts.Should().Be(0); answer.SetResult(true);
        (await first).Written.Should().BeTrue(); (await second).Written.Should().BeTrue();
        secondPrompts.Should().Be(1); f.Owner.CurrentPath.Should().Be(secondPath); f.Owner.IsDirty.Should().BeFalse();
        File.ReadAllText(firstPath).Should().Contain("written"); File.ReadAllText(secondPath).Should().Contain("written");
    }

    [Fact]
    public async Task AReentrantEarlierWindowObserverCannotSendAHistoricalDirtyStateToALaterWindow()
    {
        using var f = Create(); await f.Owner.SaveTargetAsync(f.Host(f.A), f.Target(FilePath("current-state.docx")));
        var undo = false; var later = new List<bool>();
        using var first = f.A.ObserveState(state =>
        { if (!state.IsDirty || undo) return; undo = true; f.Second.Commands.Undo().Should().BeTrue(); });
        using var second = f.B.ObserveState(state => later.Add(state.IsDirty));
        f.Edit(f.First, "temporary"); undo.Should().BeTrue();
        later.Should().NotBeEmpty().And.OnlyContain(dirty => !dirty); f.Owner.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void RejectedDisposedAuthorityNeverConstructsAnAutosaveSessionOrRegistration()
    {
        var editing = new OpenDocumentEditingSession(Document("base")); editing.Dispose();
        var created = 0; var registered = 0;
        Action construct = () => new OpenDocumentFileSession(editing, new(), autosave: new(ports =>
        { created++; return new FreeWAutosaveSession(ports, new AutosaveSnapshotStore(_temporary.Path)); }, (_, _, _) =>
        { registered++; return new Registration(() => { }); }));
        construct.Should().Throw<InvalidOperationException>(); created.Should().Be(0); registered.Should().Be(0);
    }

    [Fact]
    public void ReentrantFactoryRetirementDisposesItsCreatedAutosaveAndNeverRegistersScheduling()
    {
        using var editing = new OpenDocumentEditingSession(Document("base")); var store = new AutosaveSnapshotStore(_temporary.Path);
        FreeWAutosaveSession? created = null; var registrations = 0;
        Action construct = () => new OpenDocumentFileSession(editing, new(), autosave: new(ports =>
        { created = new FreeWAutosaveSession(ports, store); editing.Dispose(); return created; }, (_, _, _) =>
        { registrations++; return new Registration(() => { }); }));
        construct.Should().Throw<InvalidOperationException>(); created.Should().NotBeNull(); registrations.Should().Be(0);
        using var released = store.TryAcquireOwnershipLock(created!.SnapshotId); released.Should().NotBeNull();
    }

    [Fact]
    public void SchedulingSetupFailureReleasesTheAutosaveLockAndSubscriptionWithoutTakingCallerAuthority()
    {
        using var editing = new OpenDocumentEditingSession(Document("base")); var store = new AutosaveSnapshotStore(_temporary.Path);
        FreeWAutosaveSession? created = null;
        Action construct = () => new OpenDocumentFileSession(editing, new(), autosave: new(ports =>
        { created = new FreeWAutosaveSession(ports, store); return created; }, (_, _, _) => throw new IOException("scheduling failed")));
        construct.Should().Throw<IOException>();
        editing.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        using var released = store.TryAcquireOwnershipLock(created!.SnapshotId); released.Should().NotBeNull();
        var view = new DocumentEditingSession(); using var lease = editing.AttachBodyView(view);
        view.Commands.Execute(new InsertParagraphCommand(1, new Paragraph("still caller-owned")));
        editing.Document.Blocks.Count.Should().Be(2);
    }

    [Fact]
    public void WhitespaceOriginIsPathlessAndDoesNotCarryAReadOnlySourceMarker()
    {
        using var f = Create(origin: new("  \t\n", IsReadOnly: true, LastWriteTimeUtc: DateTime.UtcNow));
        f.Owner.CurrentPath.Should().BeNull(); f.Owner.IsReadOnly.Should().BeFalse(); f.Owner.IsDirty.Should().BeFalse();
        f.Owner.SourceLastWriteTimeUtc.Should().BeNull();
    }

    [Fact]
    public void NoteAndSplitLeaseChurnNeverChangesTopLevelMembershipOrCreatesAnotherAutosave()
    {
        using var f = Create(); var note = new Paragraph("note");
        f.Owner.Document.Footnotes[7] = new Footnote(7) { Content = { note } };
        f.Owner.Editing.RecordExternalMutation();
        var noteView = new DocumentEditingSession(); var splitView = new DocumentEditingSession();
        using (f.Owner.Editing.AttachNoteView(noteView, new TextDocument(), 7, true))
        using (f.Owner.Editing.AttachBodyView(splitView))
        {
            f.Owner.Editing.AttachedViewCount.Should().Be(4); f.Owner.WindowCount.Should().Be(2);
            f.CreatedSessions.Should().Be(1); f.CreatedRegistrations.Should().Be(1);
        }
        f.Owner.Editing.AttachedViewCount.Should().Be(2); f.Owner.WindowCount.Should().Be(2);
        f.DisposedRegistrations.Should().Be(0);
    }

    [Fact]
    public async Task OneDocumentEmergencyRegistrationSurvivesFirstWindowCloseAndSnapshotsTheCanonicalSource()
    {
        using var f = Create(); f.Edit(f.First, "first"); f.Tick!();
        (await f.Owner.CloseAsync(f.Host(f.A))).Should().BeTrue(); f.FirstLease.Dispose(); f.First.LoadDocument(Document("other"));
        f.Edit(f.Second, "peer"); f.Emergency!();
        Paragraphs(DocxReader.Read(f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId))).Should().Equal("base", "first", "peer");
        f.CreatedSessions.Should().Be(1); f.CreatedRegistrations.Should().Be(1); f.DisposedRegistrations.Should().Be(0);
    }

    [Fact]
    public void UnconfirmedDisposalPreservesDirtyRecoveryRatherThanPretendingTheLastCloseSucceeded()
    {
        using var f = Create(); f.Edit(f.First, "recoverable"); f.Tick!();
        var path = f.Store.GetSnapshotPath(f.Owner.AutosaveSnapshotId); File.Exists(path).Should().BeTrue();
        f.Owner.Dispose(); f.Owner.IsDisposed.Should().BeTrue(); f.DisposedRegistrations.Should().Be(1);
        f.A.IsCurrent.Should().BeFalse(); f.B.IsCurrent.Should().BeFalse();
        Paragraphs(DocxReader.Read(path)).Should().Equal("base", "recoverable");
        using var released = f.Store.TryAcquireOwnershipLock(f.Owner.AutosaveSnapshotId); released.Should().NotBeNull();
    }

    private Fixture Create(IDocumentFileAdapter? adapter = null, OpenDocumentFileOrigin? origin = null,
        Func<string, DateTime>? metadata = null) => new(_temporary.Path, adapter ?? new DocxFileAdapter(), origin, metadata);
    private string FilePath(string name) => Path.Combine(_temporary.Path, name);
    private static TaskCompletionSource Ready() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> Answer<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TextDocument Document(string text) { var d = new TextDocument(); d.Blocks.Add(new Paragraph(text)); return d; }
    private static IEnumerable<string> Paragraphs(TextDocument d) => d.Blocks.OfType<Paragraph>().Select(p => p.PlainText);
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference InstallObserver(OpenDocumentFileWindow window)
    { var probe = new Observer(); window.ObserveState(probe.Update); return new WeakReference(probe); }
    private sealed class Observer { public void Update(OpenDocumentFileState state) { } }
    private sealed class Registration(Action dispose) : IDisposable { public void Dispose() => dispose(); }
    private sealed class Fixture : IDisposable
    {
        public OpenDocumentFileSession Owner { get; }
        public DocumentPersistenceWorkflow Persistence { get; }
        public AutosaveSnapshotStore Store { get; }
        public IDocumentFileAdapter Adapter { get; }
        public OpenDocumentFileWindow A { get; }
        public OpenDocumentFileWindow B { get; }
        public DocumentEditingSession First { get; } = new();
        public DocumentEditingSession Second { get; } = new();
        public DocumentEditingViewLease FirstLease { get; }
        private readonly DocumentEditingViewLease _secondLease;
        public int CreatedSessions { get; private set; }
        public int CreatedRegistrations { get; private set; }
        public int DisposedRegistrations { get; private set; }
        public Action? Tick { get; private set; }
        public Action? Emergency { get; private set; }
        public Fixture(string directory, IDocumentFileAdapter adapter, OpenDocumentFileOrigin? origin, Func<string, DateTime>? metadata)
        {
            Adapter = adapter; Persistence = new([adapter]); Store = new(Path.Combine(directory, Guid.NewGuid().ToString("N")));
            Owner = new(new(Document("base")), Persistence, origin, new(ports =>
            { CreatedSessions++; return new FreeWAutosaveSession(ports, Store); }, (_, tick, emergency) =>
            { CreatedRegistrations++; Tick = tick; Emergency = emergency; return new Registration(() => DisposedRegistrations++); }),
                metadata is null ? null : new OpenDocumentFileMetadataPorts(metadata));
            A = Owner.AttachWindow(); B = Owner.AttachWindow();
            FirstLease = Owner.Editing.AttachBodyView(First); _secondLease = Owner.Editing.AttachBodyView(Second);
        }
        public OpenDocumentFileOperationHost Host(OpenDocumentFileWindow window) => new(window, () => true,
            ConfirmCompatibilityAsync: (_, _) => ValueTask.FromResult(true),
            ConfirmExternalOverwriteAsync: (_, _) => ValueTask.FromResult(false),
            ConfirmCloseAsync: _ => ValueTask.FromResult(SaveChangesPrompt.DontSave));
        public DocumentSaveTarget Target(string path) => new(path, Adapter, Adapter.Formats.First(format => format.Extension == Adapter.Extension));
        public void Edit(DocumentEditingSession view, string text) => view.Commands.Execute(new InsertParagraphCommand(Owner.Document.Blocks.Count, new Paragraph(text)));
        public void Dispose() { FirstLease.Dispose(); _secondLease.Dispose(); Owner.Dispose(); }
    }
    private sealed class PartialFailure : IDocumentCommand
    {
        public string Label => "partial source failure";
        public void Apply(IDocumentCommandContext context) { context.Document.Blocks.Add(new Paragraph("residue")); throw new InvalidOperationException("source failed"); }
        public void Revert(IDocumentCommandContext context) => throw new InvalidOperationException("source rollback failed");
    }
    private sealed class HookedAdapter(Action before) : IDocumentFileAdapter
    {
        private readonly DocxFileAdapter _inner = new();
        public string Extension => _inner.Extension;
        public string FormatName => _inner.FormatName;
        public TextDocument Load(Stream stream) => _inner.Load(stream);
        public void Save(TextDocument document, Stream stream) { before(); _inner.Save(document, stream); }
    }
}
