using System.Text.Json;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceBackwardStoryPlannerTests
{
    [Fact]
    public void EveryStoryUsesReverseCanonicalSourcesIncludingAllSixSlotsNotesCommentAndShape()
    {
        var document = new TextDocument(); var expected = new List<Paragraph>();
        var slots = document.FinalSectionHeadersFooters;
        foreach (var name in new[] { "header", "footer", "firstHeader", "firstFooter", "evenHeader", "evenFooter" })
        {
            var paragraph = new Paragraph(name + " TOKEN"); expected.Add(paragraph);
            var story = HeaderFooter.FromOrderedBlocks([paragraph]);
            switch (name)
            {
                case "header": slots.Header = story; break; case "footer": slots.Footer = story; break;
                case "evenHeader": slots.EvenHeader = story; break; case "evenFooter": slots.EvenFooter = story; break;
                case "firstHeader": slots.FirstHeader = story; break; case "firstFooter": slots.FirstFooter = story; break;
            }
        }
        var foot = new Footnote(7, "foot TOKEN"); var end = new Endnote(9, "end TOKEN");
        document.Footnotes.Add(7, foot); document.Endnotes.Add(9, end); expected.Add(foot.Content[0]); expected.Add(end.Content[0]);
        var comment = new Comment(11); comment.Content.Add(new Paragraph("comment TOKEN")); document.Comments.Add(11, comment); expected.Add(comment.Content[0]);
        var shape = new Shape(ShapeKind.TextBox, 100, 50); var box = new Paragraph("shape TOKEN"); shape.TextParagraphs.Add(box);
        document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(shape) } }); expected.Add(box);
        var before = Snapshot(document); FindReplaceStoryPosition? from = null;
        foreach (var paragraph in expected.AsEnumerable().Reverse())
        {
            var found = FindReplaceStoryPlanner.FindPrevious(document, new("TOKEN", new()), from)!;
            DocumentStories.Resolve(document, found.Address)!.Paragraph.Should().BeSameAs(paragraph);
            found.MatchedText.Should().Be("TOKEN"); from = found.Beginning;
        }
        FindReplaceStoryPlanner.FindPrevious(document, new("TOKEN", new()), from).Should().BeNull();
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BoundBeginningRejectsAnEqualForeignStoryOrNoteSource(bool orderedHeader)
    {
        var paragraph = new Paragraph("TOKEN"); var document = new TextDocument();
        if (orderedHeader) document.Header = HeaderFooter.FromOrderedBlocks([paragraph]);
        else { var note = new Footnote(7); note.Content.Add(paragraph); document.Footnotes.Add(7, note); }
        var match = FindReplaceStoryPlanner.FindNext(document, new("TOKEN", new()))!;
        if (orderedHeader) document.Header = DocumentModelCloner.CloneHeaderFooter(document.Header, RevisionClonePolicy.Preserve);
        else document.Footnotes[7] = DocumentModelCloner.CloneFootnote(document.Footnotes[7], RevisionClonePolicy.Preserve);
        var before = Snapshot(document);
        FindReplaceStoryPlanner.FindPrevious(document, new("TOKEN", new()), match.Beginning).Should().BeNull();
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void BoundBeginningFollowsTheSameOrderedOwnerAfterEarlierSiblingInsertion()
    {
        var target = new Paragraph("target TOKEN"); var story = HeaderFooter.FromOrderedBlocks([target]); var document = new TextDocument { Header = story };
        var match = FindReplaceStoryPlanner.FindNext(document, new("TOKEN", new()))!;
        var earlier = new Paragraph("earlier TOKEN"); story.PrepareSplice(story.RootRange(0, 0), [earlier]).Apply();
        var previous = FindReplaceStoryPlanner.FindPrevious(document, new("TOKEN", new()), match.Beginning)!;
        DocumentStories.Resolve(document, previous.Address)!.Paragraph.Should().BeSameAs(earlier); story.EnsureValidStructure();
    }

    [Fact]
    public void ChangedCriteriaReprojectsTheBoundPhysicalEndpointInsteadOfReusingOldHay()
    {
        var paragraph = new Paragraph(); var field = Run.ComplexFieldRun(" PAGE ", "CACHE"); paragraph.Runs.Add(field); paragraph.Runs.Add(new Run(" x"));
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks([paragraph]) };
        var literal = FindReplaceStoryPlanner.FindNext(document, new("x", new()))!; literal.Start.Should().Be(6);
        var before = Snapshot(document);
        var previousField = FindReplaceStoryPlanner.FindPrevious(document, new("^d", new()), literal.Beginning)!;
        previousField.Should().NotBeNull(); previousField.Start.Should().Be(0); previousField.Length.Should().Be(7);
        DocumentStories.Resolve(document, previousField.Address)!.Paragraph.Should().BeSameAs(paragraph);
        Snapshot(document).Should().Be(before); paragraph.Runs[0].Should().BeSameAs(field);
    }

    [Fact]
    public void DialogReverseWrapRunsFooterThenHeaderThenBodyWithoutRevisitingTheSelection()
    {
        var paragraph = new Paragraph("TOKEN"); var document = new TextDocument { Header = new HeaderFooter("TOKEN"), Footer = new HeaderFooter("TOKEN") };
        document.Blocks.Add(paragraph); var request = new FindReplaceSearchRequest("TOKEN", new());
        var footer = FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0)!.Value;
        footer.HeaderFooterIsFooter.Should().BeTrue();
        var header = FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, resumeHeaderFooterFrom: (true, 0, 0))!.Value;
        header.HeaderFooterIsFooter.Should().BeFalse();
        var body = FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, resumeHeaderFooterFrom: (false, 0, 0))!.Value;
        body.IsInHeaderFooter.Should().BeFalse(); body.Block.Should().Be(0); body.Start.Should().Be(0);
        FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, stage: FindReplaceWalkStage.Body).Should().BeNull();
        FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, stage: FindReplaceWalkStage.WrappedBody)!.Value.Block.Should().Be(0);
    }

    [Fact]
    public void DefaultFooterBreakMarksKeepTheirDescendingNativeRunBoundary()
    {
        var paragraph = new Paragraph("A"); paragraph.Runs.AddRange([Run.PageBreak(), Run.PageBreak()]);
        var document = new TextDocument { Footer = new HeaderFooter() }; document.Footer.Paragraphs.Add(paragraph);
        var request = new FindReplaceSearchRequest("^m", new());
        var last = FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, stage: FindReplaceWalkStage.HeaderFooter)!.Value;
        last.MarkRunIndex.Should().Be(2);
        var first = FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, resumeHeaderFooterFrom: (true, 0, 1), resumeBeforeMarkRun: 2, stage: FindReplaceWalkStage.HeaderFooter)!.Value;
        first.MarkRunIndex.Should().Be(1);
        FindReplaceDialogPlanner.FindPreviousMatch(document, request, 0, 0, resumeHeaderFooterFrom: (true, 0, 1), resumeBeforeMarkRun: 1, stage: FindReplaceWalkStage.HeaderFooter).Should().BeNull();
    }

    [Fact]
    public void ReverseOverlappingStoryMatchRetainsCurrentnessWithoutForwardPartitionRetargeting()
    {
        var paragraph = new Paragraph("ababa"); var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks([paragraph]) };
        var request = new FindReplaceSearchRequest("aba", new()); var found = FindReplaceStoryPlanner.FindPrevious(document, request)!;
        found.Start.Should().Be(2); FindReplaceStoryPlanner.IsCurrent(document, request, found).Should().BeTrue();
        FindReplaceStoryPlanner.FindPrevious(document, request, found.Beginning).Should().BeNull();
        var bounded = FindReplaceStoryPlanner.FindPrevious(document, request, new(found.Address, 3))!;
        bounded.Start.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedCriteriaKeepsTheBeforeSideOfALeadingBreakWithFollowingLiteral(bool backward)
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.PageBreak()); paragraph.Runs.Add(new Run("TOKEN"));
        var document = new TextDocument { Header = HeaderFooter.FromOrderedBlocks([paragraph]) };
        var request = new FindReplaceSearchRequest("^mTOKEN", new());
        var match = backward ? FindReplaceStoryPlanner.FindPrevious(document, request)! : FindReplaceStoryPlanner.FindNext(document, request)!;
        match.Start.Should().Be(0); match.Length.Should().Be(6);
        FindReplaceStoryPlanner.FindPrevious(document, new("^m", new()), match.Beginning).Should().BeNull();
        paragraph.Runs[0].IsPageBreak.Should().BeTrue(); paragraph.PlainText.Should().Be("TOKEN");
    }

    [Theory]
    [InlineData("legacyHeader")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("comment")]
    [InlineData("shape")]
    public void GeneratedBeginningCannotAuthorizeAForeignAttachmentReusingTheSameParagraph(string owner)
    {
        var paragraph = new Paragraph("TOKEN"); var document = new TextDocument();
        Action replace;
        if (owner == "legacyHeader")
        {
            var story = new HeaderFooter(); story.Paragraphs.Add(paragraph); document.Header = story;
            replace = () => { var foreign = new HeaderFooter(); foreign.Paragraphs.Add(paragraph); document.Header = foreign; };
        }
        else if (owner == "footnote")
        {
            var note = new Footnote(7); note.Content.Add(paragraph); document.Footnotes.Add(7, note);
            replace = () => { var foreign = new Footnote(7); foreign.Content.Add(paragraph); document.Footnotes[7] = foreign; };
        }
        else if (owner == "endnote")
        {
            var note = new Endnote(9); note.Content.Add(paragraph); document.Endnotes.Add(9, note);
            replace = () => { var foreign = new Endnote(9); foreign.Content.Add(paragraph); document.Endnotes[9] = foreign; };
        }
        else if (owner == "comment")
        {
            var comment = new Comment(11); comment.Content.Add(paragraph); document.Comments.Add(11, comment);
            replace = () => { var foreign = new Comment(11); foreign.Content.Add(paragraph); document.Comments[11] = foreign; };
        }
        else
        {
            var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.Add(paragraph); var run = Run.FromShape(shape);
            document.Blocks.Add(new Paragraph { Runs = { run } });
            replace = () => { var foreign = new Shape(ShapeKind.TextBox, 100, 50); foreign.TextParagraphs.Add(paragraph); run.Shape = foreign; };
        }
        var request = new FindReplaceSearchRequest("TOKEN", new()); var found = FindReplaceStoryPlanner.FindPrevious(document, request)!;
        found.Should().NotBeNull(); replace(); var before = Snapshot(document);
        FindReplaceStoryPlanner.FindPrevious(document, request, found.Beginning).Should().BeNull();
        FindReplaceStoryPlanner.IsCurrent(document, request, found).Should().BeFalse(); Snapshot(document).Should().Be(before);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), slots = document.Sections.Select(section => section.HeadersFooters).ToArray(),
        document.Footnotes, document.Endnotes, document.Comments });
}
