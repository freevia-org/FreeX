using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Dialogs;

internal sealed record OrderedTextBoxFixture(TextDocument Document, HeaderFooter Story, Paragraph Target,
    Paragraph Host, Run HostRun, Shape Shape, DrawingGroup? Group, Table Inner, Table Outer)
{
    internal sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; } = document; }
    internal static OrderedTextBoxFixture Create(bool grouped, string text = "cat")
    {
        var target = new Paragraph(text); var shape = Shape.TextBoxWith(text, 80, 40);
        shape.TextParagraphs.Clear(); shape.TextParagraphs.Add(target);
        var group = grouped ? GroupOf(shape) : null;
        var run = grouped ? Run.FromDrawingGroup(group!) : Run.FromShape(shape);
        var host = new Paragraph(); host.Runs.Add(run);
        var inner = Table.Create(1, 1); inner.Rows[0].Cells[0].Paragraphs[0] = host;
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
        cell.Paragraphs[0] = new Paragraph("after nested");
        var story = HeaderFooter.FromOrderedBlocks([outer]);
        var document = new TextDocument { Header = story }; document.Blocks.Add(new Paragraph("Body"));
        if (group is not null) group.IsValid.Should().BeTrue(); story.EnsureValidStructure();
        return new(document, story, target, host, run, shape, group, inner, outer);
    }
    internal static DrawingGroup GroupOf(Shape shape)
    {
        var group = new DrawingGroup { WidthPt = 120, HeightPt = 40 };
        group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Rectangle, 20, 20)); group.ChildOffsets.Add((90, 0));
        return group;
    }
    internal static TableContentControl DateControl(ContentControlLockMode mode) => new(new ContentControl(
        ContentControlKind.DatePicker, Tag: "source-date", DateFormat: "yyyy-MM-dd", LockMode: mode,
        DateMetadata: new("2026-01-02T00:00:00Z", "gregorian", "en-US", "dateTime")));
    internal object Assign(string owner, ContentControlLockMode mode)
    {
        var block = new BlockContentControl(BlockContentControlKind.RichText, Tag: "source-block", LockMode: mode);
        var control = DateControl(mode);
        switch (owner)
        {
            case "table": Inner.BlockContentControl = block; return block;
            case "outer-table": Outer.BlockContentControl = block; return block;
            case "row": Inner.Rows[0].RowContentControl = control; return control;
            case "cell": Inner.Rows[0].Cells[0].CellContentControl = control; return control;
            case "outer-row": Outer.Rows[0].RowContentControl = control; return control;
            case "outer-cell": Outer.Rows[0].Cells[0].CellContentControl = control; return control;
            case "host-paragraph": Host.BlockContentControl = block; return block;
            case "host-control": HostRun.Control = control.Properties; return control.Properties;
            case "box-paragraph": Target.BlockContentControl = block; return block;
            default: throw new ArgumentOutOfRangeException(nameof(owner));
        }
    }
    internal FindReplaceStoryMatch Match() => FindReplaceStoryPlanner.FindNext(Document,
        Request().ToSearchRequest(), new FindReplaceStoryPosition(new StoryParagraphAddress(DocumentStoryKind.TextBox, 0), 0))!;
    internal static FindReplaceReplaceRequest Request(bool format = false) => format
        ? new("cat", "", new(), ReplaceFormat: new FindFormat { Bold = true }) : new("cat", "dog", new());
}
