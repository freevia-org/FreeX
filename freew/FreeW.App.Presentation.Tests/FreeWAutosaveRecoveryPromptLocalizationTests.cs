using FreeW.App.Localization;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

/// <summary>
/// FreeW's host seam for the recovery prompt text. The catalog/culture/saved-time logic is identical for
/// FreeW and FreeP and is asserted once for both in
/// <c>Free.Shared.AppServices.Tests.SisterAutosaveRecoveryPromptLocalizationTests</c>; only the wording
/// that FreeW's own neutral catalog owns is pinned here.
/// </summary>
public sealed class FreeWAutosaveRecoveryPromptLocalizationTests
{
    [Fact]
    public void NeutralCatalog_OwnsTheFreeWDirtyGateWording()
    {
        const string expected = "recovering an unsaved document";

        FreeWAutosaveProfile.Recovery.ResolveText().DirtyGateAction.Should().Be(expected);
        Loc.GetNeutral("Autosave_Recovery_DirtyGate_Action").Should().Be(expected);
    }
}
