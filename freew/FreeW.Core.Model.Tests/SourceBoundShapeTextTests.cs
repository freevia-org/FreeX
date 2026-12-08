namespace FreeW.Core.Model.Tests;

public sealed class ShapeTextSourceTargetTests
{
    [Theory]
    [InlineData(StoryHeaderFooterSlot.Header, false)] [InlineData(StoryHeaderFooterSlot.Footer, false)]
    [InlineData(StoryHeaderFooterSlot.FirstHeader, false)] [InlineData(StoryHeaderFooterSlot.FirstFooter, false)]
    [InlineData(StoryHeaderFooterSlot.EvenHeader, false)] [InlineData(StoryHeaderFooterSlot.EvenFooter, false)]
    [InlineData(StoryHeaderFooterSlot.Header, true)] [InlineData(StoryHeaderFooterSlot.Footer, true)]
    [InlineData(StoryHeaderFooterSlot.FirstHeader, true)] [InlineData(StoryHeaderFooterSlot.FirstFooter, true)]
    [InlineData(StoryHeaderFooterSlot.EvenHeader, true)] [InlineData(StoryHeaderFooterSlot.EvenFooter, true)]
    public void ExplicitAuthoredSlotAndAnchorAdmitsLegacyAndOrderedShapes(StoryHeaderFooterSlot slot, bool ordered)
    {
        var f = ShapeTextFixture.Create(ordered: ordered, slot: slot);
        var target = f.Capture(); var before = f.Anchor.Runs.ToArray();
        target.IsCurrent.Should().BeTrue(); target.Document.Should().BeSameAs(f.Document);
        target.AnchorParagraph.Should().BeSameAs(f.Anchor); target.AnchorRun.Should().BeSameAs(f.Run);
        target.Shape.Should().BeSameAs(f.Shape); target.ChildPath.Should().BeEmpty();
        target.CanEditParagraph(1, f.Text, 0, 3).Should().BeTrue();
        target.CanEditParagraph(0, f.Text, 0, 3).Should().BeFalse();
        f.Anchor.Runs.Should().Equal(before); f.Text.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData("shape", false)] [InlineData("shape", true)]
    [InlineData("run", false)] [InlineData("run", true)]
    [InlineData("group-child", false)] [InlineData("group-child", true)]
    [InlineData("stored-note", false)] [InlineData("stored-note", true)]
    public void PhysicalDrawingAliasesRefuseEvenEmptyShapesAndUnsupportedStoredOwners(string alias, bool empty)
    {
        var f = ShapeTextFixture.Create(grouped: alias == "group-child", empty: empty);
        var target = f.Capture(); target.IsCurrent.Should().BeTrue();
        if (alias == "group-child") f.Group!.Children[1] = f.Shape;
        else
        {
            var other = new Paragraph(); other.Runs.Add(alias == "run" ? f.Run : Run.FromShape(f.Shape));
            if (alias == "stored-note") f.Document.Footnotes[7] = new Footnote(7) { Content = { other } };
            else f.Document.Blocks.Add(other);
        }
        target.IsCurrent.Should().BeFalse();
        Action capture = () => f.Capture(); capture.Should().Throw<InvalidOperationException>();
        f.Shape.TextParagraphs.Should().HaveCount(empty ? 0 : 2);
    }

    [Theory]
    [InlineData("story")] [InlineData("anchor")] [InlineData("run")] [InlineData("shape")]
    [InlineData("group-child")] [InlineData("duplicate-anchor")]
    public void EqualDataReplacementNeverInheritsCapturedDrawingAuthority(string replacement)
    {
        var f = ShapeTextFixture.Create(grouped: replacement == "group-child"); var target = f.Capture();
        switch (replacement)
        {
            case "story": f.Document.Header = new HeaderFooter { Paragraphs = { f.Anchor } }; break;
            case "anchor": f.Story.Paragraphs[0] = DocumentModelCloner.CloneParagraph(f.Anchor, RevisionClonePolicy.Preserve); break;
            case "run": f.Anchor.Runs[1] = RevisionEditPlanner.CloneRunWithText(f.Run, f.Run.Text); break;
            case "shape": f.Run.Shape = Shape.TextBoxWith(f.Shape.PlainText, 120, 80); break;
            case "group-child": f.Group!.Children[0] = Shape.TextBoxWith(f.Shape.PlainText, 120, 80); break;
            case "duplicate-anchor": f.Story.Paragraphs.Add(f.Anchor); break;
        }
        target.IsCurrent.Should().BeFalse();
    }

