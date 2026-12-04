namespace FreeW.Core.Model.Tests;

public sealed class NoteLiteralEditorTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void LiteralEditsKeepCanonicalParagraphFieldCacheAndReferenceMarkThroughOwnerHistory(bool footnote, bool cell)
    {
        var f = Create(footnote, cell); var p = f.Paragraph; var field = p.Runs[1]; var marker = p.Runs[0]; var text = p.Runs[2];
        var address = f.Story.ParagraphAddress(p); var point = new NoteTextPoint(text, 2, 1);
        var plan = NoteEditorPlanner.Literal(address, point, point, "X")!; plan.IsAvailable.Should().BeTrue();
        plan.Execute(f.View, "literal edit"); p.PlainText.Should().Be("cached-sourceaXbc");
        f.Aliases.Should().Contain(p); f.Paragraph.Should().BeSameAs(p);
        p.Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
        p.Runs.Count(run => run.NoteReferenceMark is not null).Should().Be(1);
        p.BlockContentControl!.Tag.Should().Be("retained-envelope"); p.MarkFormatting!.Italic.Should().BeTrue();
        f.Owner.Undo(); p.Runs.Select(run => run.Text).Should().Equal(marker.Text, field.Text, text.Text);
        p.Runs[0].NoteReferenceMark.Should().Be(marker.NoteReferenceMark); p.Runs[1].FieldKind.Should().Be(field.FieldKind); f.Owner.Redo(); p.PlainText.Should().Be("cached-sourceaXbc");
        f.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY");
    }

    [Theory]
    [InlineData(ContentControlLockMode.ContentLocked, false)]
    [InlineData(ContentControlLockMode.ControlLocked, true)]
    public void AnEmptyControlUsesTheSameExactPrototypeForAvailabilityAndInsertion(ContentControlLockMode mode, bool allowed)
    {
        var f = Create(true, false); var p = f.Paragraph; p.Runs.Clear();
        var control = new ContentControl(ContentControlKind.RichText, LockMode: mode); var empty = new Run("") { Control = control };
        p.Runs.Add(empty); var point = new NoteTextPoint(empty, 0, 0);
        var plan = NoteEditorPlanner.Literal(f.Story.ParagraphAddress(p), point, point, "typed");
        if (!allowed) { plan.Should().BeNull(); p.Runs.Should().ContainSingle().Which.Should().BeSameAs(empty); return; }
        plan!.Execute(f.View, "control text"); p.PlainText.Should().Be("typed"); p.Runs.Single().Control.Should().BeSameAs(control);
        f.Owner.Undo(); p.Runs.Should().ContainSingle().Which.Control.Should().BeSameAs(control); p.PlainText.Should().BeEmpty(); f.Owner.Redo(); p.PlainText.Should().Be("typed");
    }

    [Fact]
    public void EnterAndBackspaceRetainTheLeftParagraphAndAContentEditableLockedEnvelope()
    {
        var f = Create(true, true); var p = f.Paragraph; var text = p.Runs[2];
        var split = NoteEditorPlanner.Split(f.Story.ParagraphAddress(p), new(text, 2, 1))!;
        split.Execute(f.View, "Enter"); var right = split.CaretParagraph;
        f.Aliases.Should().Equal(p, right); p.PlainText.Should().Be("cached-sourcea"); right.PlainText.Should().Be("bc");
        right.BlockContentControl.Should().BeSameAs(p.BlockContentControl);
        var join = NoteEditorPlanner.Join(f.Story.ParagraphAddress(p), f.Story.ParagraphAddress(right))!;
        join.Execute(f.View, "Backspace"); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(p);
        p.PlainText.Should().Be("cached-sourceabc");
        f.Owner.Undo(); f.Aliases.Should().Equal(p, right); f.Owner.Undo(); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(p);
        f.Owner.Redo(); f.Owner.Redo(); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(p);
        Action remove = () => f.View.Execute(new NoteStoryEditCommand(f.Story.PrepareSplice(f.Story.CellContainer(f.Cell!), 0, 1, [new Paragraph("other")])));
        remove.Should().Throw<InvalidOperationException>("the last envelope may not be deleted");
    }

    [Fact]
    public void MultilinePastePreservesTheOriginalParagraphAndAtomicSourceBeforeTheCaret()
    {
        var f = Create(false, false); var p = f.Paragraph; var text = p.Runs[2];
        var plan = NoteEditorPlanner.PasteLines(f.Story.ParagraphAddress(p), new(text, 2, 1), new(text, 2, 1), ["X", "Y"] )!;
        plan.Execute(f.View, "Paste"); f.Aliases.Select(x => x.PlainText).Should().Equal("cached-sourceaX", "Ybc");
        f.Aliases[0].Should().BeSameAs(p); f.Owner.Undo(); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(p);
        p.PlainText.Should().Be("cached-sourceabc"); f.Owner.Redo(); f.Aliases[1].PlainText.Should().Be("Ybc");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParagraphOnlyCompatibilityReplacementRefusesOrderedNotesBeforeAResourceSibling(bool footnote)
    {
        var f = Create(footnote, true); var roots = f.Story.Roots.ToArray(); var aliases = f.Aliases.ToArray();
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action edit = () => f.Owner.Execute(new CompositeDocumentCommand("unsafe compatibility", [Resource(), new ReplaceNoteContentCommand(47, footnote, [new Paragraph("replacement")])]));
        edit.Should().Throw<InvalidOperationException>(); f.Story.Roots.Should().Equal(roots); f.Aliases.Should().Equal(aliases);
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Owner.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateSameDataRunReplacementOrForeignParentRefusesBeforeAnyResourceChange(bool foreignParent)
    {
        var f = Create(true, false); var p = f.Paragraph; var run = p.Runs[2];
        var command = NoteLiteralEditPlanner.Prepare(f.Story.ParagraphAddress(p), new(run, 2, 1), new(run, 2, 1), "X")!;
        if (foreignParent) f.Document.Blocks.Add(p); else p.Runs[2] = new Run(run.Text, run.Formatting);
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action edit = () => f.Owner.Execute(new CompositeDocumentCommand("stale", [Resource(), command]));
        edit.Should().Throw<InvalidOperationException>(); p.PlainText.Should().Be("cached-sourceabc");
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void UnrelatedLockedRunsDoNotPreventEditingAnEditableControl()
    {
        var f = Create(false, false); var p = f.Paragraph; p.Runs.Clear();
        var editable = new Run("yes") { Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ControlLocked) };
        var locked = new Run("locked") { Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked) };
        p.Runs.Add(editable); p.Runs.Add(locked);
        var plan = NoteEditorPlanner.Literal(f.Story.ParagraphAddress(p), new(editable, 0, 1), new(editable, 0, 1), "X")!;
        plan.Execute(f.View, "editable control"); p.PlainText.Should().Be("yXeslocked");
        p.Runs.Last().Control.Should().BeSameAs(locked.Control); f.Owner.Undo(); p.Runs.Select(run => run.Text).Should().Equal(editable.Text, locked.Text); p.Runs[1].Control.Should().BeSameAs(locked.Control);
    }

    [Fact]
    public void ANewContentLockAfterPlanningRefusesBeforeAnyResourceSibling()
    {
        var f = Create(true, false); var run = f.Paragraph.Runs[2];
        var command = NoteLiteralEditPlanner.Prepare(f.Story.ParagraphAddress(f.Paragraph), new(run, 2, 1), new(run, 2, 1), "X")!;
        run.Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action edit = () => f.Owner.Execute(new CompositeDocumentCommand("late lock", [Resource(), command]));
        edit.Should().Throw<InvalidOperationException>(); f.Paragraph.PlainText.Should().Be("cached-sourceabc");
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Owner.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void AForeignAncestorOfTheNoteEnvelopeAlsoRefusesLiteralPublicationBeforeSiblingWrites()
    {
        var f = Create(true, false); var run = f.Paragraph.Runs[2];
        var command = NoteLiteralEditPlanner.Prepare(f.Story.ParagraphAddress(f.Paragraph), new(run, 2, 1), new(run, 2, 1), "X")!;
        var foreign = new Paragraph("foreign") { BlockContentControl = new(BlockContentControlKind.Group, Parent: f.Paragraph.BlockContentControl) };
        f.Document.Blocks.Add(foreign); var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action edit = () => f.Owner.Execute(new CompositeDocumentCommand("foreign envelope", [Resource(), command]));
        edit.Should().Throw<InvalidOperationException>(); f.Paragraph.PlainText.Should().Be("cached-sourceabc");
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); foreign.PlainText.Should().Be("foreign");
    }

    [Fact]
    public void LiteralHistoryRemainsCompatibleWithAnAcceptedLegacyFormattingCommandThatRebuildsRuns()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY")); var p = new Paragraph("abc");
        var note = new Footnote(47); note.Content.Add(p); document.Footnotes[47] = note;
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, true, new Context(projection));
        var address = NoteStoryOwner.Capture(document, 47, true).ParagraphAddress(p); var run = p.Runs[0];
        NoteEditorPlanner.Literal(address, new(run, 0, 1), new(run, 0, 1), "X")!.Execute(view, "typing");
        view.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
        {
            var rebuilt = paragraph.Runs.Select(item =>
            {
                var clone = RevisionEditPlanner.CloneRunWithText(item, item.Text);
                clone.Formatting = clone.Formatting with { Bold = true };
                return clone;
            }).ToArray();
            paragraph.Runs.Clear(); paragraph.Runs.AddRange(rebuilt);
        }));
        p.Runs.Should().OnlyContain(item => item.Formatting.Bold);
        owner.Undo();
        p.PlainText.Should().Be("aXbc"); p.Runs.Should().OnlyContain(item => !item.Formatting.Bold);
        owner.Undo();
        p.PlainText.Should().Be("abc");
        owner.Redo();
        p.PlainText.Should().Be("aXbc");
        owner.Redo();
        p.Runs.Should().OnlyContain(item => item.Formatting.Bold);
        note.Content.Should().ContainSingle().Which.Should().BeSameAs(p);
    }

    [Fact]
    public void AnAtomicEndOffsetCannotClaimTheOppositeBeforeSide()
    {
        var f = Create(true, false); var field = f.Paragraph.Runs[1]; var address = f.Story.ParagraphAddress(f.Paragraph);
        var invalid = new NoteTextPoint(field, 1, field.Text.Length, AfterAtomic: false);
        NoteLiteralEditPlanner.Prepare(address, invalid, invalid, "X").Should().BeNull();
        f.Paragraph.PlainText.Should().Be("cached-sourceabc"); f.Owner.CanUndo.Should().BeFalse();
    }

    private static Fixture Create(bool footnote, bool inCell)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY")); var p = new Paragraph
        { BlockContentControl = new(BlockContentControlKind.Group, Tag: "retained-envelope", LockMode: ContentControlLockMode.ControlLocked), MarkFormatting = new RunFormatting { Italic = true } };
        p.Runs.Add(new Run("") { NoteReferenceMark = footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote });
        p.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); p.Runs.Add(new Run("abc"));
        TableCell? cell = null; Block root = p;
        if (inCell) { var table = Table.Create(1, 1); cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear(); cell.Paragraphs.Add(p); root = table; }
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [root]); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [root]);
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, footnote, new Context(projection));
        return new(document, owner, view, NoteStoryOwner.Capture(document, 47, footnote), p, cell, footnote);
    }
    private static IDocumentCommand Resource() => new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats);
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Owner, DocumentCommandBus View,
        NoteStoryOwner Story, Paragraph Paragraph, TableCell? Cell, bool Footnote)
    { internal List<Paragraph> Aliases => Footnote ? Document.Footnotes[47].Content : Document.Endnotes[47].Content; }
}
