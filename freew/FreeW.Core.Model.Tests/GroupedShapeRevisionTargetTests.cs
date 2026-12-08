namespace FreeW.Core.Model.Tests;

public sealed class GroupedShapeRevisionTargetTests
{
    [Theory]
    [InlineData(false, true)] [InlineData(false, false)]
    [InlineData(true, true)] [InlineData(true, false)]
    public void TargetedGroupedMarkReviewRetainsItsExactLeafAndOtherPendingChanges(bool nested, bool accept)
    {
        var f = Create(nested); var before = f.Bus.GetCommittedState();
        var row = RevisionList.Enumerate(f.Document).Single(entry => ReferenceEquals(entry.Paragraph, f.First));
        var navigation = RevisionList.ResolveNavigationTarget(f.Document, row);
        navigation.Should().NotBeNull(); navigation!.Shape!.Shape.Should().BeSameAs(f.Shape);
        navigation.Shape.ChildPath.Should().Equal(nested ? new[] { 0, 0 } : new[] { 0 }); navigation.IsCurrent(f.Document).Should().BeTrue();
        var resolved = accept ? RevisionResolutionCoordinator.Accept(f.Bus, f.Document, row) : RevisionResolutionCoordinator.Reject(f.Bus, f.Document, row);
        resolved.Should().BeTrue(); AssertResolved(); AssertOther();
        f.Bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().Equal(f.First, f.Second);
        f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD"); f.First.MarkRevision.Should().Be(RevisionKind.Deleted);
        f.First.MarkRevisionAuthor.Should().Be("Mark author"); f.First.MarkRevisionDateXml.Should().Be("2026-01-02T03:04:05Z");
        f.Bus.GetCommittedState().Identity.Should().Be(before.Identity); AssertOther();
        f.Bus.Redo().Should().BeTrue(); AssertResolved(); AssertOther();
        void AssertResolved()
        {
            if (accept) { f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Second); f.Second.PlainText.Should().Be("ABCD"); }
            else { f.Shape.TextParagraphs.Should().Equal(f.First, f.Second); f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD"); }
            f.Shape.TextParagraphs.Should().OnlyContain(paragraph => paragraph.MarkRevision == RevisionKind.None);
        }
        void AssertOther()
        {
            f.OtherRun.Text.Should().Be("OTHER"); f.OtherRun.Revision.Should().Be(RevisionKind.Inserted);
            f.OtherRun.RevisionAuthor.Should().Be("Other author"); f.Drawing.Text.Should().BeEmpty(); f.Body.PlainText.Should().Be("BODY");
            f.Document.Header!.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Anchor);
        }
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void WholeReviewRecursesARealNestedDrawingGroupAndRestoresItOnUndo(bool accept)
    {
        var f = Create(nested: true); f.OtherRun.Revision = RevisionKind.None; f.OtherRun.RevisionAuthor = null;
        (accept ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document) : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document)).Should().BeTrue();
        AssertAfter(); f.Bus.Undo().Should().BeTrue(); f.Shape.TextParagraphs.Should().Equal(f.First, f.Second);
        f.First.MarkRevision.Should().Be(RevisionKind.Deleted); f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD");
        f.Bus.Redo().Should().BeTrue(); AssertAfter();
        void AssertAfter()
        {
            f.Shape.TextParagraphs.Count.Should().Be(accept ? 1 : 2);
            string.Concat(f.Shape.TextParagraphs.Select(paragraph => paragraph.PlainText)).Should().Be("ABCD");
            f.Shape.TextParagraphs.Should().OnlyContain(paragraph => paragraph.MarkRevision == RevisionKind.None);
            f.Drawing.DrawingGroup.Should().BeSameAs(f.Root); f.Drawing.Text.Should().BeEmpty(); f.OtherRun.Text.Should().Be("OTHER");
        }
    }

    [Theory]
    [InlineData("sourceonly")] [InlineData("locked")] [InlineData("alias")] [InlineData("replacement")]
    public void AGroupedRowDoesNotBorrowMutationAuthorityFromItsNavigation(string change)
    {
        var f = Create(nested: false);
        if (change == "locked") f.Drawing.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var row = RevisionList.Enumerate(f.Document).Single(entry => ReferenceEquals(entry.Paragraph, f.First));
        var navigation = RevisionList.ResolveNavigationTarget(f.Document, row); navigation.Should().NotBeNull();
        if (change == "sourceonly")
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>");
            var part = new PreservedPart("/word/header1.xml", bytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml");
            f.Document.Preserved.Parts.Add(part);
            f.Document.Header = HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(part.PartName, "Preserved fixture", [part]));
            f.Document.Header.IsReadOnly.Should().BeTrue();
        }
        if (change == "alias")
        {
            var secondGroup = new DrawingGroup(); secondGroup.Children.AddRange([f.Shape, new Shape(ShapeKind.Rectangle, 10, 10)]);
            secondGroup.ChildOffsets.AddRange([(0, 0), (140, 0)]); var alias = new Paragraph(); alias.Runs.Add(Run.FromDrawingGroup(secondGroup)); f.Document.Blocks.Add(alias);
        }
        if (change == "replacement")
        {
            var equal = new DrawingGroup { WidthPt = f.Root.WidthPt, HeightPt = f.Root.HeightPt };
            equal.Children.AddRange(f.Root.Children); equal.ChildOffsets.AddRange(f.Root.ChildOffsets); f.Drawing.DrawingGroup = equal;
        }
        f.Bus.RecordExternalMutation(); var before = f.Bus.GetCommittedState(); var changed = 0; f.Bus.Changed += () => changed++;
        navigation!.IsCurrent(f.Document).Should().Be(change is "locked" or "alias");
        RevisionResolutionCoordinator.Accept(f.Bus, f.Document, row).Should().BeFalse();
        f.Shape.TextParagraphs.Should().Equal(f.First, f.Second); f.First.MarkRevision.Should().Be(RevisionKind.Deleted);
        f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD"); f.OtherRun.Revision.Should().Be(RevisionKind.Inserted);
        f.Bus.GetCommittedState().Should().Be(before); f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeFalse(); changed.Should().Be(0);
    }

    [Fact]
    public void NewGroupedRowsPreserveAnOrdinaryBodyRowsLegacyConstructorEqualityAndOrdinal()
    {
        var f = Create(nested: false); var run = new Run("BODY INSERT") { Revision = RevisionKind.Inserted, RevisionAuthor = "Body author" };
        f.Body.Runs.Clear(); f.Body.Runs.Add(run);
        var expected = new RevisionEntry(0, RevisionEntryKind.Insertion, "Body author", null, "BODY INSERT", f.Body, run);
        var rows = RevisionList.Enumerate(f.Document); rows[0].Should().Be(expected); RevisionList.IsSameTarget(rows[0], expected).Should().BeTrue();
        RevisionList.IsCurrent(f.Document, expected).Should().BeTrue(); RevisionResolutionCoordinator.Accept(f.Bus, f.Document, expected).Should().BeTrue();
        run.Revision.Should().Be(RevisionKind.None); f.First.MarkRevision.Should().Be(RevisionKind.Deleted); f.OtherRun.Revision.Should().Be(RevisionKind.Inserted);
        f.Bus.Undo().Should().BeTrue(); run.Revision.Should().Be(RevisionKind.Inserted); f.Bus.Redo().Should().BeTrue(); run.Revision.Should().Be(RevisionKind.None);
    }

    [Theory]
    [InlineData(false, true)] [InlineData(false, false)]
    [InlineData(true, true)] [InlineData(true, false)]
    public void TargetedGroupedRunAndFormattingRowsUseTheSameOriginalHistory(bool formatting, bool accept)
    {
        var f = Create(nested: true); f.First.MarkRevision = RevisionKind.None; f.First.MarkRevisionAuthor = null; f.First.MarkRevisionDateXml = null;
        var source = f.First.Runs[0]; FormatRevision? prior = null;
        if (formatting)
        {
            source.Formatting = new RunFormatting { Bold = true };
            prior = new(new RunFormatting { Bold = false }, "Run author", "2026-01-02T03:04:05Z"); source.FormatRevision = prior;
        }
        else { source.Revision = RevisionKind.Inserted; source.RevisionAuthor = "Run author"; source.RevisionDateXml = "2026-01-02T03:04:05Z"; }
        var row = RevisionList.Enumerate(f.Document).Single(entry => ReferenceEquals(entry.Run, source));
        (accept ? RevisionResolutionCoordinator.Accept(f.Bus, f.Document, row) : RevisionResolutionCoordinator.Reject(f.Bus, f.Document, row)).Should().BeTrue();
        AssertAfter(); f.Bus.Undo().Should().BeTrue(); f.First.Runs.Should().ContainSingle().Which.Should().BeSameAs(source);
        if (formatting) source.FormatRevision.Should().BeSameAs(prior); else source.Revision.Should().Be(RevisionKind.Inserted);
        f.Bus.Redo().Should().BeTrue(); AssertAfter();
        void AssertAfter()
        {
            if (formatting) { f.First.Runs.Should().ContainSingle().Which.Should().BeSameAs(source); source.Formatting.Bold.Should().Be(accept); source.FormatRevision.Should().BeNull(); }
            else { f.First.Runs.Count.Should().Be(accept ? 1 : 0); if (accept) source.Revision.Should().Be(RevisionKind.None); }
            f.OtherRun.Revision.Should().Be(RevisionKind.Inserted); f.OtherRun.RevisionAuthor.Should().Be("Other author"); f.Drawing.Text.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void WholeGroupedReviewPreservesWordUnsupportedNestedTextboxRevisions(bool accept)
    {
        var f = Create(nested: true); var preserved = new Paragraph("PRESERVED")
        { MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Preserved author" };
        var unsupported = new Shape(ShapeKind.TextBox, 20, 20); unsupported.TextParagraphs.Add(preserved); var carrier = Run.FromShape(unsupported);
        f.First.Runs.Add(carrier);
        (accept ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document) : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document)).Should().BeTrue();
        preserved.MarkRevision.Should().Be(RevisionKind.Inserted); preserved.MarkRevisionAuthor.Should().Be("Preserved author");
        preserved.PlainText.Should().Be("PRESERVED"); carrier.Shape.Should().BeSameAs(unsupported);
        unsupported.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(preserved);
        f.Bus.Undo().Should().BeTrue(); f.First.Runs.Should().Contain(carrier); preserved.MarkRevision.Should().Be(RevisionKind.Inserted);
        f.Bus.Redo().Should().BeTrue(); preserved.MarkRevision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void AForeignEqualRunAfterGroupedSettlementCannotBeOverwrittenByUndo()
    {
        var f = Create(nested: false); var row = RevisionList.Enumerate(f.Document).Single(entry => ReferenceEquals(entry.Paragraph, f.First));
        RevisionResolutionCoordinator.Accept(f.Bus, f.Document, row).Should().BeTrue(); f.Shape.TextParagraphs.Should().ContainSingle();
        var foreign = new Run("AB"); f.Second.Runs[0] = foreign; f.Bus.RecordExternalMutation();
        Action undo = () => f.Bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Second); f.Second.Runs[0].Should().BeSameAs(foreign);
        f.Second.PlainText.Should().Be("ABCD"); f.OtherRun.Revision.Should().Be(RevisionKind.Inserted); f.Bus.CanUndo.Should().BeTrue();
    }

    private static Fixture Create(bool nested)
    {
        var first = new Paragraph("AB") { MarkRevision = RevisionKind.Deleted, MarkRevisionAuthor = "Mark author", MarkRevisionDateXml = "2026-01-02T03:04:05Z" };
        var second = new Paragraph("CD"); var shape = new Shape(ShapeKind.TextBox, 120, 60); shape.TextParagraphs.AddRange([first, second]);
        var other = new Run("OTHER") { Revision = RevisionKind.Inserted, RevisionAuthor = "Other author" };
        var sibling = new Shape(ShapeKind.TextBox, 60, 30); var siblingParagraph = new Paragraph(); siblingParagraph.Runs.Add(other); sibling.TextParagraphs.Add(siblingParagraph);
        var group = new DrawingGroup { WidthPt = 220, HeightPt = 80 }; group.Children.AddRange([shape, sibling]); group.ChildOffsets.AddRange([(0, 0), (140, 0)]);
        var root = group;
        if (nested)
        {
            root = new DrawingGroup { WidthPt = 260, HeightPt = 100 }; root.Children.AddRange([group, new Shape(ShapeKind.Rectangle, 10, 10)]);
            root.ChildOffsets.AddRange([(0, 0), (240, 0)]);
        }
        root.IsValid.Should().BeTrue(); group.IsValid.Should().BeTrue();
        var drawing = Run.FromDrawingGroup(root); var anchor = new Paragraph(); anchor.Runs.Add(drawing);
        var document = new TextDocument(); var body = new Paragraph("BODY"); document.Blocks.Add(body); document.Header = new HeaderFooter { Paragraphs = { anchor } };
        return new(document, new DocumentCommandBus(new Context(document)), shape, first, second, other, drawing, anchor, body, root);
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Bus, Shape Shape, Paragraph First, Paragraph Second,
        Run OtherRun, Run Drawing, Paragraph Anchor, Paragraph Body, DrawingGroup Root);
}
