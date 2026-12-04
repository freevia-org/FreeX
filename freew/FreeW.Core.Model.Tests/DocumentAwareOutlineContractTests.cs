namespace FreeW.Core.Model.Tests;

public sealed class DocumentAwareOutlineContractTests
{
    [Theory]
    [InlineData("Title")]
    [InlineData("Heading10")]
    public void BareNamesWithoutAuthoredOutlineStayBodyInEveryDocumentAwareProjection(string styleId)
    {
        var d = new TextDocument(); var p = new Paragraph("source") { StyleId = styleId }; d.Blocks.Add(p);
        d.Styles.Should().BeEmpty(); p.Formatting.OutlineLevel.Should().BeNull();
        d.DefaultParagraph.OutlineLevel.Should().BeNull(); var raw = p.Formatting;

        DocumentOutline.Of(d).Should().BeEmpty();
        DocumentOutline.OfIncludingTableCells(d).Should().BeEmpty();
        var rows = OutlineViewModel.Build(d); rows.Should().ContainSingle();
        rows[0].Should().Be(new OutlineRow(0, 0, "source", false));
        OutlineViewModel.Build(d, showLevel: 1).Should().BeEmpty();
        CrossReferences.Targets(d, CrossRefType.Heading).Should().BeEmpty();

        p.StyleId.Should().Be(styleId); p.PlainText.Should().Be("source");
        p.Formatting.Should().BeSameAs(raw); d.Styles.Should().BeEmpty();
    }
}
