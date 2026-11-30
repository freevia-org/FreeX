namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterDrawingOwnerTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OrderedDrawingPayloadCannotAlsoBelongToAnotherStoryOrBody(bool grouped, bool anotherStory)
    {
        var shape = Shape.TextBoxWith("source", 80, 40); var group = Group(shape);
        Run HostRun() => grouped ? Run.FromDrawingGroup(group) : Run.FromShape(shape);
        var story = HeaderFooter.FromOrderedBlocks([new Paragraph { Runs = { HostRun() } }]);
        var document = new TextDocument { Header = story };
        var second = new Paragraph { Runs = { HostRun() } };
        if (anotherStory) document.Footer = HeaderFooter.FromOrderedBlocks([second]); else document.Blocks.Add(second);
        story.EnsureValidStructure(); group.IsValid.Should().BeTrue();
        Action validate = () => HeaderFooter.ValidateOrderedDocumentOwnership(document);
        validate.Should().Throw<HeaderFooterIntegrityException>();
    }
    [Fact]
    public void SharedStorySlotsKeepTheirSingleDrawingOwner()
    {
        var group = Group(Shape.TextBoxWith("source", 80, 40));
        var story = HeaderFooter.FromOrderedBlocks([new Paragraph { Runs = { Run.FromDrawingGroup(group) } }]);
        var document = new TextDocument { Header = story, Footer = story };
        Action validate = () => HeaderFooter.ValidateOrderedDocumentOwnership(document);
        validate.Should().NotThrow();
    }
    private static DrawingGroup Group(Shape shape)
    {
        var group = new DrawingGroup(); group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20)); group.ChildOffsets.Add((90, 0)); return group;
    }
}
