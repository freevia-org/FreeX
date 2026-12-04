namespace FreeW.Core.Model.Tests;

public sealed class RecordedGroupedReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DecoratedQuietScopeInsideAnOuterGroupReplaysCreatedCellOwners(bool rowInsertion)
    {
        var f = InsertAndFormat(rowInsertion, decorated: true);
        f.Bus.Undo().Should().BeTrue(); f.Target.IsCurrent.Should().BeFalse();
        f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Bus.Redo().Should().BeTrue(); f.Target.IsCurrent.Should().BeTrue();
            f.Table.Rows[rowInsertion ? 1 : 0].Should().BeSameAs(f.Row);
            f.Row.Cells[rowInsertion ? 0 : 1].Should().BeSameAs(f.Cell);
            f.Cell.Paragraphs[0].Should().BeSameAs(f.Source);
            f.Source.Formatting.Alignment.Should().Be(TextAlignment.Center);
            f.Bus.Undo().Should().BeTrue(); f.Source.Formatting.Should().Be(f.Before);
        }
        f.Table.RowCount.Should().Be(2); f.Table.Rows.Should().OnlyContain(row => row.Cells.Count == 2);
    }

    [Fact]
    public void PureCellViewsUseTheCanonicalSkippedGridAndSpanNormalization()
    {
        var document = new TextDocument(); var table = Table.Create(1, 2); document.Blocks.Add(table);
        var row = table.Rows[0]; row.GridBefore = 3; row.Cells[0].GridSpan = int.MaxValue;
        var source = row.Cells[1].Paragraphs[0]; var before = source.Formatting;
        var target = ParagraphFormattingTarget.ForCell(document, 0, 0, 3 + TableGridProjection.MaximumGridSpan, 0, source);
        var bus = new DocumentCommandBus(new Context(document)); bus.BeginUndoGroup(); bus.Execute(Resource());
        bus.Execute(new SourceBoundParagraphFormattingCommand(target, before with { Alignment = TextAlignment.Center }));
        bus.CommitUndoGroup("grid formatting"); bus.Undo().Should().BeTrue(); source.Formatting.Should().Be(before);
        bus.Redo().Should().BeTrue(); source.Formatting.Alignment.Should().Be(TextAlignment.Center);
        row.Cells[1].Paragraphs[0].Should().BeSameAs(source); row.GridBefore.Should().Be(3); row.Cells[0].GridSpan.Should().Be(int.MaxValue);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void FormattingThenRemovingItsSourceReplaysAtEachActualStage(int story, bool decorated)
    {
        var f = Story(story); var source = f.ViewDocument.Paragraphs.First(); var before = source.Formatting;
        var target = ParagraphFormattingTarget.ForBody(f.ViewDocument, 0, source);
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        using (var scope = decorated ? f.View.BeginCommandScope() : null)
        {
            f.View.Execute(new SourceBoundParagraphFormattingCommand(target, before with { Alignment = TextAlignment.Center }));
            f.View.Execute(new DeleteParagraphCommand(0));
            if (scope is not null) scope.Commit("decorated edit", command => new Opaque(command));
        }
        f.Owner.Execute(TrailingResource()); f.Owner.CommitUndoGroup("format then remove");
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); Content(f, story).Select(paragraph => paragraph.PlainText).Should().Equal("source", "tail");
            Content(f, story)[0].Should().BeSameAs(source); source.Formatting.Should().Be(before);
            f.Owner.CanUndo.Should().BeFalse(); f.Owner.CanRedo.Should().BeTrue();
            f.Owner.Redo().Should().BeTrue(); Content(f, story).Select(paragraph => paragraph.PlainText).Should().Equal("tail");
            f.Owner.CanUndo.Should().BeTrue(); f.Owner.CanRedo.Should().BeFalse();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void InsertedParagraphIsRestoredBeforeItsSourceBoundFormattingReplays(int story)
    {
        var f = Story(story); var created = new Paragraph("created"); var before = created.Formatting;
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        using (var scope = f.View.BeginCommandScope())
        {
            f.View.Execute(new InsertParagraphCommand(1, created));
            f.View.Execute(new SourceBoundParagraphFormattingCommand(f.ViewDocument, 1, created,
                before with { Alignment = TextAlignment.Center }));
            scope.Commit("inserted note paragraph", command => new Opaque(command));
        }
        f.Owner.Execute(TrailingResource()); f.Owner.CommitUndoGroup("owner group");
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); Content(f, story).Select(paragraph => paragraph.PlainText).Should().Equal("source", "tail");
            created.Formatting.Should().Be(before);
            f.Owner.Redo().Should().BeTrue(); Content(f, story)[1].Should().BeSameAs(created);
            created.Formatting.Alignment.Should().Be(TextAlignment.Center);
        }
    }

    [Theory]
    [InlineData("row")]
    [InlineData("cell")]
    [InlineData("paragraph")]
    public void RetainedNodesCannotAcquireAnotherCanonicalParentInTheOriginalDocumentWhileUndone(string attached)
    {
        var f = InsertAndFormat(rowInsertion: attached == "row", decorated: false); f.Bus.Undo();
        if (attached == "paragraph")
        {
            var note = new Footnote(47); note.Content.Add(f.Source); f.Document.Footnotes[47] = note;
        }
        else
        {
            var other = Table.Create(1, 1);
            if (attached == "row") other.Rows[0] = f.Row; else other.Rows[0].Cells[0] = f.Cell;
            f.Document.Blocks.Add(other);
        }
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var formatting = f.Source.Formatting;
        Action redo = () => f.Bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Source.Formatting.Should().Be(formatting);
        f.Table.RowCount.Should().Be(2); f.Table.Rows.Should().OnlyContain(row => row.Cells.Count == 2);
        f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
    }

    [Theory]
    [InlineData("table", false)]
    [InlineData("table", true)]
    [InlineData("row", false)]
    [InlineData("row", true)]
    [InlineData("cell", false)]
    [InlineData("cell", true)]
    [InlineData("paragraph", false)]
    [InlineData("paragraph", true)]
    [InlineData("wrapper", false)]
    [InlineData("wrapper", true)]
    [InlineData("lock", true)]
    [InlineData("document", false)]
    [InlineData("document", true)]
    public void ForeignOrDetachedOwnersRefuseBeforeTheOrdinaryResourceSibling(string changed, bool redo)
    {
        var f = InsertAndFormat(rowInsertion: true, decorated: false);
        if (redo) f.Bus.Undo().Should().BeTrue();
        switch (changed)
        {
            case "table": f.Document.Blocks[0] = DocumentModelCloner.CloneBlock(f.Table, RevisionClonePolicy.Preserve); break;
            case "row":
                var replacementRow = new TableRow(); replacementRow.Cells.AddRange(f.Table.Rows[0].Cells); f.Table.Rows[0] = replacementRow; break;
            case "cell": f.Table.Rows[0].Cells[0] = new TableCell(string.Empty); break;
            case "paragraph": f.Cell.Paragraphs[0] = DocumentModelCloner.CloneParagraph(f.Source, RevisionClonePolicy.Preserve); break;
            case "wrapper": f.Table.BlockContentControl = new(BlockContentControlKind.Group, Tag: "table"); break;
            case "lock": f.Source.Runs.Add(new Run(string.Empty) { Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked) }); break;
            case "document":
                var replacement = new TextDocument(); replacement.Blocks.Add(DocumentModelCloner.CloneBlock(f.Table, RevisionClonePolicy.Preserve));
                f.Context.Document = replacement; break;
        }
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var formatting = f.Source.Formatting;
        var rows = f.Table.Rows.ToArray(); var changes = 0; f.Bus.Changed += () => changes++;
        var activeDocument = f.Context.Document; var activeFormats = activeDocument.MultiLevelList.NumberFormats.ToArray();
        var intermediateResourceMutation = false;
        f.Context.ObserveRead = () => intermediateResourceMutation |= !activeDocument.MultiLevelList.NumberFormats.SequenceEqual(activeFormats);
        Action replay = () => { if (redo) f.Bus.Redo(); else f.Bus.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Source.Formatting.Should().Be(formatting);
        f.Table.Rows.Should().Equal(rows); changes.Should().Be(0); intermediateResourceMutation.Should().BeFalse();
        activeDocument.MultiLevelList.NumberFormats.Should().Equal(activeFormats);
        f.Bus.CanUndo.Should().Be(!redo); f.Bus.CanRedo.Should().Be(redo);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void SameDataNoteReplacementCannotAcquireTheRecordedGroup(int story, bool redo)
    {
        var f = Story(story); var source = f.ViewDocument.Paragraphs.First();
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        f.View.Execute(new SourceBoundParagraphFormattingCommand(f.ViewDocument, 0, source,
            source.Formatting with { Alignment = TextAlignment.Center }));
        f.Owner.Execute(TrailingResource()); f.Owner.CommitUndoGroup("mixed owner group");
        if (redo) f.Owner.Undo().Should().BeTrue();
        var content = Content(f, story).Select(paragraph => DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve)).ToArray();
        if (story == 1) { var note = new Footnote(47); note.Content.AddRange(content); f.Document.Footnotes[47] = note; }
        else { var note = new Endnote(47); note.Content.AddRange(content); f.Document.Endnotes[47] = note; }
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var formatting = source.Formatting; var changes = 0; f.Owner.Changed += () => changes++;
        Action replay = () => { if (redo) f.Owner.Redo(); else f.Owner.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); source.Formatting.Should().Be(formatting);
        changes.Should().Be(0); f.Owner.CanUndo.Should().Be(!redo); f.Owner.CanRedo.Should().Be(redo);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void CanonicalNoteParagraphReplacementRefusesWithoutRefreshingTheProjection(int story, bool redo)
    {
        var f = Story(story); var source = f.ViewDocument.Paragraphs.First();
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        f.View.Execute(new SourceBoundParagraphFormattingCommand(f.ViewDocument, 0, source,
            source.Formatting with { Alignment = TextAlignment.Center }));
        f.Owner.Execute(TrailingResource()); f.Owner.CommitUndoGroup("note group");
        if (redo) f.Owner.Undo();
        var replacement = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        if (story == 1) f.Document.Footnotes[47].Content[0] = replacement;
        else f.Document.Endnotes[47].Content[0] = replacement;
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action replay = () => { if (redo) f.Owner.Redo(); else f.Owner.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        f.ViewDocument.Blocks[0].Should().BeSameAs(source, "preflight does not mutate the derived projection");
        Content(f, story)[0].Should().BeSameAs(replacement);
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats);
        f.Owner.CanUndo.Should().Be(!redo); f.Owner.CanRedo.Should().Be(redo);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void StrictPublicCompositeStillChecksCanonicalNoteOwnershipWithoutRefreshingIt(int story, bool redo)
    {
        var f = Story(story); var source = f.ViewDocument.Paragraphs.First();
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        f.View.Execute(new CompositeDocumentCommand("public note composite",
            [new SourceBoundParagraphFormattingCommand(f.ViewDocument, 0, source,
                source.Formatting with { Alignment = TextAlignment.Center })]));
        f.Owner.Execute(TrailingResource()); f.Owner.CommitUndoGroup("strict mixed group");
        if (redo) f.Owner.Undo();
        var replacement = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        if (story == 1) f.Document.Footnotes[47].Content[0] = replacement;
        else f.Document.Endnotes[47].Content[0] = replacement;
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var changes = 0; f.Owner.Changed += () => changes++;
        Action replay = () => { if (redo) f.Owner.Redo(); else f.Owner.Undo(); };
        replay.Should().Throw<InvalidOperationException>();
        f.ViewDocument.Blocks[0].Should().BeSameAs(source); Content(f, story)[0].Should().BeSameAs(replacement);
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); changes.Should().Be(0);
        f.Owner.CanUndo.Should().Be(!redo); f.Owner.CanRedo.Should().Be(redo);
    }

    [Fact]
    public void AManualCompositeCannotAdoptDetachedTargetsFromAnAuthenticGroup()
    {
        var f = InsertAndFormat(rowInsertion: true, decorated: false); f.Bus.Undo();
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        var manual = new CompositeDocumentCommand("manual", [Resource(), f.Insert, f.Format]);
        Action execute = () => f.Bus.Execute(manual); execute.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats);
        f.Table.RowCount.Should().Be(2); f.Target.IsCurrent.Should().BeFalse();
        f.Bus.CanUndo.Should().BeFalse(); f.Bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void NormalUndoFailureSurfacesAndCompensatesCompletedSiblingsWithoutLosingItsEntry()
    {
        var document = new TextDocument(); var bus = new DocumentCommandBus(new Context(document)); var child = new ThrowOnUndo();
        bus.Execute(new CompositeDocumentCommand("failure", [child, Resource()]));
        var formats = document.MultiLevelList.NumberFormats.ToArray(); var notifications = 0; bus.Changed += () => notifications++;
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>().WithMessage("undo failure");
        document.MultiLevelList.NumberFormats.Should().Equal(formats); notifications.Should().Be(0);
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        child.Fail = false; bus.Undo().Should().BeTrue(); document.MultiLevelList.NumberFormats.Should().Equal(MultiLevelListFormat.DecimalNumberFormats);
    }

    [Fact]
    public void FailedUndoCompensationIsExplicitAndNeverReportedAsASuccessfulUndo()
    {
        var document = new TextDocument(); var bus = new DocumentCommandBus(new Context(document));
        var compensation = new FailedCompensation();
        bus.Execute(new CompositeDocumentCommand("failure", [new ThrowOnUndo(), compensation]));
        Action undo = () => bus.Undo();
        undo.Should().Throw<AggregateException>().Which.InnerExceptions.Select(exception => exception.Message)
            .Should().Equal("undo failure", "compensation failure");
        bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        document.Blocks.Should().BeEmpty("an arbitrary failing command's incomplete restoration is not claimed atomic");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedAfterCaptureCompensatesTheOriginalMutationAndKeepsHistory(bool compensationFails)
    {
        var document = new TextDocument(); var created = new Paragraph("created");
        var context = new RecordingFaultContext(document, created); var bus = new DocumentCommandBus(context);
        bus.Execute(new InsertParagraphCommand(0, new Paragraph("earlier"))); bus.Undo();
        var notifications = 0; bus.Changed += () => notifications++;
        bus.BeginUndoGroup(); context.Arm(compensationFails);

        Action execute = () => bus.Execute(new InsertParagraphCommand(0, created));
        if (compensationFails)
        {
            execute.Should().Throw<AggregateException>().Which.InnerExceptions.Select(exception => exception.Message)
                .Should().Equal("after-capture failure", "recording compensation failure");
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(created);
        }
        else
        {
            execute.Should().Throw<InvalidOperationException>().WithMessage("after-capture failure");
            document.Blocks.Should().BeEmpty();
        }
        context.ObservedCompletedInsertion.Should().BeTrue();
        context.Faults.Should().Be(compensationFails ? 2 : 1);
        bus.CommitUndoGroup("failed empty group");
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue(); notifications.Should().Be(0);
    }

    private static InsertFixture InsertAndFormat(bool rowInsertion, bool decorated)
    {
        var document = new TextDocument(); var table = Table.Create(2, 2); table.BlockContentControl = new(BlockContentControlKind.Group, Tag: "table"); document.Blocks.Add(table);
        var context = new Context(document); var bus = new DocumentCommandBus(context); bus.BeginUndoGroup(); bus.Execute(Resource());
        IDocumentCommand insert = rowInsertion ? new InsertTableRowCommand(0, 1) : new InsertTableColumnCommand(0, 1);
        SourceBoundParagraphFormattingCommand format; ParagraphFormattingTarget target; TableRow row; TableCell cell; Paragraph source; ParagraphFormatting before;
        using (var scope = decorated ? bus.BeginCommandScope() : null)
        {
            bus.Execute(insert); row = table.Rows[rowInsertion ? 1 : 0]; cell = row.Cells[rowInsertion ? 0 : 1]; source = cell.Paragraphs[0]; before = source.Formatting;
            target = ParagraphFormattingTarget.ForCell(document, 0, rowInsertion ? 1 : 0, rowInsertion ? 0 : 1, 0, source);
            format = new(target, before with { Alignment = TextAlignment.Center }); bus.Execute(format);
            if (scope is not null) scope.Commit("view gesture", command => new Opaque(command));
        }
        bus.Execute(TrailingResource()); bus.CommitUndoGroup("insert and format"); return new(document, context, bus, table, row, cell, source, before, target, insert, format);
    }
    private static StoryFixture Story(int story)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("source")); document.Blocks.Add(new Paragraph("tail"));
        var context = new Context(document); var owner = new DocumentCommandBus(context);
        if (story == 0) return new(document, document, owner, owner);
        var content = new[] { new Paragraph("source"), new Paragraph("tail") };
        if (story == 1) { var note = new Footnote(47); note.Content.AddRange(content); document.Footnotes[47] = note; }
        else { var note = new Endnote(47); note.Content.AddRange(content); document.Endnotes[47] = note; }
        var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, story == 1, new Context(projection));
        return new(document, projection, owner, view);
    }
    private static IReadOnlyList<Paragraph> Content(StoryFixture f, int story) => story == 0 ? f.Document.Paragraphs.ToArray()
        : story == 1 ? f.Document.Footnotes[47].Content : f.Document.Endnotes[47].Content;
    private static IDocumentCommand Resource() => new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats);
    private static IDocumentCommand TrailingResource() => new SetMultiLevelNumberFormatsCommand(Enumerable.Repeat(ListNumberFormat.UpperRoman, MultiLevelListFormat.LevelCount));
    private sealed record InsertFixture(TextDocument Document, Context Context, DocumentCommandBus Bus, Table Table, TableRow Row,
        TableCell Cell, Paragraph Source, ParagraphFormatting Before, ParagraphFormattingTarget Target, IDocumentCommand Insert, SourceBoundParagraphFormattingCommand Format);
    private sealed record StoryFixture(TextDocument Document, TextDocument ViewDocument, DocumentCommandBus Owner, DocumentCommandBus View);
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        private TextDocument _document = document;
        public Action? ObserveRead { get; set; }
        public TextDocument Document { get { ObserveRead?.Invoke(); return _document; } set => _document = value; }
    }
    private sealed class RecordingFaultContext(TextDocument document, Paragraph created) : IDocumentCommandContext
    {
        private int _remainingFaults;
        public int Faults { get; private set; }
        public bool ObservedCompletedInsertion { get; private set; }
        public void Arm(bool compensationFails) => _remainingFaults = compensationFails ? 2 : 1;
        public TextDocument Document
        {
            get
            {
                // InsertParagraph.Apply reads Document before inserting and does not read it
                // afterward. Presence therefore faults recording after that child returned.
                if (_remainingFaults > 0 && document.Blocks.Contains(created))
                {
                    ObservedCompletedInsertion = true; _remainingFaults--; Faults++;
                    throw new InvalidOperationException(Faults == 1 ? "after-capture failure" : "recording compensation failure");
                }
                return document;
            }
        }
    }
    private sealed class Opaque(IDocumentCommand source) : IDocumentCommand
    {
        public string Label => source.Label;
        public void Apply(IDocumentCommandContext context) => source.Apply(context);
        public void Revert(IDocumentCommandContext context) => source.Revert(context);
    }
    private sealed class FailedCompensation : IDocumentCommand
    {
        private readonly Paragraph _source = new("source");
        private int _applies;
        public string Label => "failed compensation";
        public void Apply(IDocumentCommandContext context)
        {
            if (++_applies > 1) throw new InvalidOperationException("compensation failure");
            context.Document.Blocks.Add(_source);
        }
        public void Revert(IDocumentCommandContext context) => context.Document.Blocks.Remove(_source);
    }
    private sealed class ThrowOnUndo : IDocumentCommand
    {
        public bool Fail { get; set; } = true;
        public string Label => "throw on undo";
        public void Apply(IDocumentCommandContext context) { }
        public void Revert(IDocumentCommandContext context) { if (Fail) throw new InvalidOperationException("undo failure"); }
    }
}
