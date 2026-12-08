using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless;
using Free.Shared.AppServices;

namespace Free.Shared.Shell.Avalonia.Tests;

public sealed class AvaloniaOwnedAutosaveTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(ShellHeadlessApp).Assembly);
    private static readonly AutosaveRecoveryProfile Profile = new(
        new AutosaveRecoveryPromptText("TestApp", "documents"), "a document",
        new AutosaveRecoveryTextDefaults("Recovery", "Recover", "Skip", "No drafts", "Recovery failed: {0}", "recovering a draft"));
    private readonly TestTemporaryDirectory _temporary = new("OwnedAutosaveTests_");
    private readonly Dictionary<string, byte[]> _originalFiles = [];

    [Fact]
    public Task RuntimeRegistersOneSourceAndReusesTheSharedScheduledAndEmergencyBridge() => OnUiThread(async _ =>
    {
        Action? scheduled = null;
        var periodic = 0;
        var emergency = 0;
        var loops = 0;
        var before = AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount;
        using var runtime = new AvaloniaAutosaveRuntime<RuntimeScope>(
            TimeSpan.FromDays(1), () => periodic++, () => emergency++,
            (interval, callback) =>
            {
                loops++;
                scheduled = callback;
                return new AutosavePeriodicTaskLoop(interval, callback);
            });

        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before);
        runtime.RegisterEmergencySnapshots();
        runtime.RegisterEmergencySnapshots();
        runtime.Start();
        runtime.Start();
        loops.Should().Be(1);
        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before + 1);
        scheduled.Should().NotBeNull();
        scheduled!();
        AvaloniaAutosaveRuntime<RuntimeScope>.TrySnapshotAll();
        periodic.Should().Be(1);
        emergency.Should().Be(1);

        await runtime.StopAsync();
        runtime.Dispose();
        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before);
        AvaloniaAutosaveRuntime<RuntimeScope>.TrySnapshotAll();
        emergency.Should().Be(1, "a disposed document must leave the process-wide emergency registry");
    });

    [Fact]
    public Task RuntimeFanOutKeepsIndependentDocumentSourcesAndReleasesEachRegistration() => OnUiThread(async _ =>
    {
        var healthy = 0;
        var before = AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount;
        using var failed = new AvaloniaAutosaveRuntime<RuntimeScope>(TimeSpan.FromDays(1), () => { },
            () => throw new InvalidOperationException("snapshot failed"));
        using var live = new AvaloniaAutosaveRuntime<RuntimeScope>(TimeSpan.FromDays(1), () => { }, () => healthy++);
        failed.RegisterEmergencySnapshots();
        live.RegisterEmergencySnapshots();
        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before + 2);

        AvaloniaAutosaveRuntime<RuntimeScope>.TrySnapshotAll();
        healthy.Should().Be(1);
        failed.Dispose();
        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before + 1);
        AvaloniaAutosaveRuntime<RuntimeScope>.TrySnapshotAll();
        healthy.Should().Be(2);
        live.Dispose();
        AvaloniaAutosaveRuntime<RuntimeScope>.ActiveCount.Should().Be(before);
        await Task.CompletedTask;
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AwaitedPromptCannotTurnAStaleStartupInvocationIntoADeclineOrRestore(bool accepted) => OnUiThread(async owner =>
    {
        var plan = CreatePlan("prompt-stale");
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = true;
        var restores = 0;
        var dialogs = new RecordingDialogs();
        var pending = Run(owner, [plan], () => current, (_, _) =>
        {
            restores++;
            return Task.FromResult(AutosaveRecoveryOperationOutcome.Succeeded);
        }, manual: false, _ => new ValueTask<bool>(answer.Task), dialogs);

        pending.IsCompleted.Should().BeFalse();
        current = false;
        answer.SetResult(accepted);
        (await pending).Should().BeFalse();
        restores.Should().Be(0);
        AssertKept(plan);
        dialogs.Events.Should().BeEmpty();
    });

    [Fact]
    public Task AwaitedOperationCannotCompleteRecoveryForARetargetedInvocation() => OnUiThread(async owner =>
    {
        var plan = CreatePlan("operation-stale");
        var completion = new TaskCompletionSource<AutosaveRecoveryOperationOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = true;
        var restores = 0;
        var dialogs = new RecordingDialogs();
        var pending = Run(owner, [plan], () => current, (_, _) =>
        {
            restores++;
            return completion.Task;
        }, manual: true, _ => ValueTask.FromResult(true), dialogs);

        restores.Should().Be(1);
        pending.IsCompleted.Should().BeFalse();
        current = false;
        completion.SetResult(AutosaveRecoveryOperationOutcome.Succeeded);
        (await pending).Should().BeFalse();
        AssertKept(plan);
        dialogs.Events.Should().BeEmpty();
    });

    [Theory]
    [InlineData(AutosaveRecoveryOperationOutcome.Canceled)]
    [InlineData(AutosaveRecoveryOperationOutcome.Failed)]
    public Task ValidWindowAdoptionFailureDoesNotClaimTheSnapshotIsCorrupt(AutosaveRecoveryOperationOutcome outcome) => OnUiThread(async owner =>
    {
        var plan = CreatePlan("not-adopted");
        var calls = 0;
        var dialogs = new RecordingDialogs();
        var recovered = await Run(owner, [plan], () => true, async (_, _) =>
        {
            calls++;
            await Task.Yield();
            return outcome;
        }, manual: true, _ => ValueTask.FromResult(true), dialogs);

        recovered.Should().BeFalse();
        calls.Should().Be(1);
        AssertKept(plan);
        if (outcome == AutosaveRecoveryOperationOutcome.Canceled)
            dialogs.Events.Should().BeEmpty();
    });

    [Fact]
    public Task CancellationThrownByTheAwaitedOperationIsSilentAndKeepsTheCandidate() => OnUiThread(async owner =>
    {
        var plan = CreatePlan("canceled");
        var dialogs = new RecordingDialogs();
        var result = await Run(owner, [plan], () => true, async (_, _) =>
        {
            await Task.Yield();
            throw new OperationCanceledException("invocation retired");
        }, manual: true, _ => ValueTask.FromResult(true), dialogs);

        result.Should().BeFalse();
        AssertKept(plan);
        dialogs.Events.Should().BeEmpty();
    });

    [Fact]
    public Task SuccessfulAsyncAdoptionAdvancesTheInvocationOnceAndDoesNotRegrowADirtyGate() => OnUiThread(async owner =>
    {
        var first = CreatePlan("adopted");
        var second = CreatePlan("new-window");
        object currentOwner = new();
        var expectedOwner = currentOwner;
        var adoptions = 0;
        var dirtyGates = 0;
        var routes = new List<(string, bool)>();
        var offers = new List<AutosaveRecoveryOffer>();
        var dialogs = new RecordingDialogs();

        var recovered = await Run(owner, [first, second], () => ReferenceEquals(currentOwner, expectedOwner), async (plan, useCurrent) =>
        {
            routes.Add((plan.DisplayName, useCurrent));
            if (useCurrent) dirtyGates++; // The real product file-operation callback owns this gate.
            await Task.Yield();
            if (useCurrent)
            {
                currentOwner = new object();
                expectedOwner = currentOwner; // Only the accepted operation advances its captured owner.
                adoptions++;
            }
            return AutosaveRecoveryOperationOutcome.Succeeded;
        }, manual: true, offer =>
        {
            offers.Add(offer);
            return ValueTask.FromResult(true);
        }, dialogs);

        recovered.Should().BeTrue();
        routes.Should().Equal(("adopted", true), ("new-window", false));
        offers.Should().HaveCount(2).And.OnlyContain(offer => offer.PromptMode == AutosaveRecoveryPromptMode.Manual);
        adoptions.Should().Be(1);
        dirtyGates.Should().Be(1);
        AssertRemoved(first);
        AssertRemoved(second);
        dialogs.Events.Should().BeEmpty();
    });

    [Fact]
    public Task ExplicitStartupDeclineStillDiscardsOnlyItsOwnCandidate() => OnUiThread(async owner =>
    {
        var declined = CreatePlan("declined");
        var other = CreatePlan("unoffered");
        var restores = 0;
        var result = await Run(owner, [declined], () => true, (_, _) =>
        {
            restores++;
            return Task.FromResult(AutosaveRecoveryOperationOutcome.Succeeded);
        }, manual: false, _ => ValueTask.FromResult(false), new RecordingDialogs());

        result.Should().BeFalse();
        restores.Should().Be(0);
        AssertRemoved(declined);
        AssertKept(other);
    });

    private static Task<bool> Run(Window owner, IReadOnlyList<AutosaveRecoveryPlan> plans, Func<bool> isCurrent,
        Func<AutosaveRecoveryPlan, bool, Task<AutosaveRecoveryOperationOutcome>> recoverAsync, bool manual,
        Func<AutosaveRecoveryOffer, ValueTask<bool>> promptAsync, RecordingDialogs dialogs) =>
        AvaloniaAutosaveRecoveryHost.RecoverOwnedAsync(owner, Profile, () => plans, () => false, isCurrent,
            recoverAsync, manual, null, promptAsync, dialogs);

    private AutosaveRecoveryPlan CreatePlan(string name)
    {
        var store = new AutosaveSnapshotStore(_temporary.Path);
        var snapshot = store.GetSnapshotPath(name);
        using (var stream = File.Create(snapshot))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            zip.CreateEntry("[Content_Types].xml");
            using var writer = new StreamWriter(zip.CreateEntry("payload.txt").Open());
            writer.Write(name);
        }
        var sidecarPath = store.GetSidecarPath(name);
        var sidecar = new AutosaveSidecar { SnapshotId = name, DisplayName = name, TimestampUtc = "2026-12-08T00:00:00Z" };
        File.WriteAllText(sidecarPath, AutosaveSnapshotStore.SerializeSidecar(sidecar));
        _originalFiles.Add(snapshot, File.ReadAllBytes(snapshot));
        _originalFiles.Add(sidecarPath, File.ReadAllBytes(sidecarPath));
        return new(new(snapshot, sidecarPath, sidecar), name);
    }

    private void AssertKept(AutosaveRecoveryPlan plan)
    {
        foreach (var path in new[] { plan.Candidate.SnapshotPath, plan.Candidate.SidecarPath })
        {
            File.Exists(path).Should().BeTrue("cancellation/adoption failure is not proof of snapshot corruption");
            File.ReadAllBytes(path).Should().Equal(_originalFiles[path]);
        }
    }

    private static void AssertRemoved(AutosaveRecoveryPlan plan)
    {
        File.Exists(plan.Candidate.SnapshotPath).Should().BeFalse();
        File.Exists(plan.Candidate.SidecarPath).Should().BeFalse();
    }

    private static Task OnUiThread(Func<Window, Task> action) => Session.Dispatch(async () =>
    {
        await action(new Window());
        return true;
    }, CancellationToken.None);

    public void Dispose() => _temporary.Dispose();
    private sealed class RuntimeScope { }

    private sealed class RecordingDialogs : IAvaloniaAutosaveRecoveryDialogs
    {
        public List<string> Events { get; } = [];
        public Task ShowNoCandidatesAsync(Window owner, string message, string title)
        {
            Events.Add("none");
            return Task.CompletedTask;
        }
        public Task ShowFailureAsync(Window owner, string message, string title)
        {
            Events.Add("failure");
            return Task.CompletedTask;
        }
    }
}
