using System.Windows.Documents;
using FreeW.App.Host.Editing;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using WpfParagraph = System.Windows.Documents.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class ParagraphFlowMetadataRoundTripTests
{
    [StaTheory]
    [InlineData("omitted")]
    [InlineData("false")]
    [InlineData("legacy-true")]
    public void RenderCommitRetainsDirectFlowPresenceInsteadOfAuthoringResolvedStyleValues(string mode)
    {
        var document = new TextDocument();
        document.Styles.Add("FlowBase", new DocumentStyle { Id = "FlowBase", Name = "Flow base", Paragraph = ParagraphFormatting.Default with
            { PageBreakBefore = true, KeepWithNext = true, KeepLinesTogether = true } });
        document.Styles.Add("FlowDerived", new DocumentStyle { Id = "FlowDerived", Name = "Flow derived", BasedOnStyleId = "FlowBase" });
        var value = mode == "legacy-true"; var presence = mode == "false";
        var source = new ModelParagraph("source") { StyleId = "FlowDerived", Formatting = ParagraphFormatting.Default with
            { PageBreakBefore = value, PageBreakBeforeIsSet = presence, KeepWithNext = value, KeepWithNextIsSet = presence,
                KeepLinesTogether = value, KeepLinesTogetherIsSet = presence, SpaceBeforePt = 3, SpaceBeforeIsSet = true } };
        document.Blocks.Add(source);
        var view = new DocumentView(); view.LoadModel(document);
        view.Document.Blocks.OfType<WpfParagraph>().Single().KeepWithNext.Should().Be(mode != "false");
        view.CommitToModel(); var actual = view.Model.Blocks.OfType<ModelParagraph>().Single();
        actual.StyleId.Should().Be("FlowDerived"); actual.PlainText.Should().Be("source");
        actual.Formatting.PageBreakBefore.Should().Be(value); actual.Formatting.PageBreakBeforeIsSet.Should().Be(presence);
        actual.Formatting.KeepWithNext.Should().Be(value); actual.Formatting.KeepWithNextIsSet.Should().Be(presence);
        actual.Formatting.KeepLinesTogether.Should().Be(value); actual.Formatting.KeepLinesTogetherIsSet.Should().Be(presence);
    }

    [StaFact]
    public void AnUntaggedNativeParagraphCanCarryExplicitFalseValues()
    {
        var view = new DocumentView();
        var paragraph = new WpfParagraph(new System.Windows.Documents.Run("native source"))
            { BreakPageBefore = false, KeepWithNext = false, KeepTogether = false };
        view.Document = new FlowDocument(paragraph); view.CommitToModel();
        var actual = view.Model.Blocks.OfType<ModelParagraph>().Single().Formatting;
        actual.PageBreakBefore.Should().BeFalse(); actual.PageBreakBeforeIsSet.Should().BeTrue();
        actual.KeepWithNext.Should().BeFalse(); actual.KeepWithNextIsSet.Should().BeTrue();
        actual.KeepLinesTogether.Should().BeFalse(); actual.KeepLinesTogetherIsSet.Should().BeTrue();
    }
}
