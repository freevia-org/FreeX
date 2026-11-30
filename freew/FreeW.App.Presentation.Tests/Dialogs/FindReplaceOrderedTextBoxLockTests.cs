using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedTextBoxLockTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var owner in new[] { "table", "outer-table", "row", "cell", "outer-row", "outer-cell", "host-paragraph", "host-control", "box-paragraph" })
        foreach (var mode in new[] { ContentControlLockMode.ContentLocked, ContentControlLockMode.ControlLocked })
        foreach (var format in new[] { false, true })
        foreach (var grouped in new[] { false, true }) yield return [owner, mode, format, grouped];
    }
    [Theory]
    [MemberData(nameof(Cases))]
    public void CanonicalHostAncestorsControlTextBoxTextAndFormatEdits(
        string owner, ContentControlLockMode mode, bool format, bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped); var roots = f.Story.OrderedBlocks!.ToArray();
        var control = f.Assign(owner, mode);
        // Structural assignments are made before canonical acceptance, not by mutating an accepted graph.
        var accepted = HeaderFooter.FromOrderedBlocks(roots);
        f.Document.Header = accepted;
        f = f with { Story = accepted };
        var match = f.Match(); match.Should().NotBeNull();
        var request = OrderedTextBoxFixture.Request(format); var runs = f.Target.Runs.ToArray();
        var commands = new List<IDocumentCommand>();
        var count = FindReplaceStoryPlanner.ReplaceAll(f.Document, request, command =>
        { command.Apply(new OrderedTextBoxFixture.Context(f.Document)); commands.Add(command); });
        var locked = mode == ContentControlLockMode.ContentLocked;
        count.Should().Be(locked ? 0 : 1); f.Target.PlainText.Should().Be(locked || format ? "cat" : "dog");
        if (locked)
        { commands.Should().BeEmpty(); f.Target.Runs.Should().Equal(runs); f.Target.Runs.Should().OnlyContain(r => !r.Formatting.Bold); }
        else
        {
            commands.Should().ContainSingle(); f.Target.Runs.Any(r => r.Formatting.Bold).Should().Be(format);
            commands.Single().Revert(new OrderedTextBoxFixture.Context(f.Document));
            f.Target.PlainText.Should().Be("cat"); f.Target.Runs.Should().OnlyContain(r => !r.Formatting.Bold);
        }
        if (control is TableContentControl date)
        { date.Properties.DateFormat.Should().Be("yyyy-MM-dd"); date.Properties.DateMetadata!.FullDate.Should().Be("2026-01-02T00:00:00Z"); }
        f.Story.EnsureValidStructure();
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedBodyTextBoxRemainsEditableBesideALockedCanonicalHeader(bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped, "fixed"); var roots = f.Story.OrderedBlocks!.ToArray();
        f.Outer.BlockContentControl = new(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Document.Header = HeaderFooter.FromOrderedBlocks(roots);
        var body = Shape.TextBoxWith("cat", 80, 40); f.Document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(body) } });
        var commands = new List<IDocumentCommand>();
        FindReplaceStoryPlanner.ReplaceAll(f.Document, OrderedTextBoxFixture.Request(), command =>
        { command.Apply(new OrderedTextBoxFixture.Context(f.Document)); commands.Add(command); }).Should().Be(1);
        body.PlainText.Should().Be("dog"); f.Target.PlainText.Should().Be("fixed");
        commands.Single().Revert(new OrderedTextBoxFixture.Context(f.Document)); body.PlainText.Should().Be("cat");
    }
}