    [Fact]
    public void SharedHeaderDisplayAttachmentsAreOneSourceButAttachmentDriftRefuses()
    {
        var f = ShapeTextFixture.Create(); f.Document.FinalSectionHeadersFooters.EvenHeader = f.Story;
        var target = f.Capture(); target.IsCurrent.Should().BeTrue();
        f.Document.FinalSectionHeadersFooters.FirstHeader = f.Story;
        target.IsCurrent.Should().BeFalse(); f.Capture().IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void CallerChildPathIsCopiedAndCannotRetargetTheCapturedGroupLeaf()
    {
        var f = ShapeTextFixture.Create(grouped: true); var path = new[] { 0 };
        var target = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 0, true, f.Slot, 0, f.Anchor, 1, path);
        path[0] = 1; target.ChildPath.Should().Equal(0); target.Shape.Should().BeSameAs(f.Shape); target.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void RangeLocksChangeAvailabilityWithoutReplacingTheDrawingSource()
    {
        var f = ShapeTextFixture.Create(); var target = f.Capture();
        f.Text.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        target.IsCurrent.Should().BeTrue(); target.CanEditParagraph(1, f.Text, 0, 3).Should().BeFalse();
        f.Document.Protection = new(ProtectionMode.ReadOnly);
        target.IsCurrent.Should().BeTrue("viewing/source currency does not derive from global edit permissions");
        f.Text.Runs[0].Control = null; target.CanEditParagraph(1, f.Text, 0, 3).Should().BeTrue("global command policy remains the canonical session's responsibility");
    }
}

public sealed class SourceBoundShapeTextCommandsTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void AcceptedRunPayloadAndOriginalMirrorSurviveUndoRedo(bool ordered, bool grouped)
    {
        var f = ShapeTextFixture.Create(ordered, grouped); var target = f.Capture();
        f.Run.Text = grouped ? "unrelated group cache" : "original direct cache";
        var mirror = f.Run.Text; var originalRuns = f.Text.Runs.ToArray();
        var inserted = new Run("dog", RunFormatting.Default with { Italic = true })
            { StyleId = "AcceptedCharacter", Revision = RevisionKind.Inserted, RevisionAuthor = "Accepted reviewer", RevisionDateXml = "2026-01-02T03:04:05Z" };
        var plan = StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [inserted])!;
        var command = new EditShapeTextParagraphCommand(target, 1, f.Text, plan);
        inserted.Text = "caller drift"; var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(command); f.Text.PlainText.Should().Be("dog"); var accepted = f.Text.Runs.Single();
        accepted.StyleId.Should().Be("AcceptedCharacter"); accepted.RevisionAuthor.Should().Be("Accepted reviewer");
        accepted.RevisionDateXml.Should().Be("2026-01-02T03:04:05Z"); var afterMirror = f.Run.Text;
        afterMirror.Should().Be(grouped ? mirror : f.Shape.PlainText);
        bus.Undo().Should().BeTrue(); f.Text.PlainText.Should().Be("cat"); f.Text.Runs.Should().Equal(originalRuns); f.Run.Text.Should().Be(mirror);
        f.Document.TrackRevisions = true; // Redo owns the accepted payload, not a fresh author/tracking decision.
        bus.Redo().Should().BeTrue(); f.Text.Runs.Should().ContainSingle().Which.Should().BeSameAs(accepted);
        accepted.RevisionAuthor.Should().Be("Accepted reviewer"); f.Run.Text.Should().Be(afterMirror);
        f.Anchor.Runs[0].Text.Should().Be("ANCHOR_LITERAL"); ((Paragraph)f.Document.Blocks[0]).PlainText.Should().Be("BODY");
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void StructuralPayloadIsDetachedAndRestoresExactOriginalParagraphs(bool grouped)
    {
        var f = ShapeTextFixture.Create(grouped: grouped); var target = f.Capture(); var original = f.Shape.TextParagraphs.ToArray();
        var replacement = new Paragraph("accepted") { StyleId = "AcceptedStyle", MarkFormatting = RunFormatting.Default with { Bold = true } };
        replacement.Runs[0].Revision = RevisionKind.Inserted; replacement.Runs[0].RevisionAuthor = "Accepted reviewer";
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(target, [replacement]);
        replacement.Runs[0].Text = "caller drift"; replacement.StyleId = "caller style";
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); bus.Execute(command);
        var accepted = f.Shape.TextParagraphs.Single(); accepted.PlainText.Should().Be("accepted"); accepted.StyleId.Should().Be("AcceptedStyle");
        accepted.MarkFormatting!.Bold.Should().BeTrue(); accepted.Runs[0].RevisionAuthor.Should().Be("Accepted reviewer");
        target.IsCurrent.Should().BeTrue("the stable anchor is not the replaced first textbox paragraph");
        bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().Equal(original);
        bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(accepted);
    }

    [Fact]
    public void EmptyTextboxCanReceiveItsFirstParagraphThroughItsRealAnchor()
    {
        var f = ShapeTextFixture.Create(empty: true); var target = f.Capture();
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(target, [new Paragraph("first")]));
        f.Shape.PlainText.Should().Be("first"); bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().BeEmpty();
        bus.Redo().Should().BeTrue(); f.Shape.PlainText.Should().Be("first");
    }

    [Theory]
    [InlineData("lock")] [InlineData("run")] [InlineData("mirror")]
    public void LateForeignChangeRefusesBeforeCompositeWritesAndPreservesHistory(string drift)
    {
        var f = ShapeTextFixture.Create(); var command = Edit(f, "dog");
        if (drift == "lock") f.Text.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        if (drift == "run") f.Text.Runs[0] = RevisionEditPlanner.CloneRunWithText(f.Text.Runs[0], "cat");
        if (drift == "mirror") f.Run.Text = "foreign cache";
        var mirror = f.Run.Text; var old = f.Text.Runs.ToArray(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        var changed = 0; bus.Changed += () => changed++;
        Action apply = () => bus.Execute(new CompositeDocumentCommand("atomic", [new InsertParagraphCommand(0, new Paragraph("MUST_NOT_INSERT")), command]));
        apply.Should().Throw<InvalidOperationException>(); f.Document.Blocks.Should().ContainSingle();
        f.Text.Runs.Should().Equal(old); f.Text.PlainText.Should().Be("cat"); f.Run.Text.Should().Be(mirror);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse(); changed.Should().Be(0);
    }

    [Theory]
    [InlineData("wrapper")] [InlineData("tabs")]
    public void PlannedParagraphPolicyCannotFollowForeignEqualWrapperOrMutableTabs(string change)
    {
        var f = ShapeTextFixture.Create(); var tabs = new List<TabStop> { new(18) };
        f.Text.Formatting = ParagraphFormatting.Default with { TabStops = tabs };
        f.Text.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "source");
        var command = Edit(f, "dog"); var target = f.Capture();
        if (change == "wrapper") f.Text.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "source");
        else tabs[0] = new(36);
        target.IsCurrent.Should().BeTrue("the frame is still current, but the accepted text operation must retain its own paragraph policy");
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Text.PlainText.Should().Be("cat"); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void EqualPayloadNoopPreservesTheRedoStack()
    {
        var f = ShapeTextFixture.Create(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(Edit(f, "dog")); bus.Undo().Should().BeTrue(); var changed = 0; bus.Changed += () => changed++;
        bus.Execute(new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text, StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [new Run("cat")])!));
        bus.CanRedo.Should().BeTrue(); bus.CanUndo.Should().BeFalse(); changed.Should().Be(0);
    }

    [Fact]
    public void RecordedGroupRestoresTheLegitimateSectionOrdinalBeforeTheShapeEditOnRedo()
    {
        var f = ShapeTextFixture.Create(nonfinal: true); var originalSection = ((Paragraph)f.Document.Blocks[0]).SectionBreak!;
        var inserted = new Paragraph("earlier section") { SectionBreak = new Section(new PageSettings()) };
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.BeginUndoGroup(); bus.Execute(new InsertParagraphCommand(0, inserted));
        f.Document.Sections[1].Should().BeSameAs(originalSection);
        var target = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 1, false, StoryHeaderFooterSlot.Header, 0, f.Anchor, 1);
        bus.Execute(Edit(f, "dog", target)); bus.CommitUndoGroup("section then shape");
        bus.Undo().Should().BeTrue(); f.Document.Blocks.Should().ContainSingle(); f.Text.PlainText.Should().Be("cat");
        bus.Redo().Should().BeTrue(); f.Document.Blocks[0].Should().BeSameAs(inserted); f.Text.PlainText.Should().Be("dog");
        bus.Undo().Should().BeTrue(); f.Text.PlainText.Should().Be("cat");
        var foreign = new Section(new PageSettings()); foreign.HeadersFooters.Header = f.Story;
        ((Paragraph)f.Document.Blocks[0]).SectionBreak = foreign;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>(); f.Text.PlainText.Should().Be("cat");
        f.Document.Blocks.Should().ContainSingle();
    }

    [Fact]
    public void RecordedStructuralThenRunEditsComposeThroughTheirIntermediateParagraphs()
    {
        var f = ShapeTextFixture.Create(); var target = f.Capture(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.BeginUndoGroup(); bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(target, [new Paragraph("cat")]));
        var accepted = f.Shape.TextParagraphs.Single();
        bus.Execute(new EditShapeTextParagraphCommand(target, 0, accepted, StoryParagraphRunEditPlanner.PlanReplace(accepted, 0, 3, [new Run("dog")])!));
        bus.CommitUndoGroup("split then type"); f.Shape.PlainText.Should().Be("dog");
        bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().HaveCount(2); f.Text.PlainText.Should().Be("cat");
        bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(accepted); accepted.PlainText.Should().Be("dog");
    }

    [Fact]
    public void StructuralPayloadDetachesCurrentAndPriorTabsAndPreservesRevisionPresence()
    {
        var f = ShapeTextFixture.Create(); var tabs = new List<TabStop> { new(18) }; var previousTabs = new List<TabStop> { new(36) };
        var replacement = new Paragraph("accepted") { StyleId = "Current", Formatting = ParagraphFormatting.Default with { TabStops = tabs },
            ParagraphFormatRevision = new(ParagraphFormatting.Default with { TabStops = previousTabs }, "Accepted reviewer", "2026-01-02T03:04:05Z")
                { PreviousStyle = new(null) }, MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Mark reviewer" };
        replacement.BookmarkNames.Add("synthetic");
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), [replacement]);
        tabs[0] = new(99); previousTabs.Clear(); replacement.Runs[0].Text = "caller drift";
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); bus.Execute(command);
        var accepted = f.Shape.TextParagraphs.Single(); accepted.PlainText.Should().Be("accepted");
        accepted.Formatting.TabStops.Single().PositionPt.Should().Be(18);
        accepted.ParagraphFormatRevision!.PreviousParagraphFormatting.TabStops.Single().PositionPt.Should().Be(36);
        accepted.ParagraphFormatRevision.PreviousStyle.Should().NotBeNull(); accepted.ParagraphFormatRevision.PreviousStyle!.StyleId.Should().BeNull();
        accepted.ParagraphFormatRevision.Author.Should().Be("Accepted reviewer"); accepted.MarkRevisionAuthor.Should().Be("Mark reviewer");
        accepted.BookmarkNames.Should().Equal("synthetic");
        bus.Undo().Should().BeTrue(); bus.Redo().Should().BeTrue(); f.Shape.TextParagraphs.Single().Should().BeSameAs(accepted);
    }

    [Fact]
    public void AForeignCommandContextCannotApplyTheCapturedShapeEdit()
    {
        var f = ShapeTextFixture.Create(); var edit = Edit(f, "dog"); var other = ShapeTextFixture.Create();
        Action apply = () => new DocumentCommandBus(new ShapeTextFixture.Context(other.Document)).Execute(edit);
        apply.Should().Throw<InvalidOperationException>(); f.Text.PlainText.Should().Be("cat"); other.Text.PlainText.Should().Be("cat");
    }

    [Fact]
    public void EqualStructuralPayloadDoesNotConsumeRedo()
    {
        var f = ShapeTextFixture.Create(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(Edit(f, "dog")); bus.Undo().Should().BeTrue();
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), f.Shape.TextParagraphs));
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void RecordedParagraphReviewThenStructuralEditRestoresBothMetadataPhases()
    {
        var f = ShapeTextFixture.Create(); var revision = new ParagraphFormatRevision(ParagraphFormatting.Default, "Reviewer", "2026-01-02T03:04:05Z")
            { PreviousStyle = new(null) }; f.Text.ParagraphFormatRevision = revision;
        var row = RevisionList.Enumerate(f.Document).Single(entry => entry.Target == RevisionEntryTarget.ParagraphProperties);
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); bus.BeginUndoGroup();
        RevisionResolutionCoordinator.Accept(bus, f.Document, row).Should().BeTrue(); f.Text.ParagraphFormatRevision.Should().BeNull();
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), [new Paragraph("after review")]));
        bus.CommitUndoGroup("review then split"); bus.Undo().Should().BeTrue(); f.Text.ParagraphFormatRevision.Should().BeSameAs(revision);
        bus.Redo().Should().BeTrue(); f.Shape.PlainText.Should().Be("after review");
        bus.Undo().Should().BeTrue(); f.Text.ParagraphFormatRevision.Should().BeSameAs(revision);
    }

    [Fact]
    public void SpanningAndNestedFormMetadataNoopDoesNotNormalizeAnEmptyDirectMirror()
    {
        var f = ShapeTextFixture.Create(); var entries = new List<string> { "one", "two" };
        var nested = new List<NestedComplexField> { new(new ComplexField("FORMDROPDOWN", FormField: new LegacyFormField
            { Kind = LegacyFormFieldKind.DropDown, DropDownEntries = entries }), "one", NestedComplexFieldPlacement.Result, 0, 3) };
        var field = new ComplexField("IF 1 = 1 cat dog", NestedFields: nested);
        f.Text.SpanningFieldStart = field; f.Text.SpanningFieldOwner = field; f.Text.EndsSpanningField = true; f.Run.Text = string.Empty;
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); var runs = f.Text.Runs.ToArray();
        bus.Execute(new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), f.Shape.TextParagraphs));
        f.Run.Text.Should().BeEmpty(); f.Text.Runs.Should().Equal(runs); f.Text.SpanningFieldStart.Should().BeSameAs(field);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Fact]
    public void MutatingNestedSpanningFieldCollectionsCannotSilentlyChangeTheFrozenSourceProof()
    {
        var f = ShapeTextFixture.Create(); var nested = new List<NestedComplexField>();
        f.Text.SpanningFieldStart = new ComplexField("PAGE", NestedFields: nested);
        var command = new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), [new Paragraph("replacement")]);
        nested.Add(new(new ComplexField("PAGE"), "1", NestedComplexFieldPlacement.Result, 0, 1));
        var original = f.Shape.TextParagraphs.ToArray(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Shape.TextParagraphs.Should().Equal(original); f.Text.PlainText.Should().Be("cat"); bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(-1, 1, 1)] [InlineData(2, 1, 1)] [InlineData(0, 4, 1)]
    [InlineData(0, 3, -1)] [InlineData(0, 3, 99)]
    public void MalformedManualPlansRefuseBeforeHistoryOrSourceWrites(int start, int end, int caret)
    {
        var f = ShapeTextFixture.Create(); var mirror = f.Run.Text;
        Action create = () => new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text, new([new Run("dog")], [], start, end, caret));
        create.Should().Throw<ArgumentException>(); f.Text.PlainText.Should().Be("cat"); f.Run.Text.Should().Be(mirror);
    }

    [Fact]
    public void ManualPartialAtomicRangeAndDroppingUnselectedLockedContentRefuse()
    {
        var f = ShapeTextFixture.Create(); f.Text.Runs[0].FieldKind = RunFieldKind.PageNumber;
        Action atomic = () => new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text, new([new Run("dog")], [], 1, 2, 1));
        atomic.Should().Throw<ArgumentException>(); f.Text.Runs[0].FieldKind = RunFieldKind.None;
        var locked = new Run("LOCK") { Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked) };
        f.Text.Runs.Insert(0, locked);
        Action drop = () => new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text, new([new Run("dog")], [], 4, 7, 3));
        drop.Should().Throw<ArgumentException>(); f.Text.PlainText.Should().Be("LOCKcat");
        var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document));
        bus.Execute(new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text, StoryParagraphRunEditPlanner.PlanReplace(f.Text, 4, 7, [new Run("dog")])!));
        f.Text.PlainText.Should().Be("LOCKdog"); f.Text.Runs[0].Control.Should().BeSameAs(locked.Control);
        bus.Undo().Should().BeTrue(); f.Text.PlainText.Should().Be("LOCKcat");
    }

    [Fact]
    public void ARealFailingLaterChildCompensatesTheAcceptedShapeEdit()
    {
        var f = ShapeTextFixture.Create(); var bus = new DocumentCommandBus(new ShapeTextFixture.Context(f.Document)); var runs = f.Text.Runs.ToArray(); var mirror = f.Run.Text;
        Action apply = () => bus.Execute(new CompositeDocumentCommand("rollback", [Edit(f, "dog"), new Refuse()]));
        apply.Should().Throw<InvalidOperationException>().WithMessage("later failure");
        f.Text.PlainText.Should().Be("cat"); f.Text.Runs.Should().Equal(runs); f.Run.Text.Should().Be(mirror); bus.CanUndo.Should().BeFalse();
    }

    private static EditShapeTextParagraphCommand Edit(ShapeTextFixture f, string text, ShapeTextSourceTarget? target = null) =>
        new(target ?? f.Capture(), 1, f.Text, StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [new Run(text)])!);
    private sealed class Refuse : IDocumentCommand
    {
        public string Label => "refuse"; public void Apply(IDocumentCommandContext context) => throw new InvalidOperationException("later failure");
        public void Revert(IDocumentCommandContext context) { }
    }
}

