using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests;

public sealed class HiddenStyleChoiceTests
{
    private const string OrdinaryId = "AltChunk1_ParagraphContext1";

    [Theory]
    [InlineData(StyleDialogSortOrder.Alphabetical)]
    [InlineData(StyleDialogSortOrder.ByType)]
    [InlineData(StyleDialogSortOrder.ByUse)]
    public void ManageStylesNeverOffersNativeHiddenStylesOrUsesNameHeuristics(StyleDialogSortOrder sort)
    {
        var document = Document();

        var rows = StyleDialogPlanner.BuildRows(document, sort);

        rows.Select(row => row.Id).Should().NotContain(["hidden", "hiddenNext"]);
        rows.Select(row => row.Id).Should().Contain(["visible", OrdinaryId]);
        rows.Select(row => row.Display).Should().NotContain(document.Styles["hidden"].Name);
        var session = StyleDialogPlanner.CreateManageStylesSession(document, "hidden");
        session.State.SelectedRow.Should().NotBeNull();
        session.State.SelectedRow!.Id.Should().NotBe("hidden");
        document.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
    }

    [Fact]
    public void GalleryAndFindHideNativeHiddenStylesIncludingTheNormalFallback()
    {
        var document = Document();
        var signature = StyleGalleryPlanner.Signature(document);
        var hidden = document.Styles["hidden"];

        StyleGalleryPlanner.CustomEntries(document).Select(entry => entry.Id).Should().NotContain("hidden");
        StyleGalleryPlanner.CustomEntries(document).Select(entry => entry.Id).Should().Contain(OrdinaryId);
        StyleGalleryPlanner.BuildContextMenu(document, "hidden").Should().BeEmpty();
        document.Styles["Normal"] = new DocumentStyle(document.Styles["Normal"]) { HiddenFromUi = true };
        FindReplaceDialogPlanner.BuildFormatStyleChoices(document).Select(choice => choice.Id)
            .Should().NotContain(["hidden", "hiddenNext", "Normal"]);
        StyleDialogPlanner.BuildStyleNamesById(document).Keys.Should().NotContain(["hidden", "hiddenNext", "Normal"]);

        document.Styles["hidden"] = new DocumentStyle(hidden) { HiddenFromUi = false };
        StyleGalleryPlanner.Signature(document).Should().NotBe(signature);
        StyleGalleryPlanner.CustomEntries(document).Select(entry => entry.Id).Should().Contain("hidden");
        hidden.HiddenFromUi.Should().BeTrue();
    }

    [Fact]
    public void NewSessionsDoNotOfferHiddenParentsOrFollowingStylesEvenWhenSeededWithOne()
    {
        var document = Document();
        var advanced = StyleDefinitionDialogPlanner.CreateNewSession(document, "hidden");
        var legacy = StyleDialogPlanner.CreateNewSession(document, "hidden").InitialState;

        advanced.BasedOnOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        advanced.NextStyleOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        advanced.BasedOnIndex.Should().Be(0);
        legacy.BasedOnOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        legacy.NextStyleOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        legacy.BasedOnIndex.Should().Be(0);
        advanced.BasedOnOptions.Select(choice => choice.Value).Should().Contain(OrdinaryId);
        legacy.BasedOnOptions.Select(choice => choice.Value).Should().Contain(OrdinaryId);
    }

    [Fact]
    public void AdvancedModifyKeepsHiddenRelationshipsWithoutNamesAndPublishesOneUndoableEdit()
    {
        var document = Document();
        var paragraph = document.Paragraphs.Single();
        var inherited = ParagraphStyleCascade.Resolve(document, paragraph);
        var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        var original = document.Styles["visible"];
        var dialog = StyleDefinitionDialogPlanner.CreateModifySession(document, original);

        dialog.BasedOnOptions[dialog.BasedOnIndex].Key.Should().Be(StyleDefinitionDialogText.KeepExistingBasedOn);
        dialog.NextStyleOptions[dialog.NextStyleIndex].Key.Should().Be(StyleDefinitionDialogText.KeepExistingNext);
        dialog.Description.Should().NotContain(document.Styles["hidden"].Name).And.NotContain(document.Styles["hiddenNext"].Name);
        var untouched = dialog.PlanAcceptance().Definition!;
        untouched.BasedOnId.Should().Be("hidden"); untouched.NextStyleId.Should().Be("hiddenNext");
        owner.Styles.ModifyStyle(original.Id, untouched);
        owner.Commands.Undo().Should().BeFalse("merely accepting the same links must not create history");

        dialog.SetBold(true);
        owner.Styles.ModifyStyle(original.Id, dialog.PlanAcceptance().Definition!);
        document.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
        document.Styles["visible"].NextStyleId.Should().Be("hiddenNext");
        RunStyleCascade.Resolve(document, paragraph, paragraph.Runs.Single()).Bold.Should().BeTrue();
        ParagraphStyleCascade.Resolve(document, paragraph).Should().Be(inherited);
        owner.Commands.Undo().Should().BeTrue();
        document.Styles["visible"].Run.Bold.Should().BeFalse();
        document.Styles["visible"].BasedOnStyleId.Should().Be("hidden");
        owner.Commands.Redo().Should().BeTrue();
        document.Styles["visible"].Run.Bold.Should().BeTrue();
        document.Styles["visible"].NextStyleId.Should().Be("hiddenNext");
        document.Styles["hidden"].HiddenFromUi.Should().BeTrue();
        document.Styles["hiddenNext"].HiddenFromUi.Should().BeTrue();
        original.Run.Bold.Should().BeFalse();
    }

