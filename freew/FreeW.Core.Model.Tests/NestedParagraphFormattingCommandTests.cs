using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class NestedParagraphFormattingCommandTests
{
    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public void FormattingPreservesRawPayloadAndUsesOneOwnerHistory(string surface)
    {
        var (document, source, target) = Create(surface);
        var bus = new DocumentCommandBus(new Context(document));
        var raw = Raw(source); var original = Snapshot(document); var runs = source.Runs.ToArray();
        bus.Execute(new SourceBoundParagraphFormattingCommand(target,
            source.Formatting with { Alignment = TextAlignment.Center, SpaceBeforePt = 14 }));
        source.Formatting.Alignment.Should().Be(TextAlignment.Center);
        source.Formatting.SpaceBeforePt.Should().Be(14);
        var after = Snapshot(document); after.Should().NotBe(original);
        Raw(source).Should().Be(raw);
        bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(original);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        Raw(source).Should().Be(raw);
        source.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public void EqualDataContainerReplacementPreservingParagraphRefusesApplyUndoAndRedo(string surface)
    {
        var (document, source, target) = Create(surface);
        var bus = new DocumentCommandBus(new Context(document));
        var command = new SourceBoundParagraphFormattingCommand(target, source.Formatting with { SpaceBeforePt = 14 });
        var originalContainer = Container(document, surface); var before = Snapshot(document);
        ReplaceContainer(document, surface, source);
        target.IsCurrent.Should().BeFalse();
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); bus.CanUndo.Should().BeFalse();
        RestoreContainer(document, surface, originalContainer);
        bus.Execute(command); var after = Snapshot(document);
        ReplaceContainer(document, surface, source);
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(after); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        RestoreContainer(document, surface, originalContainer); bus.Undo().Should().BeTrue();
        ReplaceContainer(document, surface, source);
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        RestoreContainer(document, surface, originalContainer); bus.Redo().Should().BeTrue();
        Snapshot(document).Should().Be(after);
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("footer")]
    public void LateLockPreflightsTheWholeCompositeBeforeSiblingOrResourceWrites(string surface)
    {
        var (document, source, target) = Create(surface);
        var body = (Paragraph)document.Blocks[0];
        var command = new CompositeDocumentCommand("Paragraph pair", new IDocumentCommand[]
        {
            new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats),
            new SourceBoundParagraphFormattingCommand(document, 0, body, body.Formatting with { KeepWithNext = true }),
            new SourceBoundParagraphFormattingCommand(target, source.Formatting with { SpaceBeforePt = 14 }),
        });
        source.Runs[0].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var before = Snapshot(document); var bus = new DocumentCommandBus(new Context(document));
        target.CanFormat.Should().BeFalse();
        Action apply = () => bus.Execute(command); apply.Should().Throw<InvalidOperationException>();
        Snapshot(document).Should().Be(before); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void CellAddressIncludesRowCellAndStructuralControlOwners()
    {
        var (document, source, target) = Create("cell");
        var table = (Table)document.Blocks[1]; var row = table.Rows[0]; var cell = row.Cells[0];
        var replacement = Table.Create(1, 1).Rows[0]; replacement.Cells.Clear(); replacement.Cells.Add(cell);
        table.Rows[0] = replacement; target.IsCurrent.Should().BeFalse(); table.Rows[0] = row;
        var replacementCell = new TableCell(); replacementCell.Paragraphs.Add(source);
        row.Cells[0] = replacementCell; target.IsCurrent.Should().BeFalse(); row.Cells[0] = cell;
        row.RowContentControl = new(new ContentControl(ContentControlKind.RichText));
        target.IsCurrent.Should().BeFalse(); row.RowContentControl = null;
        cell.CellContentControl = new(new ContentControl(ContentControlKind.RichText));
        target.IsCurrent.Should().BeFalse(); cell.CellContentControl = null;
        target.IsCurrent.Should().BeTrue();
        row.RowContentControl = new(new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked));
        ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source).CanFormat.Should().BeFalse();
    }

    [Fact]
    public void OrderedHeaderAddressIncludesTheRealTableCellPathAndRefusesForeignParagraphs()
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); var source = table.Rows[0].Cells[0].Paragraphs[0];
        source.Runs.Add(new Run("nested source"));
        document.Header = HeaderFooter.FromOrderedBlocks([table]);
        var target = ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, 0, 0, source);
        var row = table.Rows[0]; var original = row.Cells[0];
        var replacement = new TableCell(); replacement.Paragraphs.Add(source);
        row.Cells[0] = replacement; target.IsCurrent.Should().BeFalse(); row.Cells[0] = original;
        target.IsCurrent.Should().BeTrue();
        Action foreign = () => ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, 0, 0, new Paragraph("foreign"));
        foreign.Should().Throw<InvalidOperationException>();
        var lockedTable = Table.Create(1, 1);
        var lockedSource = lockedTable.Rows[0].Cells[0].Paragraphs[0];
        lockedTable.Rows[0].RowContentControl = new(new ContentControl(ContentControlKind.RichText,
            LockMode: ContentControlLockMode.ContentLocked));
        document.Header = HeaderFooter.FromOrderedBlocks([lockedTable]);
        ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, 0, 0, lockedSource).CanFormat.Should().BeFalse();
    }

    private static (TextDocument Document, Paragraph Source, ParagraphFormattingTarget Target) Create(string surface)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("unrelated body"));
        var source = new Paragraph { StyleId = "SourceStyle", MarkFormatting = RunFormatting.Default with { FontSizePt = 8 },
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number, ListMarkerText = "%1)", SpaceBeforePt = 3 } };
        source.Runs.Add(new Run(string.Empty) { NoteReferenceMark = NoteReferenceMarkKind.Footnote, StyleId = "Marker" });
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run("literal", RunFormatting.Default with { Bold = true }));
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks.Add(table);
            return (document, source, ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source));
        }
        var story = new HeaderFooter { Paragraphs = { source } };
        if (surface == "header") document.Header = story; else document.Footer = story;
        return (document, source, ParagraphFormattingTarget.ForHeaderFooter(document, 0, true, surface == "header" ? 0 : 1, 0, source));
    }
    private static object Container(TextDocument document, string surface) => surface == "cell" ? document.Blocks[1]
        : surface == "header" ? document.Header! : document.Footer!;
    private static void ReplaceContainer(TextDocument document, string surface, Paragraph source)
    {
        if (surface == "cell")
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(source); document.Blocks[1] = table;
        }
        else RestoreContainer(document, surface, new HeaderFooter { Paragraphs = { source } });
    }
    private static void RestoreContainer(TextDocument document, string surface, object owner)
    {
        if (surface == "cell") document.Blocks[1] = (Table)owner;
        else if (surface == "header") document.Header = (HeaderFooter)owner; else document.Footer = (HeaderFooter)owner;
    }
    private static string Raw(Paragraph paragraph) => JsonSerializer.Serialize(new
        { paragraph.MarkFormatting, paragraph.StyleId, Runs = paragraph.Runs.ToArray() });
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { Blocks = document.Blocks.Cast<object>().ToArray(), document.Header, document.Footer,
            document.MultiLevelList.NumberFormats, document.MultiLevelList.LevelTexts });
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
