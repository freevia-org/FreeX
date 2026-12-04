using FreeW.App.Host.Editing;
using ModelParagraph = FreeW.Core.Model.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class ParagraphOutlineMetadataRoundTripTests
{
    [StaTheory]
    [InlineData(null)] [InlineData(0)] [InlineData(3)] [InlineData(9)]
    public void NativeRenderCommitPreservesRawOutlineRatherThanTheResolvedStyleValue(int? outline)
    {
        var d = new TextDocument(); d.Styles.Add("Custom", new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1 });
        var p = new ModelParagraph("source") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = outline } };
        d.Blocks.Add(p); var view = new DocumentView(); view.LoadModel(d); view.CommitToModel();
        var actual = view.Model.Blocks.OfType<ModelParagraph>().Single();
        actual.StyleId.Should().Be("Custom"); actual.PlainText.Should().Be("source"); actual.Formatting.OutlineLevel.Should().Be(outline);
        p.Formatting.OutlineLevel.Should().Be(outline);
    }
}