internal sealed record ShapeTextFixture(TextDocument Document, HeaderFooter Story, Paragraph Anchor, Run Run,
    Shape Shape, Paragraph Text, DrawingGroup? Group, StoryHeaderFooterSlot Slot, bool Ordered, bool Nonfinal)
{
    internal sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    internal ShapeTextSourceTarget Capture() => ShapeTextSourceTarget.ForHeaderFooter(Document, 0, !Nonfinal, Slot, Ordered ? 1 : 0, Anchor, 1, Group is null ? [] : [0]);
    internal static ShapeTextFixture Create(bool ordered = false, bool grouped = false, bool empty = false, bool nonfinal = false,
        StoryHeaderFooterSlot slot = StoryHeaderFooterSlot.Header)
    {
        var text = new Paragraph("cat") { StyleId = "SourceStyle", MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        var shape = new Shape(ShapeKind.TextBox, 120, 80); if (!empty) { shape.TextParagraphs.Add(new Paragraph("first")); shape.TextParagraphs.Add(text); }
        DrawingGroup? group = null;
        if (grouped)
        {
            group = new DrawingGroup { WidthPt = 180, HeightPt = 80 };
            group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
            group.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20)); group.ChildOffsets.Add((140, 0));
        }
        var run = grouped ? Run.FromDrawingGroup(group!) : Run.FromShape(shape);
        var anchor = new Paragraph("ANCHOR_LITERAL"); anchor.Runs.Add(run);
        var story = ordered ? HeaderFooter.FromOrderedBlocks([new Paragraph("before"), anchor, new Paragraph("after")])
            : new HeaderFooter { Paragraphs = { anchor } };
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY") { SectionBreak = nonfinal ? new Section(new PageSettings()) : null });
        var store = nonfinal ? document.Sections[0].HeadersFooters : document.FinalSectionHeadersFooters;
        switch (slot)
        {
            case StoryHeaderFooterSlot.Header: store.Header = story; break; case StoryHeaderFooterSlot.Footer: store.Footer = story; break;
            case StoryHeaderFooterSlot.FirstHeader: store.FirstHeader = story; break; case StoryHeaderFooterSlot.FirstFooter: store.FirstFooter = story; break;
            case StoryHeaderFooterSlot.EvenHeader: store.EvenHeader = story; break; case StoryHeaderFooterSlot.EvenFooter: store.EvenFooter = story; break;
        }
        return new(document, story, anchor, run, shape, text, group, slot, ordered, nonfinal);
    }
}
