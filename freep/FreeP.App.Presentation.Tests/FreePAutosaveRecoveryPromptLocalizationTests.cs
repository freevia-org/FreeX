using FreeP.App.Localization;
using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

/// <summary>
/// FreeP's host seam for the recovery prompt text. The catalog/culture/saved-time logic is identical for
/// FreeW and FreeP and is asserted once for both in
/// <c>Free.Shared.AppServices.Tests.SisterAutosaveRecoveryPromptLocalizationTests</c>; only the wording
/// that FreeP's own neutral catalog owns is pinned here.
/// </summary>
public sealed class FreePAutosaveRecoveryPromptLocalizationTests
{
    [Fact]
    public void NeutralCatalog_OwnsTheFreePDirtyGateWording()
    {
        const string expected = "recovering an unsaved presentation";

        FreePAutosaveProfile.Recovery.ResolveText().DirtyGateAction.Should().Be(expected);
        Loc.GetNeutral("Autosave_Recovery_DirtyGate_Action").Should().Be(expected);
    }
}
