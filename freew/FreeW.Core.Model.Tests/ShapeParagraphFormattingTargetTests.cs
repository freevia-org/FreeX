namespace FreeW.Core.Model.Tests;

public sealed class ShapeParagraphFormattingTargetTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OneSourceParagraphChangesWithoutReplacingRunsOwnersOrTheMirror(bool ordered, bool grouped)
    {
        var f = ShapeTextFixture.Create(ordered, grouped);
        var original = f.Text.Formatting with { AlignmentIsSet = true, SpaceAfterPt = 9, SpaceAfterIsSet = true };
        f.Text.Formatting = original;
        var target = Target(f); var paragraphs = f.Shape.TextParagraphs.ToArray(); var runs = f.Text.Runs.ToArray();
        var runFormatting = runs[0].Formatting; var mark = f.Text.MarkFormatting; var mirror = f.Run.Text;
        var anchorFormatting = f.Anchor.Formatting; var body = (Paragraph)f.Document.Blocks[0]; var bodyFormatting = body.Formatting;
        target.IsCurrent.Should().BeTrue(); target.CanFormat.Should().BeTrue();
        target.HasSameOwner(Target(f)).Should().BeTrue();
        target.HasSameOwner(ParagraphFormattingTarget.ForShape(f.Capture(), 0, paragraphs[0])).Should().BeFalse();
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));

        bus.Execute(Align(target, TextAlignment.Center));
        var accepted = f.Text.Formatting;
        accepted.Alignment.Should().Be(TextAlignment.Center); accepted.AlignmentIsSet.Should().BeTrue();
        accepted.SpaceAfterPt.Should().Be(9); f.Text.ParagraphFormatRevision.Should().BeNull();
        target.IsCurrent.Should().BeTrue(); target.HasSameOwner(Target(f)).Should().BeTrue();
        bus.Undo().Should().BeTrue(); f.Text.Formatting.Should().BeSameAs(original);
        bus.Execute(Align(Target(f), TextAlignment.Left));
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue("an equal alignment preserves redo");
        bus.Redo().Should().BeTrue(); f.Text.Formatting.Should().BeSameAs(accepted);

        f.Shape.TextParagraphs.Should().Equal(paragraphs);
        f.Shape.TextParagraphs.Zip(paragraphs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        f.Text.Runs.Should().Equal(runs); f.Text.Runs[0].Should().BeSameAs(runs[0]);
        f.Text.Runs[0].Formatting.Should().BeSameAs(runFormatting); f.Text.MarkFormatting.Should().BeSameAs(mark);
        f.Text.StyleId.Should().Be("SourceStyle"); f.Text.PlainText.Should().Be("cat");
        f.Run.Text.Should().Be(mirror); f.Anchor.Formatting.Should().BeSameAs(anchorFormatting);
        body.Formatting.Should().BeSameAs(bodyFormatting); body.PlainText.Should().Be("BODY");
    }

    [Fact]
    public void TheShapeFactoryDoesNotOpenBodyShapeFormatting()
    {
        var document = new TextDocument(); var shape = Shape.TextBoxWith("body shape", 120, 80);
        var anchor = new Paragraph(); anchor.Runs.Add(Run.FromShape(shape)); document.Blocks.Add(anchor);
        var source = ShapeTextSourceTarget.ForBody(document, 0, anchor, 0);
        Action capture = () => ParagraphFormattingTarget.ForShape(source, 0, shape.TextParagraphs[0]);
        capture.Should().Throw<InvalidOperationException>();
        shape.PlainText.Should().Be("body shape"); anchor.Formatting.Alignment.Should().Be(TextAlignment.Left);
    }

    [Theory]
    [InlineData("paragraph")]
    [InlineData("leaf-alias")]
    [InlineData("group-child")]
    [InlineData("shape-alias")]
    public void CapturedOwnersCannotAdoptReplacementsOrAdditionalPhysicalAliases(string drift)
    {
        var f = ShapeTextFixture.Create(ordered: true, grouped: true);
        var target = Target(f); var command = Align(target, TextAlignment.Center); var formatting = f.Text.Formatting;
        if (drift == "paragraph") f.Shape.TextParagraphs[1] = DocumentModelCloner.CloneParagraph(f.Text, RevisionClonePolicy.Preserve);
        if (drift == "leaf-alias") f.Shape.TextParagraphs.Add(f.Text);
        if (drift == "group-child") f.Group!.Children[0] = Shape.TextBoxWith(f.Shape.PlainText, 120, 80);
        if (drift == "shape-alias")
        {
            var other = new Paragraph(); other.Runs.Add(Run.FromShape(f.Shape)); f.Document.Blocks.Add(other);
        }
        target.IsCurrent.Should().BeFalse(); target.CanFormat.Should().BeFalse();
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(formatting); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("empty-run-lock")]
    [InlineData("tracking")]
    [InlineData("protection")]
    [InlineData("atomic")]
    [InlineData("run-revision")]
    [InlineData("paragraph-revision")]
    public void WholeParagraphLocksPolicyAndNonliteralContentRefuseBeforeMutation(string refusal)
    {
        var f = ShapeTextFixture.Create();
        switch (refusal)
        {
            case "empty-run-lock":
                f.Text.Runs.Add(new Run(string.Empty) { Control = new(ContentControlKind.RichText,
                    LockMode: ContentControlLockMode.ContentLocked) }); break;
            case "tracking": f.Document.TrackRevisions = true; break;
            case "protection": f.Document.Protection = new(ProtectionMode.TrackChangesOnly); break;
            case "atomic": f.Text.Runs[0].FieldKind = RunFieldKind.PageNumber; break;
            case "run-revision": f.Text.Runs[0].Revision = RevisionKind.Inserted; break;
            case "paragraph-revision": f.Text.ParagraphFormatRevision = new(ParagraphFormatting.Default, "Reviewer", null); break;
        }
        var target = Target(f); target.IsCurrent.Should().BeTrue(); target.CanFormat.Should().BeFalse();
        var formatting = f.Text.Formatting; var mirror = f.Run.Text;
        var command = Align(target, TextAlignment.Center);
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(formatting); f.Run.Text.Should().Be(mirror);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void BoundSubmissionCannotAdoptParagraphPropertiesChangedByTheAuthorProvider()
    {
        var f = ShapeTextFixture.Create(ordered: true); var target = Target(f);
        var command = Align(target, TextAlignment.Center); var originalRuns = f.Text.Runs.ToArray();
        var changed = f.Text.Formatting with { SpaceBeforePt = 27, SpaceBeforeIsSet = true };
        var owner = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        var context = new AuthorContext(f.Document, () => f.Text.Formatting = changed);
        var view = DocumentCommandBus.CreateDocumentBound(owner, f.Document, context);
        try
        {
            Action apply = () => view.Execute(command); apply.Should().Throw<InvalidOperationException>();
            context.AuthorCalls.Should().Be(1); f.Text.Formatting.Should().BeSameAs(changed);
            f.Text.Formatting.Alignment.Should().Be(TextAlignment.Left);
            f.Text.Runs.Should().Equal(originalRuns); owner.CanUndo.Should().BeFalse(); owner.CanRedo.Should().BeFalse();
        }
        finally { view.DetachBinding(); }
    }

    [Fact]
    public void TargetCaptureDoesNotAdoptParagraphPropertiesChangedBeforeCommandConstruction()
    {
        var f = ShapeTextFixture.Create(); var target = Target(f);
        var changed = f.Text.Formatting with { SpaceBeforePt = 27, SpaceBeforeIsSet = true };
        f.Text.Formatting = changed;
        target.IsCurrent.Should().BeTrue("the source owner remains the same while its captured edit policy changes");
        Action create = () => Align(target, TextAlignment.Center); create.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(changed); f.Text.Formatting.Alignment.Should().Be(TextAlignment.Left);
    }

    [Fact]
    public void AcceptedHistoryCannotAdoptAnEqualParagraphReplacementOnUndoOrRedo()
    {
        var f = ShapeTextFixture.Create(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(Align(Target(f), TextAlignment.Center)); var accepted = f.Text.Formatting;
        f.Shape.TextParagraphs[1] = DocumentModelCloner.CloneParagraph(f.Text, RevisionClonePolicy.Preserve);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(accepted); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        f.Shape.TextParagraphs[1] = f.Text; bus.Undo().Should().BeTrue(); var original = f.Text.Formatting;
        f.Shape.TextParagraphs[1] = DocumentModelCloner.CloneParagraph(f.Text, RevisionClonePolicy.Preserve);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(original); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void PolicyChangeAllowsTheAcceptedInverseButRefusesNewForwardHistory()
    {
        var f = ShapeTextFixture.Create(); var original = f.Text.Formatting;
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(Align(Target(f), TextAlignment.Center)); var accepted = f.Text.Formatting;
        f.Document.TrackRevisions = true;
        bus.Undo().Should().BeTrue(); f.Text.Formatting.Should().BeSameAs(original);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Text.Formatting.Should().BeSameAs(original); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        f.Document.TrackRevisions = false; bus.Redo().Should().BeTrue();
        f.Text.Formatting.Should().BeSameAs(accepted); f.Text.ParagraphFormatRevision.Should().BeNull();
    }

    [Fact]
    public void RecordedGroupRestoresTheLegitimateSectionAndParagraphPolicyStages()
    {
        var f = ShapeTextFixture.Create(nonfinal: true, grouped: true); var original = f.Text.Formatting;
        var inserted = new Paragraph("earlier section") { SectionBreak = new Section(new PageSettings()) };
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        using (var scope = bus.BeginCommandScope())
        {
            bus.Execute(new InsertParagraphCommand(0, inserted));
            var source = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 1, false,
                StoryHeaderFooterSlot.Header, 0, f.Anchor, 1, [0]);
            bus.Execute(Align(ParagraphFormattingTarget.ForShape(source, 1, f.Text), TextAlignment.Center));
            bus.Execute(Align(ParagraphFormattingTarget.ForShape(source, 1, f.Text), TextAlignment.Right));
            scope.Commit("section and textbox alignment").Should().BeTrue();
        }
        var accepted = f.Text.Formatting;
        bus.Undo().Should().BeTrue(); f.Document.Blocks.Should().ContainSingle(); f.Text.Formatting.Should().BeSameAs(original);
        bus.Redo().Should().BeTrue(); f.Document.Blocks[0].Should().BeSameAs(inserted);
        f.Text.Formatting.Should().BeSameAs(accepted); accepted.Alignment.Should().Be(TextAlignment.Right);
        f.Text.PlainText.Should().Be("cat"); f.Anchor.Runs[0].Text.Should().Be("ANCHOR_LITERAL");
    }

    private static ParagraphFormattingTarget Target(ShapeTextFixture f) => ParagraphFormattingTarget.ForShape(f.Capture(), 1, f.Text);
    private static SourceBoundParagraphFormattingCommand Align(ParagraphFormattingTarget target, TextAlignment alignment) =>
        new(target, target.Paragraph.Formatting with { Alignment = alignment, AlignmentIsSet = true });

    private sealed class AuthorContext(TextDocument document, Action beforeAuthor) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public int AuthorCalls { get; private set; }
        public string RevisionAuthor { get { AuthorCalls++; beforeAuthor(); return "Reviewer"; } }
    }
}
