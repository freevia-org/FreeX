using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedBlockLockTests
{
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }
    public static IEnumerable<object[]> Cases()
    {
        foreach (var owner in new[] { "paragraph", "table", "outer-table" })
        foreach (var mode in new[] { ContentControlLockMode.ContentLocked, ContentControlLockMode.ControlAndContentLocked,
                     ContentControlLockMode.Unlocked, ContentControlLockMode.ControlLocked })
        foreach (var formatOnly in new[] { false, true }) yield return [owner, mode, formatOnly];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void OrderedBlockAncestorsControlTextAndFormattingWithoutRemovingTheirPayload(
        string owner, ContentControlLockMode mode, bool formatOnly)
    {
        var target = new Paragraph("cat"); Block root = target; Block controlled = target;
        if (owner != "paragraph")
        {
            var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs[0] = target;
            root = controlled = inner;
            if (owner == "outer-table")
            {
                var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
                cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
                cell.Paragraphs[0] = new Paragraph("after nested"); root = controlled = outer;
            }
        }
        var control = new BlockContentControl(BlockContentControlKind.RichText,
            Tag: "source-block", Alias: "source", LockMode: mode);
        controlled.BlockContentControl = control;
        var story = HeaderFooter.FromOrderedBlocks([root]);
        var document = new TextDocument { Header = story };
        var request = formatOnly
            ? new FindReplaceReplaceRequest("cat", "", new(), ReplaceFormat: new FindFormat { Bold = true })
            : new FindReplaceReplaceRequest("cat", "dog", new());
        FindReplaceStoryPlanner.FindNext(document, request.ToSearchRequest()).Should().NotBeNull();
        var originalRuns = target.Runs.ToArray(); var commands = new List<IDocumentCommand>();

        var count = FindReplaceStoryPlanner.ReplaceAll(document, request, command =>
        { command.Apply(new Context(document)); commands.Add(command); });

        var locked = mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
        count.Should().Be(locked ? 0 : 1);
        target.PlainText.Should().Be(locked || formatOnly ? "cat" : "dog");
        controlled.BlockContentControl.Should().BeSameAs(control);
        if (locked)
        {
            commands.Should().BeEmpty(); target.Runs.Should().Equal(originalRuns);
            target.Runs.Should().OnlyContain(run => !run.Formatting.Bold);
        }
        else
        {
            commands.Should().ContainSingle();
            target.Runs.Any(run => run.Formatting.Bold).Should().Be(formatOnly);
            commands.Single().Revert(new Context(document));
            target.PlainText.Should().Be("cat"); target.Runs.Should().OnlyContain(run => !run.Formatting.Bold);
            controlled.BlockContentControl.Should().BeSameAs(control);
        }
        story.EnsureValidStructure();
    }
}
