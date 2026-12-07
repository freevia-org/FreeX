namespace FreeW.Core.Model.Tests;

public sealed class NoteNamedStyleCommandTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void LiteralNamedStyleKeepsZeroWidthMarkAndCanonicalUndoRedo(bool footnote, bool ordered)
    {
        var f = Create(footnote, ordered); var marker = f.Source.Runs[0]; var text = f.Source.Runs[1];
        var command = NoteLiteralEditPlanner.PrepareNamedStyle(f.Address, 0, 6, "Strong",
            RunFormatting.Default with { Bold = true, FontSizePt = 20 })!;
        command.Should().NotBeNull(); f.View.Execute(command);
        f.Source.PlainText.Should().Be("target");
        f.Source.Runs[0].NoteReferenceMark.Should().Be(marker.NoteReferenceMark);
        f.Source.Runs[0].StyleId.Should().Be("Marker");
        f.Source.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.StyleId == "Strong"
            && run.Formatting.Bold && run.Formatting.FontSizePt == 20 && run.Formatting.LanguageTag == "en-GB"
            && run.Formatting.CharacterSpacingPt == 0.25);
        f.Owner.Undo().Should().BeTrue(); f.Source.Runs.Should().Equal(marker, text);
        f.Source.Runs[0].Should().BeSameAs(marker); f.Source.Runs[1].Should().BeSameAs(text);
        f.Owner.Redo().Should().BeTrue(); f.Source.Runs.Last().StyleId.Should().Be("Strong");
        ((Paragraph)f.Document.Blocks[0]).PlainText.Should().Be("BODY");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ParagraphNamedStyleChangesOnlyItsCanonicalStyleLink(bool footnote, bool ordered)
    {
        var f = Create(footnote, ordered); var runs = f.Source.Runs.ToArray(); var formatting = f.Source.Formatting;
        f.View.Execute(new NoteParagraphStyleCommand(f.Address, "Quote"));
        f.Source.StyleId.Should().Be("Quote"); f.Source.Formatting.Should().BeSameAs(formatting);
        f.Source.Runs.Zip(runs).Should().OnlyContain(pair => ReferenceEquals(pair.First, pair.Second));
        f.Owner.Undo().Should().BeTrue(); f.Source.StyleId.Should().Be("Original");
        f.Owner.Redo().Should().BeTrue(); f.Source.StyleId.Should().Be("Quote");
        ((Paragraph)f.Document.Blocks[0]).PlainText.Should().Be("BODY");
    }

    [Fact]
    public void CharacterStyleDoesNotBypassLiteralRevisionAtomicOrContentLockFences()
    {
        var f = Create(true, true);
        NoteParagraphRunEditCommand? Plan() => NoteLiteralEditPlanner.PrepareNamedStyle(f.Address, 0, 6,
            "Strong", RunFormatting.Default with { Bold = true });
        f.Document.TrackRevisions = true; Plan().Should().BeNull(); f.Document.TrackRevisions = false;
        f.Source.Runs[1].Revision = RevisionKind.Inserted; Plan().Should().BeNull();
        f.Source.Runs[1].Revision = RevisionKind.None;
        f.Source.Runs[1].FieldKind = RunFieldKind.PageNumber; Plan().Should().BeNull();
        f.Source.Runs[1].FieldKind = RunFieldKind.None;
        f.Source.Runs[1].Control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        Plan().Should().BeNull(); f.Owner.CanUndo.Should().BeFalse(); f.Source.Runs[1].StyleId.Should().BeNull();
    }

    [Fact]
    public void RetiredNoteOrEqualParagraphReplacementCannotInheritAStyleIntent()
    {
        var f = Create(true, false); var command = new NoteParagraphStyleCommand(f.Address, "Quote");
        var replacement = new Paragraph("target") { StyleId = "Original" };
        f.Document.Footnotes[7] = new Footnote(7) { Content = { replacement } };
        Action apply = () => f.View.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Source.StyleId.Should().Be("Original"); replacement.StyleId.Should().Be("Original"); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ParagraphStyleRefusesLateContentLockBeforePublishingHistory()
    {
        var f = Create(false, true); var command = new NoteParagraphStyleCommand(f.Address, "Quote");
        command.IsAvailable.Should().BeTrue();
        f.Source.BlockContentControl = new BlockContentControl(BlockContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        command.IsAvailable.Should().BeFalse();
        Action apply = () => f.View.Execute(command); apply.Should().Throw<InvalidOperationException>();
        f.Source.StyleId.Should().Be("Original"); f.Owner.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoteStylePrimitivesConservativelyRefuseTrackedAndForcedTrackedChanges(bool forced)
    {
        var f = Create(true, true);
        f.Document.TrackRevisions = !forced;
        if (forced) f.Document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
        NoteLiteralEditPlanner.PrepareNamedStyle(f.Address, 0, 6, "Strong", RunFormatting.Default with { Bold = true }).Should().BeNull();
        var paragraph = new NoteParagraphStyleCommand(f.Address, "Quote"); paragraph.IsAvailable.Should().BeFalse();
        Action apply = () => f.View.Execute(paragraph); apply.Should().Throw<InvalidOperationException>();
        f.Source.StyleId.Should().Be("Original"); f.Source.Runs[1].StyleId.Should().BeNull(); f.Owner.CanUndo.Should().BeFalse();
    }

    private sealed record Fixture(TextDocument Document, Paragraph Source, NoteParagraphAddress Address,
        DocumentCommandBus Owner, DocumentCommandBus View);
    private static Fixture Create(bool footnote, bool ordered)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        document.Styles["Original"] = new DocumentStyle { Id = "Original", Name = "Original" };
        document.Styles["Marker"] = new DocumentStyle { Id = "Marker", Name = "Marker", Type = StyleType.Character };
        document.Styles["Strong"] = new DocumentStyle { Id = "Strong", Name = "Strong", Type = StyleType.Character,
            Run = RunFormatting.Default with { Bold = true, FontSizePt = 20 } };
        var source = new Paragraph { StyleId = "Original" };
        source.Runs.Add(new Run("") { StyleId = "Marker", NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        source.Runs.Add(new Run("target", RunFormatting.Default with { LanguageTag = "en-GB", CharacterSpacingPt = 0.25 }));
        Block root = source;
        if (ordered)
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(source);
            root = table;
        }
        if (footnote) document.Footnotes[7] = ordered ? Footnote.FromOrderedBlocks(7, [root]) : new Footnote(7) { Content = { source } };
        else document.Endnotes[7] = ordered ? Endnote.FromOrderedBlocks(7, [root]) : new Endnote(7) { Content = { source } };
        var owner = new DocumentCommandBus(new Context(document)); var projection = new TextDocument(); projection.Blocks.Add(root);
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 7, footnote, new Context(projection));
        return new(document, source, NoteStoryOwner.Capture(document, 7, footnote).ParagraphAddress(source), owner, view);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document => document; }
}