    [Fact]
    public void LegacyModifyRetainsHiddenLinksWithNeutralChoicesAndSourceFormatting()
    {
        var document = Document();
        var original = document.Styles["visible"];
        var session = StyleDialogPlanner.CreateModifySession(document, original);
        var state = session.InitialState;

        state.BasedOnOptions[state.BasedOnIndex].Key.Should().Be(StyleDefinitionDialogText.KeepExistingBasedOn);
        state.NextStyleOptions[state.NextStyleIndex].Key.Should().Be(StyleDefinitionDialogText.KeepExistingNext);
        state.BasedOnOptions.Select(choice => choice.Key).Should().NotContain(document.Styles["hidden"].Name);
        state.NextStyleOptions.Select(choice => choice.Key).Should().NotContain(document.Styles["hiddenNext"].Name);
        var result = session.PlanAcceptance(Controls(state)).Result!;
        result.BasedOnId.Should().Be("hidden"); result.NextStyleId.Should().Be("hiddenNext");
        result.Run.Should().Be(original.Run); result.Paragraph.Should().Be(original.Paragraph);
        original.BasedOnStyleId.Should().Be("hidden"); original.NextStyleId.Should().Be("hiddenNext");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothModifySessionsAllowExplicitReplacementOrRemovalOfTheRetainedLinks(bool clear)
    {
        var document = Document();
        var original = document.Styles["visible"];
        var advanced = StyleDefinitionDialogPlanner.CreateModifySession(document, original);
        var legacy = StyleDialogPlanner.CreateModifySession(document, original);
        var state = legacy.InitialState;
        int Choice(IReadOnlyList<StyleDialogStyleChoice> choices) => clear ? 0 : choices.ToList().FindIndex(choice => choice.Value == OrdinaryId);

        advanced.SelectBasedOn(Choice(advanced.BasedOnOptions));
        advanced.SelectNextStyle(Choice(advanced.NextStyleOptions));
        var definition = advanced.PlanAcceptance().Definition!;
        var result = legacy.PlanAcceptance(Controls(state) with
        { BasedOnIndex = Choice(state.BasedOnOptions), NextStyleIndex = Choice(state.NextStyleOptions) }).Result!;

        definition.BasedOnId.Should().Be(clear ? null : OrdinaryId);
        definition.NextStyleId.Should().Be(clear ? null : OrdinaryId);
        result.BasedOnId.Should().Be(definition.BasedOnId); result.NextStyleId.Should().Be(definition.NextStyleId);
        original.BasedOnStyleId.Should().Be("hidden"); original.NextStyleId.Should().Be("hiddenNext");
    }

    [Fact]
    public void AHiddenRelationshipRetainedForOneStyleIsNotAnOptionWhenModifyingAnother()
    {
        var document = Document();
        var other = document.Styles[OrdinaryId];
        var advanced = StyleDefinitionDialogPlanner.CreateModifySession(document, other);
        var legacy = StyleDialogPlanner.CreateModifySession(document, other).InitialState;

        advanced.BasedOnOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        advanced.NextStyleOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        legacy.BasedOnOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
        legacy.NextStyleOptions.Select(choice => choice.Value).Should().NotContain(["hidden", "hiddenNext"]);
    }

    private static StyleDialogControlState Controls(StyleDialogInitialState state) => new(
        state.Name, state.BasedOnIndex, state.NextStyleIndex, state.Bold, state.Italic, state.Underline,
        state.FontSizeIndex, state.ColorIndex, state.AlignmentIndex);

    private static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty(); BuiltInStyles.EnsureSeeded(document, "Normal");
        document.Styles["hidden"] = new DocumentStyle
        {
            Id = "hidden", Name = "Secret paragraph ancestry", HiddenFromUi = true, QuickFormat = true,
            Paragraph = new ParagraphFormatting { IndentLeftPt = 18, IndentLeftIsSet = true },
        };
        document.Styles["hiddenNext"] = new DocumentStyle
        { Id = "hiddenNext", Name = "Secret following style", HiddenFromUi = true };
        document.Styles["visible"] = new DocumentStyle
        { Id = "visible", Name = "Visible leaf", BasedOnStyleId = "hidden", NextStyleId = "hiddenNext" };
        document.Styles[OrdinaryId] = new DocumentStyle
        { Id = OrdinaryId, Name = "Imported paragraph context" };
        document.Blocks.Clear(); document.Blocks.Add(new Paragraph("visible content") { StyleId = "visible" });
        return document;
    }
}
