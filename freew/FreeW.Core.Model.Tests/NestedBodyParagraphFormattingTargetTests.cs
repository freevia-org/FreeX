namespace FreeW.Core.Model.Tests;

public sealed class NestedBodyParagraphFormattingTargetTests
{
    [Fact]
    public void FormattingUsesTheExactNestedParagraphAndRetainsItThroughHistory()
    {
        var f = Create(); var target = Target(f); var before = f.Source.Formatting;
        var bus = new DocumentCommandBus(new Context(f.Document));
        bus.Execute(new SourceBoundParagraphFormattingCommand(target, before with { Alignment = TextAlignment.Center }));
        f.Source.Formatting.Alignment.Should().Be(TextAlignment.Center);
        f.Parent.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before", "after");
        bus.Undo().Should().BeTrue(); f.Source.Formatting.Should().Be(before);
        bus.Redo().Should().BeTrue(); target.IsCurrent.Should().BeTrue();
        f.Nested.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(f.Source);
        f.Source.Formatting.Alignment.Should().Be(TextAlignment.Center);
    }

    [Theory]
    [InlineData("row")]
    [InlineData("cell")]
    [InlineData("table")]
    [InlineData("offset")]
    [InlineData("paragraph")]
    [InlineData("wrapper")]
    public void ChangedAncestorRefusesBeforeTheResourceSibling(string changed)
    {
        var f = Create(); var target = Target(f); var before = f.Source.Formatting;
        var command = Edit(f.Document, target);
        switch (changed)
        {
            case "row": var row = new TableRow(); row.Cells.Add(f.Parent); f.Outer.Rows[0] = row; break;
            case "cell":
                var cell = new TableCell("before"); cell.Paragraphs.Add(new Paragraph("after"));
                cell.NestedTables.Add(f.Nested); cell.NestedTableParagraphOffsets.Add(1); f.Outer.Rows[0].Cells[0] = cell; break;
            case "table":
                var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested"));
                f.Parent.NestedTables[0] = table; break;
            case "offset": f.Parent.NestedTableParagraphOffsets[0] = 0; break;
            case "paragraph": f.Parent.Paragraphs[0] = DocumentModelCloner.CloneParagraph(f.Parent.Paragraphs[0], RevisionClonePolicy.Preserve); break;
            case "wrapper": f.Outer.BlockContentControl = new(BlockContentControlKind.Group, Tag: "outer"); break;
        }
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var bus = new DocumentCommandBus(new Context(f.Document));
        Action execute = () => bus.Execute(command); execute.Should().Throw<InvalidOperationException>();
        target.IsCurrent.Should().BeFalse(); f.Source.Formatting.Should().Be(before);
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("table")]
    [InlineData("row")]
    [InlineData("cell")]
    public void LockedAncestorIsNotAnEditableNestedTarget(string locked)
    {
        var f = Create();
        if (locked == "table") f.Outer.BlockContentControl = new(BlockContentControlKind.Group, LockMode: ContentControlLockMode.ContentLocked);
        if (locked == "row") f.Outer.Rows[0].RowContentControl = new(new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        if (locked == "cell") f.Parent.CellContentControl = new(new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        var target = Target(f); target.IsCurrent.Should().BeTrue(); target.CanFormat.Should().BeFalse();
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var bus = new DocumentCommandBus(new Context(f.Document));
        Action execute = () => bus.Execute(Edit(f.Document, target)); execute.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); bus.CanUndo.Should().BeFalse();
    }

    private static CompositeDocumentCommand Edit(TextDocument document, ParagraphFormattingTarget target) => new("nested edit",
        [new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats),
            new SourceBoundParagraphFormattingCommand(target, target.Paragraph.Formatting with { Alignment = TextAlignment.Center })]);
    private static ParagraphFormattingTarget Target(Fixture f) => ParagraphFormattingTarget.ForCellPath(
        f.Document, 0, [(0, 0, 0)], 0, 0, 0, f.Source);
    private static Fixture Create()
    {
        var document = new TextDocument(); var outer = Table.Create(1, 1); outer.BlockContentControl = new(BlockContentControlKind.Group, Tag: "outer");
        var parent = outer.Rows[0].Cells[0]; parent.Paragraphs[0].Runs.Add(new Run("before")); parent.Paragraphs.Add(new Paragraph("after"));
        var nested = Table.Create(1, 1); var source = nested.Rows[0].Cells[0].Paragraphs[0]; source.Runs.Add(new Run("nested"));
        parent.NestedTables.Add(nested); parent.NestedTableParagraphOffsets.Add(1); document.Blocks.Add(outer);
        return new(document, outer, parent, nested, source);
    }
    private sealed record Fixture(TextDocument Document, Table Outer, TableCell Parent, Table Nested, Paragraph Source);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
