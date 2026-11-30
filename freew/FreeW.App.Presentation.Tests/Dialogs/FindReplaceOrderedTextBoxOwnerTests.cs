using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

public sealed class FindReplaceOrderedTextBoxOwnerTests
{
    public static IEnumerable<object[]> Moves()
    { foreach (var phase in new[] { "match", "apply", "undo", "redo" }) foreach (var group in new[] { false, true }) yield return [phase, group]; }
    [Theory]
    [MemberData(nameof(Moves))]
    public void EarlierBodyTextBoxCannotRetargetACanonicalHeaderTextBox(string phase, bool grouped)
    {
        var f = OrderedTextBoxFixture.Create(grouped); var match = f.Match();
        FindReplaceStoryReplacement replacement = default;
        if (phase != "match") replacement = FindReplaceStoryPlanner.PlanReplacement(f.Document, match, OrderedTextBoxFixture.Request());
        if (phase is "undo" or "redo") replacement.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        if (phase == "redo") replacement.Command!.Revert(new OrderedTextBoxFixture.Context(f.Document));
        var earlier = Shape.TextBoxWith("earlier", 80, 40);
        f.Document.Blocks.Insert(0, new Paragraph { Runs = { Run.FromShape(earlier) } });
        if (phase == "match") replacement = FindReplaceStoryPlanner.PlanReplacement(f.Document, match, OrderedTextBoxFixture.Request());
        if (phase == "undo") replacement.Command!.Revert(new OrderedTextBoxFixture.Context(f.Document));
        else replacement.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        earlier.PlainText.Should().Be("earlier"); f.Target.PlainText.Should().Be(phase == "undo" ? "cat" : "dog");
        f.Story.EnsureValidStructure();
    }
    public static IEnumerable<object[]> Replacements()
    { foreach (var phase in new[] { "match", "apply", "undo", "redo" }) foreach (var drift in new[] { "host-run", "shape", "group", "row", "cell", "target-wrapper" }) yield return [phase, drift]; }
    [Theory]
    [MemberData(nameof(Replacements))]
    public void EqualValuedReplacementOwnersRefuseStoredTextBoxTargets(string phase, string drift)
    {
        var f = OrderedTextBoxFixture.Create(true);
        if (drift is "row" or "cell") SetStructural(f, drift, OrderedTextBoxFixture.DateControl(ContentControlLockMode.Unlocked));
        if (drift == "target-wrapper") f.Target.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "box");
        var match = f.Match(); FindReplaceStoryReplacement replacement = default;
        if (phase != "match") replacement = FindReplaceStoryPlanner.PlanReplacement(f.Document, match, OrderedTextBoxFixture.Request());
        if (phase is "undo" or "redo") replacement.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        if (phase == "redo") replacement.Command!.Revert(new OrderedTextBoxFixture.Context(f.Document));
        switch (drift)
        {
            case "host-run": f.Host.Runs[0] = Run.FromDrawingGroup(f.Group!); break;
            case "shape": f.Group!.Children[0] = Shape.TextBoxWith(f.Target.PlainText, 80, 40); break;
            case "group": f.HostRun.DrawingGroup = OrderedTextBoxFixture.GroupOf(f.Shape); break;
            case "row": case "cell": SetStructural(f, drift, OrderedTextBoxFixture.DateControl(ContentControlLockMode.Unlocked)); break;
            case "target-wrapper": f.Target.BlockContentControl = new(BlockContentControlKind.RichText, Tag: "box"); break;
        }
        var original = f.Target.PlainText; var accepted = f.Story.OrderedBlocks!.ToArray();
        Action action = () =>
        {
            if (phase == "match") FindReplaceStoryPlanner.PlanReplacement(f.Document, match, OrderedTextBoxFixture.Request());
            else if (phase == "undo") replacement.Command!.Revert(new OrderedTextBoxFixture.Context(f.Document));
            else replacement.Command!.Apply(new OrderedTextBoxFixture.Context(f.Document));
        };
        action.Should().Throw<HeaderFooterIntegrityException>(); f.Target.PlainText.Should().Be(original);
        f.Story.OrderedBlocks.Should().Equal(accepted); f.Story.EnsureValidStructure();
    }
    private static void SetStructural(OrderedTextBoxFixture f, string drift, TableContentControl control)
    {
        var request = drift == "row" ? f.Story.SetRowContentControlRequest(f.Story.ResolveTable(f.Outer), 0, 1, control)
            : f.Story.SetCellContentControlRequest(f.Story.ResolveRow(f.Outer.Rows[0]), 0, 1, control);
        f.Story.PrepareBatch([request]).Apply();
    }
}
