using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class AccessibleTextSelectionPlannerTests
{
    [Fact]
    public void AddSpan_ExtendsAcrossParagraphSeparatorsWithoutCrossingTablesOrGaps()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("first"));
        document.Blocks.Add(new Paragraph("second"));
        document.Blocks.Add(new Paragraph("third"));
        document.Blocks.Add(new Table());
        document.Blocks.Add(new Paragraph("last"));
        var current = new AccessibleBodyTextSpan(new(0, 5), new(0, 2));
        var extended = AccessibleTextSelectionPlanner.AddSpan(document, current, new(1, 0, 6));
        extended.Should().Be(new AccessibleBodyTextSpan(new(1, 6), new(0, 2)));
        AccessibleTextSelectionPlanner.AddSpan(document, extended!, new(2, 0, 5))
            .Should().Be(new AccessibleBodyTextSpan(new(2, 5), new(0, 2)));
        AccessibleTextSelectionPlanner.AddSpan(document, current, new(1, 1, 6)).Should().BeNull();
        AccessibleTextSelectionPlanner.AddSpan(document, current, new(4, 0, 4)).Should().BeNull();
    }

    [Fact]
    public void Body_elements_map_to_authored_offsets_without_list_labels()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Alpha "));
        paragraph.Runs.Add(new Run("beta"));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var tree = DocumentAccessibilityNodePlanner.Build(document);
        var node = tree.Children.Single();
        var run = node.SemanticChildren.Single(child => child.Value == "beta");

        AccessibleTextSelectionPlanner.ForNode(document, node)
            .Should().Be(new AccessibleBodyTextSelection(0, 0, 10));
        AccessibleTextSelectionPlanner.ForNode(document, run)
            .Should().Be(new AccessibleBodyTextSelection(0, 6, 10));
        AccessibleTextSelectionPlanner.ForNode(document, run with { TextStart = 0 }).Should().BeNull();
        AccessibleTextSelectionPlanner.ForNode(document, run with { StoryKind = DocumentAccessibilityStoryKind.Header })
            .Should().BeNull();
        AccessibleTextSelectionPlanner.ForNode(document, run with { RowIndex = 0 }).Should().BeNull();
    }

    [Fact]
    public void Selection_extension_preserves_direction_and_rejects_gaps_or_other_blocks()
    {
        var current = new AccessibleBodyTextSelection(2, 8, 4);
        AccessibleTextSelectionPlanner.IsSameRange(current, new(2, 4, 8)).Should().BeTrue();
        AccessibleTextSelectionPlanner.Add(current, new(2, 8, 12)).Should()
            .Be(new AccessibleBodyTextSelection(2, 12, 4));
        AccessibleTextSelectionPlanner.Add(current, new(2, 9, 12)).Should().BeNull();
        AccessibleTextSelectionPlanner.Add(current, new(3, 0, 2)).Should().BeNull();
        AccessibleTextSelectionPlanner.IsSameRange(new(2, 4, 4), new(2, 4, 4)).Should().BeFalse();
    }
}
