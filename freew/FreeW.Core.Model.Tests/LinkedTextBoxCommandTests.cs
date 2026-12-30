namespace FreeW.Core.Model.Tests;

public sealed class LinkedTextBoxCommandTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }

    [Fact]
    public void ExplicitZeroId_ResolvesAndAppendsAlongsideUnnumberedTextBoxes()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var owner = Shape.TextBoxWith("story", 100, 40);
        owner.TextBoxStoryId = 0;
        var next = new Shape(ShapeKind.TextBox, 100, 40) { LinkedTextBox = new(0, 1) };
        var target = Shape.TextBoxWith("", 100, 40);
        var unrelated = Shape.TextBoxWith("other", 100, 40);
        foreach (var shape in new[] { owner, next, target, unrelated })
        {
            shape.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(shape));
        }
        doc.Blocks.Add(paragraph);
        LinkedTextBoxStory.Resolve(doc, unrelated).Should().BeNull();
        LinkedTextBoxStory.Resolve(doc, next)!.Select(f => f.Shape).Should().Equal(owner, next);
        var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new LinkTextBoxesCommand(0, 1, 0, 2));
        LinkedTextBoxStory.Resolve(doc, target)!.Select(f => f.Shape).Should().Equal(owner, next, target);
        bus.Undo().Should().BeTrue();
        target.TextParagraphs.Should().ContainSingle();
        bus.Execute(new LinkTextBoxesCommand(0, 3, 0, 2));
        unrelated.TextBoxStoryId.Should().NotBe(0);
        LinkedTextBoxStory.Resolve(doc, target)!.Select(f => f.Shape).Should().Equal(unrelated, target);
        LinkedTextBoxStory.Resolve(doc, next)!.Select(f => f.Shape).Should().Equal(owner, next);
    }

    [Fact]
    public void Link_AppendUndoRedoAndRejectOccupiedTargets()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var owner = Shape.TextBoxWith("story", 100, 40);
        var next = Shape.TextBoxWith("", 100, 40);
        var tail = new Shape(ShapeKind.TextBox, 100, 40);
        var occupied = Shape.TextBoxWith("other", 100, 40);
        foreach (var shape in new[] { owner, next, tail, occupied })
        {
            shape.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(shape));
        }
        doc.Blocks.Add(paragraph);
        var context = new Context(doc);
        var bus = new DocumentCommandBus(context);
        new LinkTextBoxesCommand(0, 0, 0, 3).HasEffect(context).Should().BeFalse();
        bus.Execute(new LinkTextBoxesCommand(0, 0, 0, 1));
        LinkedTextBoxStory.Resolve(doc, next)!.Select(f => f.Shape).Should().Equal(owner, next);
        bus.Execute(new LinkTextBoxesCommand(0, 1, 0, 2));
        LinkedTextBoxStory.Resolve(doc, tail)!.Select(f => f.Shape).Should().Equal(owner, next, tail);
        bus.Undo().Should().BeTrue();
        tail.LinkedTextBox.Should().BeNull();
        bus.Undo().Should().BeTrue();
        next.TextParagraphs.Should().ContainSingle();
        owner.TextBoxStoryId.Should().BeNull();
        bus.Redo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, next)!.Count.Should().Be(2);
    }
}
