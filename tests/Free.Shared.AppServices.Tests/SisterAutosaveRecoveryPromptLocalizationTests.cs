using System.Globalization;
using FreeP.App.Compositor;
using FreeW.App.Presentation.Shell;
using FreePLoc = FreeP.App.Localization.Loc;
using FreeWLoc = FreeW.App.Localization.Loc;

namespace Free.Shared.AppServices.Tests;

/// <summary>
/// The recovery prompt body of each sister app resolves through that app's own neutral catalog (one key
/// per prompt mode and plurality), follows the UI culture, and shows when the snapshot was saved like
/// FreeX's prompt. The logic is identical for FreeW and FreeP, so it is asserted once here against both
/// hosts; the per-host test classes only pin the host-specific catalog wording.
/// </summary>
public sealed class SisterAutosaveRecoveryPromptLocalizationTests
{
    private const string SavedUtc = "2026-03-04T15:06:00Z";

    public static TheoryData<string> Hosts => new() { "FreeW", "FreeP" };

    public static TheoryData<string, string> HostsAndCultures
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var host in new[] { "FreeW", "FreeP" })
            {
                foreach (var culture in new[] { "en-US", "fr-FR" })
                    data.Add(host, culture);
            }

            return data;
        }
    }

    private sealed record Host(
        AutosaveRecoveryProfile Recovery,
        Func<IReadOnlySet<string>> GetNeutralResourceKeys,
        Func<string, string> GetNeutral,
        Func<string, string> Get);

    private static Host ResolveHost(string name) => name switch
    {
        "FreeW" => new Host(
            FreeWAutosaveProfile.Recovery,
            FreeWLoc.GetNeutralResourceKeys,
            FreeWLoc.GetNeutral,
            FreeWLoc.Get),
        "FreeP" => new Host(
            FreePAutosaveProfile.Recovery,
            FreePLoc.GetNeutralResourceKeys,
            FreePLoc.GetNeutral,
            FreePLoc.Get),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Unknown sister app host."),
    };

    private static AutosaveRecoveryPlan Plan() =>
        new(
            new AutosaveRecoveryCandidate(
                "snapshot.tmp",
                "snapshot.sidecar.json",
                new AutosaveSidecar { DisplayName = "Quarterly", TimestampUtc = SavedUtc }),
            "Quarterly");

    [Theory]
    [MemberData(nameof(Hosts))]
    public void NeutralCatalog_OwnsEveryPromptKeyWithTheProfileDefaultText(string hostName)
    {
        var host = ResolveHost(hostName);
        var neutralKeys = host.GetNeutralResourceKeys();
        host.Recovery.RequiredResourceKeys.Should().OnlyContain(key => neutralKeys.Contains(key));

        foreach (var mode in Enum.GetValues<AutosaveRecoveryPromptMode>())
        {
            foreach (var multiple in new[] { false, true })
            {
                host.GetNeutral(AutosaveRecoveryPromptFormatter.ResourceKey(mode, multiple))
                    .Should().Be(AutosaveRecoveryPromptFormatter.DefaultTemplate(
                        mode,
                        multiple,
                        host.Recovery.PromptText));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public void DirtyGateAction_ResolvesThroughTheCatalogLikeTheRestOfTheRecoveryText(string hostName)
    {
        var host = ResolveHost(hostName);
        var neutralKeys = host.GetNeutralResourceKeys();
        neutralKeys.Should().Contain("Autosave_Recovery_DirtyGate_Action");
        host.Recovery.RequiredResourceKeys.Should().Contain("Autosave_Recovery_DirtyGate_Action");

        var defaults = host.Recovery.ResolveText();
        host.GetNeutral("Autosave_Recovery_DirtyGate_Action").Should().Be(defaults.DirtyGateAction);

        var translated = host.Recovery.ResolveText(
            key => key == "Autosave_Recovery_DirtyGate_Action" ? "translated action" : null);
        translated.DirtyGateAction.Should().Be("translated action");
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public void SaveChangesPrompt_NeutralCatalogOwnsTheSentenceAndButtonsWithTheSharedDefaults(string hostName)
    {
        var host = ResolveHost(hostName);
        var neutralKeys = host.GetNeutralResourceKeys();
        SaveChangesPromptTextResources.RequiredResourceKeys.Should().OnlyContain(key => neutralKeys.Contains(key));

        foreach (var descriptor in SaveChangesPromptTextResources.All)
            host.GetNeutral(descriptor.ResourceKey).Should().Be(descriptor.FallbackText);
    }

    [Theory]
    [MemberData(nameof(HostsAndCultures))]
    public void Prompt_ResolvesThroughTheCatalogAndShowsTheSavedTimeInTheCulture(string hostName, string cultureName)
    {
        var host = ResolveHost(hostName);
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var savedText = DateTimeOffset.Parse(SavedUtc, CultureInfo.InvariantCulture)
            .ToLocalTime()
            .ToString("g", culture);
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            foreach (var mode in Enum.GetValues<AutosaveRecoveryPromptMode>())
            {
                foreach (var remaining in new[] { 1, 3 })
                {
                    var prompt = host.Recovery
                        .CreateOffer(Plan(), remaining, mode, host.Get, culture)
                        .Prompt;

                    prompt.Should().NotContain("[[").And.Contain("Quarterly");
                    prompt.Should().Contain("(Last autosaved: " + savedText + ")");
                    prompt.Contains("3 unsaved").Should().Be(remaining > 1);
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
