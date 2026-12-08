namespace FreeW.Core.Model.Tests;

/// <summary>Ordinary public review APIs must reach textbox paragraph marks without synthetic BODY addresses.</summary>
public sealed class ShapeParagraphMarkReviewTests
{
    private const string Author = "Fixture reviewer";
    private const string Date = "2026-01-02T03:04:05Z";

    [Theory]
    [InlineData(false, false, RevisionKind.Inserted)]
    [InlineData(false, false, RevisionKind.Deleted)]
    [InlineData(false, true, RevisionKind.Inserted)]
    [InlineData(false, true, RevisionKind.Deleted)]
    [InlineData(true, false, RevisionKind.Inserted)]
    [InlineData(true, false, RevisionKind.Deleted)]
    [InlineData(true, true, RevisionKind.Inserted)]
    [InlineData(true, true, RevisionKind.Deleted)]
    public void TextboxParagraphMarkEnumerationUsesTheActualLeafParagraph(bool header, bool grouped, RevisionKind kind)
    {
        var f = Create(header, grouped, kind); var before = f.Bus.GetCommittedState();
        var entry = RevisionList.Enumerate(f.Document).Should().ContainSingle(
            "the only pending change is the exact textbox paragraph mark").Which;
        entry.Paragraph.Should().BeSameAs(f.First); entry.Run.Should().BeNull();
        entry.Target.Should().Be(RevisionEntryTarget.ParagraphMark);
        entry.Kind.Should().Be(kind == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion);
        entry.Author.Should().Be(Author); entry.DateXml.Should().Be(Date); entry.Text.Should().Be(FormattingMarks.Pilcrow.ToString());
        AssertOriginal(f, kind); AssertUnrelated(f);
        f.Bus.GetCommittedState().Should().Be(before); f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false, RevisionKind.Inserted, true)]
    [InlineData(false, false, RevisionKind.Inserted, false)]
    [InlineData(false, false, RevisionKind.Deleted, true)]
    [InlineData(false, false, RevisionKind.Deleted, false)]
    [InlineData(false, true, RevisionKind.Inserted, true)]
    [InlineData(false, true, RevisionKind.Inserted, false)]
    [InlineData(false, true, RevisionKind.Deleted, true)]
    [InlineData(false, true, RevisionKind.Deleted, false)]
    [InlineData(true, false, RevisionKind.Inserted, true)]
    [InlineData(true, false, RevisionKind.Inserted, false)]
    [InlineData(true, false, RevisionKind.Deleted, true)]
    [InlineData(true, false, RevisionKind.Deleted, false)]
    [InlineData(true, true, RevisionKind.Inserted, true)]
    [InlineData(true, true, RevisionKind.Inserted, false)]
    [InlineData(true, true, RevisionKind.Deleted, true)]
    [InlineData(true, true, RevisionKind.Deleted, false)]
    public void WholeDocumentTextboxMarkSettlementHasRealUndoRedo(bool header, bool grouped, RevisionKind kind, bool accept)
    {
        var f = Create(header, grouped, kind); var before = f.Bus.GetCommittedState();
        AssertOriginal(f, kind); AssertUnrelated(f);
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = f.Bus.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var changed = 0; f.Bus.Changed += () => changed++;
        // Deliberately independent of the enumeration test. A false result can expose the
        // coordinator's HasRevisions/HasResolvable gate before its real resolution command.
        var resolved = accept ? RevisionResolutionCoordinator.AcceptAll(f.Bus, f.Document)
            : RevisionResolutionCoordinator.RejectAll(f.Bus, f.Document);
        resolved.Should().BeTrue("the public whole-document review route must settle the textbox mark");
        AssertResolved(f, kind, accept); AssertUnrelated(f);
        var acceptedIdentity = f.Bus.GetCommittedState().Identity; acceptedIdentity.Should().NotBe(before.Identity);
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse(); changed.Should().Be(1);
        transitions.Should().ContainSingle(); faults.Should().BeEmpty();
        f.Bus.Undo().Should().BeTrue(); AssertOriginal(f, kind); AssertUnrelated(f);
        f.Bus.GetCommittedState().Identity.Should().Be(before.Identity); f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
        f.Bus.Redo().Should().BeTrue(); AssertResolved(f, kind, accept); AssertUnrelated(f);
        f.Bus.GetCommittedState().Identity.Should().Be(acceptedIdentity); f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
        changed.Should().Be(3); transitions.Should().HaveCount(3); faults.Should().BeEmpty();
    }

    private static void AssertOriginal(Fixture f, RevisionKind kind)
    {
        f.Shape.TextParagraphs.Should().Equal(f.First, f.Second);
        f.First.Runs.Should().ContainSingle().Which.Should().BeSameAs(f.FirstRun);
        f.Second.Runs.Should().ContainSingle().Which.Should().BeSameAs(f.SecondRun);
        f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD");
        f.First.MarkRevision.Should().Be(kind); f.First.MarkRevisionAuthor.Should().Be(Author); f.First.MarkRevisionDateXml.Should().Be(Date);
        f.Second.MarkRevision.Should().Be(RevisionKind.None); f.Second.MarkRevisionAuthor.Should().BeNull(); f.Second.MarkRevisionDateXml.Should().BeNull();
        f.First.StyleId.Should().Be("FirstStyle"); f.Second.StyleId.Should().Be("SecondStyle");
        f.First.Formatting.Alignment.Should().Be(TextAlignment.Right); f.First.Formatting.TabStops.Select(tab => tab.PositionPt).Should().Equal(18d);
        f.Second.Formatting.Alignment.Should().Be(TextAlignment.Center); f.Second.Formatting.TabStops.Select(tab => tab.PositionPt).Should().Equal(36d);
        f.First.MarkFormatting!.FontSizePt.Should().Be(9); f.Second.MarkFormatting!.FontSizePt.Should().Be(12);
        f.First.BookmarkNames.Should().Equal("FirstBookmark"); f.Second.BookmarkNames.Should().Equal("SecondBookmark");
        f.First.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("first", BookmarkBoundaryKind.Start, 0, "FirstBookmark"),
            new BookmarkBoundary("first", BookmarkBoundaryKind.End, 1));
        f.Second.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("second", BookmarkBoundaryKind.Start, 0, "SecondBookmark"),
            new BookmarkBoundary("second", BookmarkBoundaryKind.End, 1));
        AssertRunValues(f);
    }

    private static void AssertResolved(Fixture f, RevisionKind kind, bool accept)
    {
        var merge = kind == RevisionKind.Deleted ? accept : !accept;
        if (merge)
        {
            f.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Second);
            f.Second.Runs.Should().Equal(f.FirstRun, f.SecondRun); f.Second.PlainText.Should().Be("ABCD");
            f.Second.StyleId.Should().Be("SecondStyle"); f.Second.Formatting.Alignment.Should().Be(TextAlignment.Center);
            f.Second.Formatting.TabStops.Select(tab => tab.PositionPt).Should().Equal(36d); f.Second.MarkFormatting!.FontSizePt.Should().Be(12);
            f.Second.BookmarkNames.Should().Equal("FirstBookmark", "SecondBookmark");
            f.Second.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("first", BookmarkBoundaryKind.Start, 0, "FirstBookmark"),
                new BookmarkBoundary("first", BookmarkBoundaryKind.End, 1), new BookmarkBoundary("second", BookmarkBoundaryKind.Start, 1, "SecondBookmark"),
                new BookmarkBoundary("second", BookmarkBoundaryKind.End, 2));
        }
        else
        {
            f.Shape.TextParagraphs.Should().Equal(f.First, f.Second); f.First.PlainText.Should().Be("AB"); f.Second.PlainText.Should().Be("CD");
            f.First.Runs.Should().ContainSingle().Which.Should().BeSameAs(f.FirstRun); f.Second.Runs.Should().ContainSingle().Which.Should().BeSameAs(f.SecondRun);
            f.First.StyleId.Should().Be("FirstStyle"); f.Second.StyleId.Should().Be("SecondStyle");
            f.First.Formatting.Alignment.Should().Be(TextAlignment.Right); f.Second.Formatting.Alignment.Should().Be(TextAlignment.Center);
            f.First.Formatting.TabStops.Select(tab => tab.PositionPt).Should().Equal(18d); f.Second.Formatting.TabStops.Select(tab => tab.PositionPt).Should().Equal(36d);
            f.First.MarkFormatting!.FontSizePt.Should().Be(9); f.Second.MarkFormatting!.FontSizePt.Should().Be(12);
            f.First.BookmarkNames.Should().Equal("FirstBookmark"); f.Second.BookmarkNames.Should().Equal("SecondBookmark");
            f.First.BookmarkBoundaries.Select(marker => marker.RunIndex).Should().Equal(0, 1);
            f.Second.BookmarkBoundaries.Select(marker => marker.RunIndex).Should().Equal(0, 1);
        }
        foreach (var paragraph in f.Shape.TextParagraphs)
        {
            paragraph.MarkRevision.Should().Be(RevisionKind.None); paragraph.MarkRevisionAuthor.Should().BeNull(); paragraph.MarkRevisionDateXml.Should().BeNull();
        }
        AssertRunValues(f); RevisionList.Enumerate(f.Document).Should().BeEmpty(); TrackChanges.HasRevisions(f.Document).Should().BeFalse();
    }

    private static void AssertRunValues(Fixture f)
    {
        f.FirstRun.Text.Should().Be("AB"); f.FirstRun.StyleId.Should().Be("FirstCharacterStyle"); f.FirstRun.Formatting.Bold.Should().BeTrue();
        f.SecondRun.Text.Should().Be("CD"); f.SecondRun.StyleId.Should().Be("SecondCharacterStyle"); f.SecondRun.Formatting.Italic.Should().BeTrue();
        f.FirstRun.Revision.Should().Be(RevisionKind.None); f.SecondRun.Revision.Should().Be(RevisionKind.None);
    }

    private static void AssertUnrelated(Fixture f)
    {
        f.Document.Blocks.Should().Equal(f.BodyBlocks); f.Document.Header!.Paragraphs.Should().Equal(f.HeaderParagraphs);
        f.Document.Footer!.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Footer);
        f.BodyBefore.PlainText.Should().Be("BODY BEFORE"); f.BodyAfter.PlainText.Should().Be("BODY AFTER");
        f.HeaderBefore.PlainText.Should().Be("HEADER BEFORE"); f.HeaderAfter.PlainText.Should().Be("HEADER AFTER"); f.Footer.PlainText.Should().Be("FOOTER UNRELATED");
        f.Anchor.Runs.Should().Equal(f.AnchorLiteral, f.DrawingRun); f.AnchorLiteral.Text.Should().Be("ANCHOR LITERAL");
        // A direct drawing's compatibility text mirrors its actual story; a group carrier has no
        // such textbox cache. Review must not leave the former stale or invent the latter.
        f.DrawingRun.Text.Should().Be(f.Group is null ? f.Shape.PlainText : string.Empty);
        f.Shape.WidthPt.Should().Be(120); f.Shape.HeightPt.Should().Be(60); f.Shape.FillColorHex.Should().Be("#70AD47");
        if (f.Group is { } group)
        {
            f.DrawingRun.DrawingGroup.Should().BeSameAs(group); f.DrawingRun.Shape.Should().BeNull();
            group.Children.Should().Equal(f.Shape, f.Sibling!); group.ChildOffsets.Should().Equal((0d, 0d), (140d, 0d));
            f.Sibling!.WidthPt.Should().Be(20); f.Sibling.HeightPt.Should().Be(20);
        }
        else { f.DrawingRun.Shape.Should().BeSameAs(f.Shape); f.DrawingRun.DrawingGroup.Should().BeNull(); }
    }

    private static Fixture Create(bool header, bool grouped, RevisionKind kind)
    {
        var firstRun = new Run("AB", new RunFormatting { Bold = true }) { StyleId = "FirstCharacterStyle" };
        var secondRun = new Run("CD", new RunFormatting { Italic = true }) { StyleId = "SecondCharacterStyle" };
        var first = new Paragraph { StyleId = "FirstStyle", Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Right, TabStops = [new(18)] },
            MarkRevision = kind, MarkRevisionAuthor = Author, MarkRevisionDateXml = Date, MarkFormatting = new RunFormatting { FontSizePt = 9 } };
        var second = new Paragraph { StyleId = "SecondStyle", Formatting = ParagraphFormatting.Default with { Alignment = TextAlignment.Center, TabStops = [new(36)] },
            MarkFormatting = new RunFormatting { FontSizePt = 12 } };
        first.Runs.Add(firstRun); second.Runs.Add(secondRun);
        first.BookmarkNames.Add("FirstBookmark"); second.BookmarkNames.Add("SecondBookmark");
        first.BookmarkBoundaries.AddRange([new("first", BookmarkBoundaryKind.Start, 0, "FirstBookmark"), new("first", BookmarkBoundaryKind.End, 1)]);
        second.BookmarkBoundaries.AddRange([new("second", BookmarkBoundaryKind.Start, 0, "SecondBookmark"), new("second", BookmarkBoundaryKind.End, 1)]);
        var shape = new Shape(ShapeKind.TextBox, 120, 60) { FillColorHex = "#70AD47" }; shape.TextParagraphs.AddRange([first, second]);
        DrawingGroup? group = null; Shape? sibling = null;
        if (grouped)
        {
            sibling = new Shape(ShapeKind.Rectangle, 20, 20); group = new DrawingGroup { WidthPt = 180, HeightPt = 60 };
            group.Children.AddRange([shape, sibling]); group.ChildOffsets.AddRange([(0, 0), (140, 0)]);
            group.IsValid.Should().BeTrue("the grouped fixture has two real drawing children");
        }
        var drawing = grouped ? Run.FromDrawingGroup(group!) : Run.FromShape(shape);
        var literal = new Run("ANCHOR LITERAL"); var anchor = new Paragraph(); anchor.Runs.AddRange([literal, drawing]);
        var bodyBefore = new Paragraph("BODY BEFORE"); var bodyAfter = new Paragraph("BODY AFTER");
        var headerBefore = new Paragraph("HEADER BEFORE"); var headerAfter = new Paragraph("HEADER AFTER"); var footer = new Paragraph("FOOTER UNRELATED");
        var document = new TextDocument(); document.Blocks.Add(bodyBefore); if (!header) document.Blocks.Add(anchor); document.Blocks.Add(bodyAfter);
        document.Header = new HeaderFooter(); document.Header.Paragraphs.Add(headerBefore); if (header) document.Header.Paragraphs.Add(anchor); document.Header.Paragraphs.Add(headerAfter);
        document.Footer = new HeaderFooter { Paragraphs = { footer } };
        return new(document, new DocumentCommandBus(new Context(document)), shape, first, second, firstRun, secondRun,
            anchor, literal, drawing, group, sibling, bodyBefore, bodyAfter, headerBefore, headerAfter, footer,
            document.Blocks.ToArray(), document.Header.Paragraphs.ToArray());
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Bus, Shape Shape, Paragraph First, Paragraph Second,
        Run FirstRun, Run SecondRun, Paragraph Anchor, Run AnchorLiteral, Run DrawingRun, DrawingGroup? Group, Shape? Sibling,
        Paragraph BodyBefore, Paragraph BodyAfter, Paragraph HeaderBefore, Paragraph HeaderAfter, Paragraph Footer,
        Block[] BodyBlocks, Paragraph[] HeaderParagraphs);
}
