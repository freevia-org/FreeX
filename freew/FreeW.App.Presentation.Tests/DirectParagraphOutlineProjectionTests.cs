using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DirectParagraphOutlineProjectionTests
{
    [Fact]
    public void CollapseUsesNamedStyleAndDirectBodyOverrideInsteadOfStyleStringsAlone()
    {
        var d = Document(); var state = new OutlineCollapseState();
        state.Collapse(d, 1).Should().BeFalse("an explicit body paragraph is not a heading despite its custom style");
        state.Collapse(d, 0).Should().BeTrue();
        state.BuildHiddenBlockIndices(d).Should().BeEquivalentTo([1]);
        ((Paragraph)d.Blocks[0]).Formatting = ((Paragraph)d.Blocks[0]).Formatting with { OutlineLevel = 9 };
        state.BuildHiddenBlockIndices(d).Should().BeEmpty(); state.Count.Should().Be(0);
    }

    [Fact]
    public void DocumentContextMenuEnablesOutlineActionsOnlyForActualHeadingParagraph()
    {
        var d = Document(); var heading = FreeWContextMenuPlanner.BuildOutline(d, 0, false);
        heading.Items.Single(i => i.CommandId?.Value == FreeWContextMenuPlanner.OutlineCollapse).IsEnabled.Should().BeTrue();
        heading.Items.Single(i => i.CommandId?.Value == FreeWContextMenuPlanner.OutlineMoveDown).IsEnabled.Should().BeTrue();
        var body = FreeWContextMenuPlanner.BuildOutline(d, 1, false);
        body.Items.Where(i => i.CommandId.HasValue).Should().OnlyContain(i => !i.IsEnabled);
    }

    [Fact]
    public void AccessibilityUsesTheSameDocumentAwareLevelsWithoutRenamingStyles()
    {
        var d = Document(); ((Paragraph)d.Blocks[2]).Formatting = ParagraphFormatting.Default with { OutlineLevel = 3 };
        var nodes = DocumentAccessibilityNodePlanner.Build(d).Children;
        nodes.Select(n => n.Kind).Should().Equal(DocumentAccessibilityNodeKind.Heading, DocumentAccessibilityNodeKind.Paragraph, DocumentAccessibilityNodeKind.Heading);
        nodes.Select(n => n.HeadingLevel).Should().Equal(2, -1, 4);
        d.Blocks.OfType<Paragraph>().Should().OnlyContain(p => p.StyleId == "Custom");
    }

    private static TextDocument Document()
    {
        var d = new TextDocument(); d.Styles.Add("Custom", new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1 });
        d.Blocks.Add(new Paragraph("first") { StyleId = "Custom" });
        d.Blocks.Add(new Paragraph("body") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = 9 } });
        d.Blocks.Add(new Paragraph("second") { StyleId = "Custom" }); return d;
    }
}
