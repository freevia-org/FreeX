namespace FreeW.Core.Model.Tests;

public sealed class NoteLiteralCommandPlanTests
{
    private const string Cache = "cached-source";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LiteralFormattingPreservesDeepOwnersAtomicPrefixAndOwnerUndoRedo(bool footnote)
    {
        var f = Create(footnote); var paragraph = f.Paragraph; var address = f.Story.ParagraphAddress(paragraph);
        var originalMark = paragraph.Runs[0].Formatting; var originalField = paragraph.Runs[1].Formatting;
        var originalLiteral = paragraph.Runs[2].Formatting; var originalParagraphMark = paragraph.MarkFormatting;
        var plan = NoteEditorPlanner.FormatLiteral(address, Cache.Length, paragraph.PlainText.Length, format => format with { Bold = true });
        plan.Should().NotBeNull(); plan!.IsAvailable.Should().BeTrue(); plan.Execute(f.View, "format literal");
        AssertSource(f, Cache + "literal"); paragraph.Runs.Single(run => run.Text == "literal").Formatting.Should().Be(originalLiteral with { Bold = true });
        paragraph.Runs[0].Formatting.Should().Be(originalMark); paragraph.Runs[1].Formatting.Should().Be(originalField);
        paragraph.MarkFormatting.Should().Be(originalParagraphMark);
        f.Owner.Undo(); AssertSource(f, Cache + "literal"); paragraph.Runs.Last().Formatting.Should().Be(originalLiteral); f.Owner.CanUndo.Should().BeFalse();
        f.Owner.Redo(); AssertSource(f, Cache + "literal"); paragraph.Runs.Last().Formatting.Bold.Should().BeTrue();
        paragraph.Runs[0].Formatting.Should().Be(originalMark); paragraph.Runs[1].Formatting.Should().Be(originalField);
        paragraph.MarkFormatting.Should().Be(originalParagraphMark);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RichLiteralFragmentsKeepDistinctFormatsAndDoNotAliasTheCallerPayload(bool footnote)
    {
        var f = Create(footnote); var paragraph = f.Paragraph; var run = paragraph.Runs[2];
        var first = new RunFormatting { Bold = true, ColorHex = "#205080" }; var second = new RunFormatting { Italic = true, FontSizePt = 18 };
        var fragments = new[] { new NoteLiteralFragment("FIRST", first), new NoteLiteralFragment("second", second) };
        var plan = NoteEditorPlanner.LiteralRuns(f.Story.ParagraphAddress(paragraph), new(run, 2, 0), new(run, 2, run.Text.Length), fragments)!;
        fragments[0] = new("foreign", RunFormatting.Default); // The prepared payload must already be detached.
        plan.Execute(f.View, "rich literal"); AssertPasted();
        f.Owner.Undo(); AssertSource(f, Cache + "literal"); f.Owner.CanUndo.Should().BeFalse();
        f.Owner.Redo(); AssertPasted(); fragments[0].Text.Should().Be("foreign");

        void AssertPasted()
        {
            AssertSource(f, Cache + "FIRSTsecond");
            paragraph.Runs.Single(item => item.Text == "FIRST").Formatting.Should().Be(first);
            paragraph.Runs.Single(item => item.Text == "second").Formatting.Should().Be(second);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedFormatOrRichPasteRefusesALateContentLockBeforeOrdinaryResourceWrites(bool paste)
    {
        var f = Create(true); var command = Prepare(f, paste)!; var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        f.Paragraph.Runs[2].Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        Action apply = () => f.Owner.Execute(new CompositeDocumentCommand("late lock", [Resource(), command]));
        apply.Should().Throw<InvalidOperationException>(); f.Paragraph.PlainText.Should().Be(Cache + "literal");
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Owner.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparedFormatOrRichPasteCannotFollowTheSameParagraphIntoAReplacementAncestor(bool paste)
    {
        var f = Create(false); var command = Prepare(f, paste)!; var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        var replacement = (Table)DocumentModelCloner.CloneBlock(f.Inner, RevisionClonePolicy.Preserve);
        replacement.Rows.Clear(); replacement.Rows.AddRange(f.Inner.Rows);
        f.OuterCell.NestedTables[0] = replacement;
        Action apply = () => f.Owner.Execute(new CompositeDocumentCommand("foreign ancestor", [Resource(), command]));
        apply.Should().Throw<InvalidOperationException>(); f.OuterCell.NestedTables[0].Should().BeSameAs(replacement);
        f.Paragraph.PlainText.Should().Be(Cache + "literal"); f.Document.MultiLevelList.NumberFormats.Should().Equal(formats);
        f.Owner.CanUndo.Should().BeFalse(); f.OuterCell.NestedTables[0] = f.Inner; AssertSource(f, Cache + "literal");
    }

    [Fact]
    public void FormattingRefusesASplitSourceSurrogateButPreservesTheWholeCharacter()
    {
        var f = Create(true); f.Paragraph.Runs[2].Text = "A😀B"; var address = f.Story.ParagraphAddress(f.Paragraph);
        NoteEditorPlanner.FormatLiteral(address, Cache.Length + 1, Cache.Length + 2, format => format with { Bold = true }).Should().BeNull();
        f.Owner.CanUndo.Should().BeFalse(); AssertSource(f, Cache + "A😀B");
        NoteEditorPlanner.FormatLiteral(address, Cache.Length + 1, Cache.Length + 3, format => format with { Bold = true })!
            .Execute(f.View, "format character");
        AssertSource(f, Cache + "A😀B"); f.Paragraph.Runs.Single(run => run.Text == "😀").Formatting.Bold.Should().BeTrue();
        f.Owner.Undo(); AssertSource(f, Cache + "A😀B"); f.Paragraph.Runs.Last().Formatting.Bold.Should().BeFalse();
    }

    private static NoteParagraphRunEditCommand? Prepare(Fixture f, bool paste)
    {
        var p = f.Paragraph; var address = f.Story.ParagraphAddress(p); var run = p.Runs[2];
        return paste ? NoteLiteralEditPlanner.PrepareRichLiteralRuns(address, new(run, 2, 0), new(run, 2, run.Text.Length),
            [new("FIRST", new RunFormatting { Bold = true }), new("second", new RunFormatting { Italic = true })])
            : NoteLiteralEditPlanner.PrepareFormatting(address, Cache.Length, p.PlainText.Length, format => format with { Bold = true });
    }
    private static Fixture Create(bool footnote)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY"));
        var p = new Paragraph { BlockContentControl = new(BlockContentControlKind.Group, Tag: "retained-envelope", LockMode: ContentControlLockMode.ControlLocked), MarkFormatting = new RunFormatting { Italic = true } };
        p.Runs.Add(new Run("") { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        p.Runs.Add(new Run(Cache) { FieldKind = RunFieldKind.PageNumber }); p.Runs.Add(new Run("literal", new RunFormatting { ColorHex = "#206040" }));
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; var inner = Table.Create(1, 1); var target = inner.Rows[0].Cells[0];
        cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0); target.Paragraphs.Clear(); target.Paragraphs.Add(p);
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [outer]);
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, footnote, new Context(projection));
        return new(document, owner, view, NoteStoryOwner.Capture(document, 47, footnote), outer, cell, inner, target, p);
    }
    private static void AssertSource(Fixture f, string text)
    {
        f.Story.Roots.Should().ContainSingle().Which.Should().BeSameAs(f.Outer);
        f.OuterCell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(f.Inner);
        f.Cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph); f.Paragraph.PlainText.Should().Be(text);
        f.Paragraph.Runs.First().NoteReferenceMark.Should().NotBeNull(); f.Paragraph.Runs.First().Text.Should().BeEmpty();
        f.Paragraph.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be(Cache);
        f.Paragraph.BlockContentControl!.Tag.Should().Be("retained-envelope"); f.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY");
    }
    private static IDocumentCommand Resource() => new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Owner, DocumentCommandBus View,
        NoteStoryOwner Story, Table Outer, TableCell OuterCell, Table Inner, TableCell Cell, Paragraph Paragraph);
}
