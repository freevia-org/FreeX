extern alias ProductionAvalonia;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Avalonia.Headless;
using Free.Shared.AppServices;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RecoveryBookmarkMetadataRoundTripTests
{
    private const string SyntheticKind = "macos-security-scoped-bookmark";
    private const string SyntheticPayload = "synthetic-bookmark-token-never-resolve";
    private const string RecoveredText = "synthetic-unsaved-value";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ActualShippingAutosave_RetainsOpaqueOriginalGrantInRoundTrippedMetadata() => Run(async context =>
    {
        var snapshot = Snapshot(context);
        AssertRecoveredContent(context, snapshot.Candidate);
        snapshot.Candidate.Sidecar.OriginalFilePath.Should().Be(context.OriginalPath);
        context.WorkbookSession.CurrentFileAccessIdentity.Should().Be(context.ExpectedIdentity,
            "the original shipping session really carries the synthetic access identity before autosave");

        // The metadata contract is semantic: do not invent or pin the name of a future optional field.
        JsonStringValues(snapshot.Json).Should().Contain(SyntheticPayload,
            "autosave must retain the opaque token without decoding or obtaining a new grant");
        JsonStringValues(snapshot.Json).Should().Contain(SyntheticKind,
            "ordinary recovery Save to the original path needs the original access grant kind");
        var parsed = AutosaveSnapshotStore.TryDeserializeSidecar(snapshot.Json);
        parsed.Should().NotBeNull();
        var roundTrip = AutosaveSnapshotStore.SerializeSidecar(parsed!);
        JsonStringValues(roundTrip).Should().Contain(SyntheticKind).And.Contain(SyntheticPayload);
        var recovered = await LoadShippingCandidate(context, new AutosaveRecoveryCandidate(
            snapshot.Candidate.SnapshotPath, snapshot.Candidate.SidecarPath, parsed!));
        recovered.CurrentFileAccessIdentity.Should().Be(context.ExpectedIdentity);
    }, withBookmark: true);

    [Fact]
    public Task LegacyPathOnlySidecar_StillLoadsRealSnapshotWithOriginalPathAndName() => Run(context =>
    {
        var snapshot = Snapshot(context);
        using (var json = JsonDocument.Parse(snapshot.Json))
            json.RootElement.TryGetProperty("originalFileAccessIdentity", out _).Should().BeFalse(
                "path-only autosave metadata must retain its legacy JSON shape");
        var legacy = new AutosaveSidecar
        {
            OriginalFilePath = context.OriginalPath,
            DisplayName = snapshot.Candidate.Sidecar.DisplayName,
            TimestampUtc = snapshot.Candidate.Sidecar.TimestampUtc,
            SnapshotId = snapshot.Candidate.Sidecar.SnapshotId,
            DocumentId = snapshot.Candidate.Sidecar.DocumentId
        };
        var legacyJson = AutosaveSnapshotStore.SerializeSidecar(legacy);
        var parsed = AutosaveSnapshotStore.TryDeserializeSidecar(legacyJson);
        parsed.Should().NotBeNull();
        parsed!.OriginalFilePath.Should().Be(context.OriginalPath);
        JsonStringValues(legacyJson).Should().NotContain(SyntheticPayload);
        var candidate = new AutosaveRecoveryCandidate(snapshot.Candidate.SnapshotPath,
            snapshot.Candidate.SidecarPath, parsed);
        var recovered = AssertRecoveredContent(context, candidate);
        using var session = new WorkbookSessionFactory().Create(recovered, 500, 800);
        session.CurrentFilePath.Should().Be(context.OriginalPath);
        session.CurrentFileAccessIdentity.Should().NotBeNull();
        session.CurrentFileAccessIdentity!.HasBookmark.Should().BeFalse();
        return Task.CompletedTask;
    });

    [Fact]
    public Task UntitledAutosave_RemainsUntitledAndDoesNotInventAGrant() => Run(context =>
    {
        var snapshot = Snapshot(context);
        snapshot.Candidate.Sidecar.OriginalFilePath.Should().BeNull();
        JsonStringValues(snapshot.Json).Should().NotContain(SyntheticPayload);
        var recovered = AssertRecoveredContent(context, snapshot.Candidate);
        using var session = new WorkbookSessionFactory().Create(recovered, 500, 800);
        session.CurrentFilePath.Should().BeNull();
        session.CurrentFileAccessIdentity.Should().BeNull();
        return Task.CompletedTask;
    }, untitled: true);

    [Theory]
    [InlineData("42")]
    [InlineData("\"not-an-identity\"")]
    [InlineData("[]")]
    [InlineData("{\"LocalPath\":null,\"BookmarkKind\":\"scope\",\"BookmarkPayload\":\"token\"}")]
    [InlineData("{\"LocalPath\":7,\"BookmarkKind\":\"scope\",\"BookmarkPayload\":\"token\"}")]
    [InlineData("{\"LocalPath\":\"\",\"BookmarkKind\":\"scope\",\"BookmarkPayload\":\"token\"}")]
    public Task MalformedOptionalIdentity_KeepsRecoverableCandidateAndContent(string identityJson) => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var candidate = RewriteIdentity(context, snapshot, JsonNode.Parse(identityJson));
        candidate.Sidecar.OriginalFileAccessIdentity.Should().BeNull();
        var recovered = await LoadShippingCandidate(context, candidate);
        recovered.CurrentFileAccessIdentity!.HasBookmark.Should().BeFalse();
    }, withBookmark: true);

    [Theory]
    [InlineData("BookmarkKind")]
    [InlineData("BookmarkPayload")]
    public Task MalformedOptionalGrantMember_DoesNotInvalidateTheSidecar(string member) => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var identity = JsonSerializer.SerializeToNode(context.ExpectedIdentity)!.AsObject();
        identity[member] = JsonNode.Parse("[7]");
        var candidate = RewriteIdentity(context, snapshot, identity);
        candidate.Sidecar.OriginalFileAccessIdentity.Should().BeNull();
        var recovered = await LoadShippingCandidate(context, candidate);
        recovered.CurrentFileAccessIdentity!.HasBookmark.Should().BeFalse();
    }, withBookmark: true);

    [Fact]
    public Task MismatchedIdentity_IsNotRetargetedToTheRecoveredOriginal() => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var otherPath = Path.Combine(Path.GetDirectoryName(context.OriginalPath)!, "different.fxl");
        var mismatched = new WorkbookFileAccessIdentity(otherPath, SyntheticKind, SyntheticPayload);
        var candidate = RewriteIdentity(context, snapshot, JsonSerializer.SerializeToNode(mismatched));
        candidate.Sidecar.OriginalFileAccessIdentity.Should().BeNull();
        AutosaveSnapshotStore.SerializeSidecar(candidate.Sidecar).Should().NotContain(SyntheticPayload);
        var recovered = await LoadShippingCandidate(context, candidate);
        recovered.CurrentFileAccessIdentity!.LocalPath.Should().Be(context.OriginalPath);
        recovered.CurrentFileAccessIdentity.HasBookmark.Should().BeFalse();
    }, withBookmark: true);

    [Fact]
    public Task FileUriOriginal_MatchesLocalIdentityAndLoadsThroughTheShippingRoute() => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var json = JsonNode.Parse(snapshot.Json)!.AsObject();
        json["originalFilePath"] = new Uri(context.OriginalPath!).AbsoluteUri;
        // Hydrate the optional identity first to cover JSON property-order independence.
        var reordered = new JsonObject
        {
            ["originalFileAccessIdentity"] = json["originalFileAccessIdentity"]!.DeepClone()
        };
        foreach (var property in json)
            if (property.Key != "originalFileAccessIdentity")
                reordered[property.Key] = property.Value?.DeepClone();
        File.WriteAllText(snapshot.Candidate.SidecarPath, reordered.ToJsonString());
        var candidate = SingleCandidate(context);
        candidate.Sidecar.OriginalFileAccessIdentity.Should().Be(context.ExpectedIdentity);
        var recovered = await LoadShippingCandidate(context, candidate);
        recovered.CurrentFileAccessIdentity.Should().Be(context.ExpectedIdentity);
    }, withBookmark: true);

    [Fact]
    public Task UntitledMetadata_WithAnUnrelatedGrant_DoesNotAdoptIt() => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var unrelated = new WorkbookFileAccessIdentity(Path.Combine(Path.GetDirectoryName(snapshot.Candidate.SnapshotPath)!, "unrelated.fxl"),
            SyntheticKind, SyntheticPayload);
        var candidate = RewriteIdentity(context, snapshot, JsonSerializer.SerializeToNode(unrelated));
        candidate.Sidecar.OriginalFileAccessIdentity.Should().BeNull();
        var recovered = await LoadShippingCandidate(context, candidate);
        recovered.CurrentFilePath.Should().BeNull();
        recovered.CurrentFileAccessIdentity.Should().BeNull();
    }, untitled: true);

    [Fact]
    public Task LegacyTwoArgumentShippingMethod_IsUnambiguousAndRemainsPathOnly() => Run(async context =>
    {
        var snapshot = Snapshot(context);
        var method = typeof(ShippingMainWindow).GetMethod("LoadRecoverySnapshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The legacy recovery method was not found.");
        var loaded = (Task<bool>)method.Invoke(context.Window, [snapshot.Candidate.SnapshotPath, context.OriginalPath])!;
        (await loaded).Should().BeTrue();
        var recovered = ReadSession(context.Window);
        recovered.CurrentFilePath.Should().Be(context.OriginalPath);
        recovered.CurrentFileAccessIdentity!.HasBookmark.Should().BeFalse();
        recovered.IsDirty.Should().BeTrue();
    }, withBookmark: true);

    private static AutosaveRecoveryCandidate RewriteIdentity(Context context,
        (AutosaveRecoveryCandidate Candidate, string Json) snapshot, JsonNode? identity)
    {
        var json = JsonNode.Parse(snapshot.Json)!.AsObject();
        json["originalFileAccessIdentity"] = identity;
        File.WriteAllText(snapshot.Candidate.SidecarPath, json.ToJsonString());
        return SingleCandidate(context);
    }

    private static AutosaveRecoveryCandidate SingleCandidate(Context context)
    {
        var candidates = context.Store.EnumerateCandidates();
        candidates.Should().ContainSingle("a bad optional grant must not discard the workbook snapshot");
        return candidates[0];
    }

    private static async Task<WorkbookSession> LoadShippingCandidate(Context context, AutosaveRecoveryCandidate candidate)
    {
        AssertRecoveredContent(context, candidate);
        var sheetName = context.WorkbookSession.ActiveSheet.Name;
        var expectedName = context.OriginalPath is null ? context.WorkbookSession.DisplayName : Path.GetFileName(context.OriginalPath);
        var method = typeof(ShippingMainWindow).GetMethod("LoadRecoveryCandidateAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping recovery-candidate method was not found.");
        var loaded = (Task<bool>)method.Invoke(context.Window, [candidate])!;
        (await loaded).Should().BeTrue();
        var recovered = ReadSession(context.Window);
        recovered.CurrentFilePath.Should().Be(context.OriginalPath);
        recovered.DisplayName.Should().Be(expectedName);
        recovered.IsDirty.Should().BeTrue();
        var sheet = recovered.Workbook.Sheets.Single(item => item.Name == sheetName);
        sheet.GetValue(new CellAddress(sheet.Id, 1, 1)).Should().Be(new TextValue(RecoveredText));
        return recovered;
    }

    private static WorkbookSession ReadSession(ShippingMainWindow window) =>
        (WorkbookSession)(typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window)
            ?? throw new InvalidOperationException("The shipping workbook session was not found."));

    private static (AutosaveRecoveryCandidate Candidate, string Json) Snapshot(Context context)
    {
        var source = Assert.IsAssignableFrom<IAutosaveWorkbookSource>(context.Window);
        source.IsWorkbookDirty.Should().BeTrue();
        using (var service = new AutosaveService(context.Store))
        {
            service.Attach(source, "synthetic-recovery");
            service.OnTimerTick();
        }
        var candidates = context.Store.EnumerateCandidates();
        candidates.Should().ContainSingle();
        var candidate = candidates[0];
        File.Exists(candidate.SnapshotPath).Should().BeTrue();
        File.Exists(candidate.SidecarPath).Should().BeTrue();
        return (candidate, File.ReadAllText(candidate.SidecarPath));
    }

    private static StartupWorkbookLoadResult AssertRecoveredContent(Context context, AutosaveRecoveryCandidate candidate)
    {
        var recovered = RecoverySnapshotLoader.LoadCandidate(candidate);
        recovered.IsFallback.Should().BeFalse();
        recovered.SourcePath.Should().Be(context.OriginalPath);
        var expectedName = context.OriginalPath is null ? context.WorkbookSession.DisplayName : Path.GetFileName(context.OriginalPath);
        recovered.DisplayName.Should().Be(expectedName);
        recovered.Workbook.Name.Should().Be(expectedName);
        var sheet = recovered.Workbook.Sheets.Single(item => item.Name == context.WorkbookSession.ActiveSheet.Name);
        sheet.GetValue(new CellAddress(sheet.Id, 1, 1)).Should().Be(new TextValue(RecoveredText));
        return recovered;
    }

    private static IReadOnlyList<string> JsonStringValues(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Strings(document.RootElement).ToArray();
        static IEnumerable<string> Strings(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.String)
                yield return element.GetString()!;
            else if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                    foreach (var value in Strings(property.Value))
                        yield return value;
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                    foreach (var value in Strings(item))
                        yield return value;
            }
        }
    }

    private static Task Run(Func<Context, Task> test, bool withBookmark = false, bool untitled = false) => Session.Dispatch(async () =>
    {
        using var directory = new TestTemporaryDirectory("recovery-bookmark-");
        var originalProduct = AppProduct.Current;
        var originalOptions = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var originalColors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        try
        {
            // Headless fixture scope only, matching existing shipping-window tests. This is not a
            // supported production profile redirect and no actual Program/App startup is replaced.
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            window = new ShippingMainWindow([]);
            var session = (WorkbookSession)(typeof(ShippingMainWindow).GetField("_session",
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window)
                ?? throw new InvalidOperationException("The shipping workbook session was not found."));
            var originalPath = untitled ? null : Path.Combine(directory.Path, "original.fxl");
            WorkbookFileAccessIdentity? identity = null;
            byte[]? originalBytes = null;
            if (originalPath is not null)
            {
                using (var file = File.Create(originalPath))
                    new NativeJsonAdapter().Save(session.Workbook, file);
                originalBytes = File.ReadAllBytes(originalPath);
                identity = withBookmark
                    ? new WorkbookFileAccessIdentity(originalPath, SyntheticKind, SyntheticPayload)
                    : WorkbookFileAccessIdentity.FromLocalPath(originalPath);
                session.MarkSaved(originalPath, identity);
            }
            session.ActiveSheet.SetCell(new CellAddress(session.ActiveSheet.Id, 1, 1), new TextValue(RecoveredText));
            session.MarkDirtyForRecovery();
            var store = new AutosaveSnapshotStore(Path.Combine(directory.Path, "recovery"));
            await test(new Context(window, session, store, originalPath, identity));
            if (originalPath is not null)
                File.ReadAllBytes(originalPath).Should().Equal(originalBytes!);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
            }
            finally
            {
                AppProduct.Current = originalProduct;
                try { Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, originalOptions); }
                finally { Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, originalColors); }
            }
        }
        return true;
    }, CancellationToken.None);

    private sealed record Context(ShippingMainWindow Window, WorkbookSession WorkbookSession,
        AutosaveSnapshotStore Store, string? OriginalPath, WorkbookFileAccessIdentity? ExpectedIdentity);
}

file static class ShippingRecoveryBookmarkLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window)
    {
        var field = typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The shipping close guard was not found.");
        field.SetValue(window, true);
    }
}
