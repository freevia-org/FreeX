namespace FreeW.Core.Model.Tests;

public sealed class LinkedTextBoxCommandTests
{
    [Fact]
    public void Link_RejectsTextlessObjectsAndAnnotationsInTargetWithoutLosingThem()
    {
        var doc = new TextDocument();
        var owner = Shape.TextBoxWith("story", 100, 40);
        var target = Shape.TextBoxWith("", 100, 40);
        owner.Placement = target.Placement = new() { Wrapping = ImageWrapping.Square };
        var paragraph = new Paragraph { Runs = { Run.FromShape(owner), Run.FromShape(target) } };
        doc.Blocks.Add(paragraph);
        var embedded = Run.FromShape(new Shape(ShapeKind.Rectangle, 10, 10));
        target.TextParagraphs[0].Runs.Add(embedded);
        var context = new Context(doc);
        var command = new LinkTextBoxesCommand(0, 0, 0, 1);
        command.HasEffect(context).Should().BeFalse();
        command.Apply(context);
        target.TextParagraphs[0].Runs.Should().Contain(embedded);
        target.LinkedTextBox.Should().BeNull();

        target.TextParagraphs[0].Runs.Remove(embedded);
        target.TextParagraphs[0].BookmarkNames.Add("anchor");
        command.HasEffect(context).Should().BeFalse();
        target.TextParagraphs[0].BookmarkNames.Should().ContainSingle().Which.Should().Be("anchor");
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }

    [Fact]
    public void Link_AndResolve_PreserveRotatedAndFlippedFrames()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var owner = Shape.TextBoxWith("Rotated story", 100, 40);
        var target = Shape.TextBoxWith("", 80, 60);
        owner.RotationAngle = 35;
        owner.FlipH = true;
        target.RotationAngle = -90;
        target.FlipV = true;
        foreach (var shape in new[] { owner, target })
        {
            shape.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(shape));
        }
        doc.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new LinkTextBoxesCommand(0, 0, 0, 1));
        LinkedTextBoxStory.Resolve(doc, target)!.Select(f => f.Shape).Should().Equal(owner, target);
        bus.Undo().Should().BeTrue();
        target.LinkedTextBox.Should().BeNull();
        bus.Redo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, owner)!.Count.Should().Be(2);
        target.RotationAngle = double.NaN;
        LinkedTextBoxStory.Resolve(doc, owner).Should().BeNull();
    }

    [Fact]
    public void Link_RequiresUnreferencedTargetIdentity_AndRestoresItOnUndo()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var owner = Shape.TextBoxWith("Story", 100, 40);
        var target = Shape.TextBoxWith("", 100, 40);
        target.TextBoxStoryId = 7;
        var continuation = new Shape(ShapeKind.TextBox, 100, 40) { LinkedTextBox = new(7, 1) };
        foreach (var shape in new[] { owner, target, continuation })
        {
            shape.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(shape));
        }
        doc.Blocks.Add(paragraph);
        var context = new Context(doc);
        new LinkTextBoxesCommand(0, 0, 0, 1).HasEffect(context).Should().BeFalse();
        continuation.LinkedTextBox = null;
        var bus = new DocumentCommandBus(context);
        bus.Execute(new LinkTextBoxesCommand(0, 0, 0, 1));
        target.TextBoxStoryId.Should().BeNull();
        LinkedTextBoxStory.Resolve(doc, target)!.Select(f => f.Shape).Should().Equal(owner, target);
        bus.Undo().Should().BeTrue();
        target.TextBoxStoryId.Should().Be(7);
        target.TextParagraphs.Should().ContainSingle();
        bus.Redo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, target)!.Count.Should().Be(2);
    }

    [Fact]
    public void BreakLink_SplitsAndRenumbersSuffixWithoutDuplicatingStory_AndUndoRestores()
    {
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        var frames = Enumerable.Range(0, 4).Select(_ => Shape.TextBoxWith("", 100, 40)).ToArray();
        frames[0] = Shape.TextBoxWith("A complete story", 100, 40);
        foreach (var frame in frames)
        {
            frame.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(frame));
        }
        doc.Blocks.Add(paragraph);
        var context = new Context(doc);
        var bus = new DocumentCommandBus(context);
        for (var i = 1; i < frames.Length; i++)
            bus.Execute(new LinkTextBoxesCommand(0, i - 1, 0, i));
        BreakTextBoxLinkCommand.CanBreakAfter(doc, frames[1]).Should().BeTrue();
        new BreakTextBoxLinkCommand(0, 3).HasEffect(context).Should().BeFalse();
        bus.Execute(new BreakTextBoxLinkCommand(0, 1));
        LinkedTextBoxStory.Resolve(doc, frames[0])!.Select(f => f.Shape).Should().Equal(frames[0], frames[1]);
        LinkedTextBoxStory.Resolve(doc, frames[2])!.Select(f => f.Shape).Should().Equal(frames[2], frames[3]);
        frames[0].TextParagraphs.Single().PlainText.Should().Be("A complete story");
        frames[2].TextParagraphs.Single().PlainText.Should().BeEmpty();
        frames[3].LinkedTextBox!.Sequence.Should().Be(1);
        bus.Undo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, frames[3])!.Select(f => f.Shape).Should().Equal(frames);
        bus.Redo().Should().BeTrue();
        bus.Execute(new BreakTextBoxLinkCommand(0, 0));
        frames[1].LinkedTextBox.Should().BeNull();
        frames[1].TextParagraphs.Single().PlainText.Should().BeEmpty();
        bus.Undo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, frames[1])!.Count.Should().Be(2);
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
