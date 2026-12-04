namespace FreeW.Core.Model.Tests;

public sealed class OrderedNotePublicationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedRootsAndNestedCellSplicesPublishExactNodesBeforeNotifications(bool footnote)
    {
        var f = Create(footnote); var before = new Paragraph("before"); var after = new Paragraph("after");
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; var original = cell.Paragraphs[0];
        var nested = Table.Create(1, 1); var nestedCell = nested.Rows[0].Cells[0];
        original.Runs.Add(new Run("raw") { FieldKind = RunFieldKind.PageNumber });
        var rawRun = original.Runs[0]; original.StyleId = "authored-style";
        original.MarkFormatting = new RunFormatting { Bold = true };
        f.View.Execute(Splice(f, 0, 0, [before, table, after]));
        var observations = 0;
        f.Owner.Changed += () => { AssertGraph(f); observations++; };
        f.View.Execute(new NoteStoryEditCommand(f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(cell), 0, 0, [nested])));
        var created = new Paragraph("new nested paragraph");
        f.View.Execute(new NoteStoryEditCommand(f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(nestedCell), 0, 1, [created])));
        f.NoteOwner.Roots.Should().Equal(before, table, after);
        f.Aliases.Should().Equal(before, created, original, after);
        cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(nested);
        cell.NestedTableParagraphOffsets.Should().Equal(0);
        f.Owner.Undo(); nestedCell.Paragraphs[0].Should().NotBeSameAs(created);
        f.View.Redo(); nestedCell.Paragraphs[0].Should().BeSameAs(created);
        original.Runs[0].Should().BeSameAs(rawRun); rawRun.Text.Should().Be("raw");
        original.StyleId.Should().Be("authored-style"); original.MarkFormatting!.Bold.Should().BeTrue();
        observations.Should().Be(4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstTablePromotionIsReversibleAndDoesNotInventALeadingParagraph(bool footnote)
    {
        var f = Create(footnote); f.IsOrdered.Should().BeFalse();
        var placeholder = f.Projection.Blocks.Single(); var table = Table.Create(1, 1);
        f.View.Execute(Splice(f, 0, 0, [table]));
        var story = f.Story; f.IsOrdered.Should().BeTrue();
        f.Projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(table.Rows[0].Cells[0].Paragraphs[0]);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.View.Undo().Should().BeTrue(); f.IsOrdered.Should().BeFalse(); f.Aliases.Should().BeEmpty();
            f.Projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(placeholder);
            f.Owner.Redo().Should().BeTrue(); f.Story.Should().BeSameAs(story);
            f.NoteOwner.Roots.Should().ContainSingle().Which.Should().BeSameAs(table); AssertGraph(f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstAuthoredParagraphMaterializesOnlyOnEditAndUndoRestoresTrueEmptiness(bool footnote)
    {
        var f = Create(footnote); var placeholder = f.Projection.Blocks.Single(); var source = new Paragraph("first");
        f.Aliases.Should().BeEmpty(); f.IsOrdered.Should().BeFalse();
        f.View.Execute(Splice(f, 0, 0, [source]));
        f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(source); f.IsOrdered.Should().BeFalse();
        f.Owner.Undo(); f.Aliases.Should().BeEmpty(); f.Projection.Blocks[0].Should().BeSameAs(placeholder);
        f.Owner.Redo(); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstTablePromotionKeepsLegacyParagraphsAndReferenceMarkPolicyOnReplay(bool footnote)
    {
        var f = Create(footnote); var first = new Paragraph("legacy");
        if (footnote) f.Document.Footnotes[47].HasAutomaticReferenceMark = false;
        else f.Document.Endnotes[47].HasAutomaticReferenceMark = false;
        f.View.Execute(Splice(f, 0, 0, [first])); var table = Table.Create(1, 1);
        f.View.Execute(Splice(f, 1, 0, [table]));
        f.NoteOwner.Roots.Should().Equal(first, table); f.Aliases[0].Should().BeSameAs(first);
        f.Owner.Undo(); f.IsOrdered.Should().BeFalse(); f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(first);
        f.Owner.Redo(); f.NoteOwner.Roots.Should().Equal(first, table); AssertGraph(f);
        (footnote ? f.Document.Footnotes[47].HasAutomaticReferenceMark : f.Document.Endnotes[47].HasAutomaticReferenceMark).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitlyOrderedEmptyNoteRestoresItsOriginalModeAndDerivedPlaceholder(bool footnote)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body trap"));
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, []);
        else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, []);
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, footnote, new Context(projection));
        var f = new Fixture(document, owner, view, projection, NoteStoryOwner.Capture(document, 47, footnote), footnote);
        var story = f.Story; var placeholder = projection.Blocks.Single();
        view.Execute(Splice(f, 0, 0, [new Paragraph("authored")])); owner.Undo();
        f.Story.Should().BeSameAs(story); f.Aliases.Should().BeEmpty(); f.NoteOwner.Roots.Should().BeEmpty();
        projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(placeholder);
        owner.Redo(); f.Aliases.Single().PlainText.Should().Be("authored"); AssertGraph(f);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GenuineGroupedPromotionThenCellFormattingReplaysWithOneOwnerHistory(bool footnote, bool decorated)
    {
        var f = Create(footnote); var table = Table.Create(1, 1); var source = table.Rows[0].Cells[0].Paragraphs[0];
        var before = source.Formatting;
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource());
        using (var scope = decorated ? f.View.BeginCommandScope() : null)
        {
            f.View.Execute(Splice(f, 0, 0, [table]));
            f.View.Execute(new SourceBoundParagraphFormattingCommand(ParagraphFormattingTarget.ForCell(f.Projection, 0, 0, 0, 0, source),
                before with { Alignment = TextAlignment.Center }));
            scope?.Commit("typed note gesture", command => new Decoration(command));
        }
        f.Owner.CommitUndoGroup("resource and note");
        for (var cycle = 0; cycle < 2; cycle++)
        {
            f.Owner.Undo().Should().BeTrue(); f.Aliases.Should().BeEmpty(); f.IsOrdered.Should().BeFalse();
            source.Formatting.Should().Be(before); f.Owner.CanUndo.Should().BeFalse();
            f.View.Redo().Should().BeTrue(); f.Projection.Blocks[0].Should().BeSameAs(table);
            source.Formatting.Alignment.Should().Be(TextAlignment.Center); AssertGraph(f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupedFormattingThenTypedRemovalRestoresTheOriginalSourceBeforeUndoFormatting(bool footnote)
    {
        var f = Create(footnote); var source = new Paragraph("source"); var tail = new Paragraph("tail");
        f.View.Execute(Splice(f, 0, 0, [source, Table.Create(1, 1), tail]));
        var before = source.Formatting;
        f.Owner.BeginUndoGroup();
        f.View.Execute(new SourceBoundParagraphFormattingCommand(f.Projection, 0, source, before with { Alignment = TextAlignment.Right }));
        f.View.Execute(new NoteStoryEditCommand(f.NoteOwner.PrepareBatch([f.NoteOwner.ParagraphAddress(source).Replace([])])));
        f.Owner.CommitUndoGroup("format then remove");
        f.Owner.Undo(); f.NoteOwner.Roots[0].Should().BeSameAs(source); source.Formatting.Should().Be(before);
        f.Owner.Redo(); f.NoteOwner.Roots.Should().NotContain(source); AssertGraph(f);
    }

    [Theory]
    [InlineData("note")]
    [InlineData("alias")]
    [InlineData("table")]
    [InlineData("cell")]
    [InlineData("wrapper")]
    public void StaleCanonicalOwnershipRefusesBeforeAnOrdinaryCompositeResourcePrefix(string stale)
    {
        var f = Populated(); var table = (Table)f.NoteOwner.Roots[0]; var cell = table.Rows[0].Cells[0];
        var replacement = new Paragraph("replacement");
        var command = new NoteStoryEditCommand(f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(cell), 0, 1, [replacement]));
        if (stale == "note") f.Document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        if (stale == "alias") f.Aliases[0] = new Paragraph("same-data");
        if (stale == "table") table.Rows[0] = new TableRow { Cells = { Table.Create(1, 1).Rows[0].Cells[0] } };
        if (stale == "cell") table.Rows[0].Cells[0] = Table.Create(1, 1).Rows[0].Cells[0];
        if (stale == "wrapper") table.BlockContentControl = new(BlockContentControlKind.Group, Tag: "replacement");
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var changes = 0; f.Owner.Changed += () => changes++;
        Action execute = () => f.Owner.Execute(new CompositeDocumentCommand("stale", [Resource(), command]));
        execute.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); changes.Should().Be(0);
        cell.Paragraphs.Should().NotContain(replacement);
    }

    [Theory]
    [InlineData("body")]
    [InlineData("note")]
    [InlineData("nested-cell")]
    public void ForeignOrDuplicateParentsAreRejectedAtPreparationWithoutChangingAnyAlias(string foreign)
    {
        var f = Populated(); var paragraph = new Paragraph("foreign");
        if (foreign == "body") f.Document.Blocks.Add(paragraph);
        if (foreign == "note") { var end = new Endnote(48); end.Content.Add(paragraph); f.Document.Endnotes[48] = end; }
        if (foreign == "nested-cell") paragraph = f.Aliases.Single();
        var beforeRoots = f.NoteOwner.Roots.ToArray(); var beforeAliases = f.Aliases.ToArray();
        var beforeBody = f.Document.Blocks.ToArray();
        var beforeBodyText = f.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).ToArray();
        Action prepare = () => f.NoteOwner.PrepareSplice(f.NoteOwner.RootContainer(), 1, 0, [paragraph]);
        prepare.Should().Throw<InvalidOperationException>();
        f.NoteOwner.Roots.Should().Equal(beforeRoots); f.Aliases.Should().Equal(beforeAliases);
        f.Document.Blocks.Should().Equal(beforeBody);
        f.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal(beforeBodyText); AssertGraph(f);
    }

    [Fact]
    public void DuplicateWrapperEnvelopeAcrossCellsIsRejectedBeforeLiveWrites()
    {
        var f = Create(true); var table = Table.Create(1, 1); var source = table.Rows[0].Cells[0].Paragraphs[0];
        var wrapper = new BlockContentControl(BlockContentControlKind.Group, Tag: "same-envelope");
        // Construct a valid source envelope before adopting it into the canonical story.
        source.BlockContentControl = wrapper;
        f.View.Execute(Splice(f, 0, 0, [table]));
        var other = Table.Create(1, 1); other.Rows[0].Cells[0].Paragraphs[0].BlockContentControl = wrapper;
        Action prepare = () => f.NoteOwner.PrepareSplice(f.NoteOwner.RootContainer(), 1, 0, [other]);
        prepare.Should().Throw<InvalidOperationException>(); f.NoteOwner.Roots.Should().ContainSingle(); AssertGraph(f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateAncestorLockRefusesBeforeAResourceSiblingAndDoesNotBlockUnrelatedRoot(bool row)
    {
        var f = Populated(); var table = (Table)f.NoteOwner.Roots[0]; var cell = table.Rows[0].Cells[0];
        var command = new NoteStoryEditCommand(f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(cell), 0, 1, [new Paragraph("new")]));
        var properties = new ContentControl(ContentControlKind.RichText) { LockMode = ContentControlLockMode.ContentLocked };
        if (row) table.Rows[0].RowContentControl = new(properties); else cell.CellContentControl = new(properties);
        // A metadata owner replacement is also stale; neither path may touch the resource prefix.
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action execute = () => f.Owner.Execute(new CompositeDocumentCommand("locked", [Resource(), command]));
        execute.Should().Throw<InvalidOperationException>(); f.Document.MultiLevelList.NumberFormats.Should().Equal(formats);
        // New preparation sees the locked table as an unrelated root: appending outside it is allowed.
        var tail = new Paragraph("outside");
        // The accepted structure fences control replacement; re-adopt through a separate valid note.
        var clean = Footnote.FromOrderedBlocks(49, [table]); f.Document.Footnotes.Remove(47); f.Document.Footnotes[49] = clean;
        var owner = NoteStoryOwner.Capture(f.Document, 49, true);
        f.Owner.Execute(new NoteStoryEditCommand(owner.PrepareSplice(owner.RootContainer(), 1, 0, [tail])));
        owner.Roots.Should().Equal(table, tail);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrepresentedOrderedCommandsRefuseBeforeTheirCallbackOrAnExistingRedoIsLost(bool tableCreator)
    {
        var f = Populated(); var tail = new Paragraph("tail"); f.View.Execute(Splice(f, 1, 0, [tail])); f.Owner.Undo();
        var unknown = new MutatingUnknown(); var before = f.Aliases.Select(p => p.PlainText).ToArray();
        Action execute = () => f.View.Execute(tableCreator ? new InsertTableRowCommand(0, 1) : unknown);
        execute.Should().Throw<InvalidOperationException>(); unknown.Calls.Should().Be(0);
        f.Aliases.Select(p => p.PlainText).Should().Equal(before); f.Owner.CanRedo.Should().BeTrue(); AssertGraph(f);
    }

    [Fact]
    public void PreparedCellSpliceCannotRemoveItsFinalParagraphAndForeignOwnerCannotUseIt()
    {
        var f = Populated(); var cell = ((Table)f.NoteOwner.Roots[0]).Rows[0].Cells[0];
        Action invalid = () => f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(cell), 0, 1, []);
        invalid.Should().Throw<InvalidOperationException>(); AssertGraph(f);
        var other = Create(false); var command = Splice(f, 1, 0, [new Paragraph("tail")]);
        Action wrong = () => other.View.Execute(command); wrong.Should().Throw<InvalidOperationException>();
        other.Aliases.Should().BeEmpty(); AssertGraph(f);
    }

    [Theory]
    [InlineData("attach")]
    [InlineData("replace")]
    public void GroupRedoRejectsChangedDetachedNodesBeforeResourceSiblings(string mutation)
    {
        var f = Create(true); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; var source = cell.Paragraphs[0];
        f.Owner.BeginUndoGroup(); f.Owner.Execute(Resource()); f.View.Execute(Splice(f, 0, 0, [table]));
        f.View.Execute(new SourceBoundParagraphFormattingCommand(ParagraphFormattingTarget.ForCell(f.Projection, 0, 0, 0, 0, source),
            source.Formatting with { Alignment = TextAlignment.Center }));
        f.Owner.CommitUndoGroup("created cell"); f.Owner.Undo();
        if (mutation == "attach") f.Document.Blocks.Add(table); else cell.Paragraphs[0] = new Paragraph(source.PlainText);
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray();
        Action redo = () => f.Owner.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); f.Aliases.Should().BeEmpty(); f.Owner.CanRedo.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterRecordingFailureRestoresCanonicalModeAliasesAndProjectionOrSurfacesCompensationFailure(bool compensationFails)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body trap")); document.Footnotes[47] = new Footnote(47);
        var context = new RecordingFaultContext(document); var owner = new DocumentCommandBus(context);
        var projection = TextDocument.CreateEmpty(); var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, true, new Context(projection));
        var noteOwner = NoteStoryOwner.Capture(document, 47, true); var placeholder = projection.Blocks.Single();
        owner.Execute(new InsertParagraphCommand(1, new Paragraph("prior"))); owner.Undo();
        var notifications = 0; owner.Changed += () => notifications++;
        var table = Table.Create(1, 1); var edit = new NoteStoryEditCommand(noteOwner.PrepareSplice(noteOwner.RootContainer(), 0, 0, [table]));
        owner.BeginUndoGroup(); context.Arm(compensationFails);
        Action execute = () => view.Execute(edit);
        if (compensationFails)
        {
            execute.Should().Throw<AggregateException>().Which.InnerExceptions.Select(e => e.Message)
                .Should().Equal("after-capture failure", "recording compensation failure");
            document.Footnotes[47].OrderedBlocks.Should().ContainSingle().Which.Should().BeSameAs(table);
            projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
        }
        else
        {
            execute.Should().Throw<InvalidOperationException>().WithMessage("after-capture failure");
            document.Footnotes[47].HasOrderedBlocks.Should().BeFalse(); document.Footnotes[47].Content.Should().BeEmpty();
            projection.Blocks.Should().ContainSingle().Which.Should().BeSameAs(placeholder);
        }
        owner.CommitUndoGroup("failed empty group"); owner.CanUndo.Should().BeFalse(); owner.CanRedo.Should().BeTrue();
        notifications.Should().Be(0); context.Faults.Should().Be(compensationFails ? 2 : 1);
    }

    [Fact]
    public void BatchValidationRejectsInvalidSecondCellWithoutPublishingTheValidFirstSplice()
    {
        var f = Create(true); var table = Table.Create(1, 2); f.View.Execute(Splice(f, 0, 0, [table]));
        var left = table.Rows[0].Cells[0]; var right = table.Rows[0].Cells[1]; var aliases = f.Aliases.ToArray();
        Action prepare = () => f.NoteOwner.PrepareBatch([
            NoteSpliceRequest.Create(f.NoteOwner.CellContainer(left), 0, 1, [new Paragraph("valid")]),
            NoteSpliceRequest.Create(f.NoteOwner.CellContainer(right), 0, 1, [])]);
        prepare.Should().Throw<InvalidOperationException>(); f.Aliases.Should().Equal(aliases);
        left.Paragraphs[0].Should().BeSameAs(aliases[0]); right.Paragraphs[0].Should().BeSameAs(aliases[1]); AssertGraph(f);
    }

    [Fact]
    public void OldRequestsCannotBeReusedAfterAnOrderedStructureChangedAndReturnedToTheSameNodes()
    {
        var f = Populated(); var request = NoteSpliceRequest.Create(f.NoteOwner.RootContainer(), 1, 0, [new Paragraph("old request")]);
        f.View.Execute(Splice(f, 1, 0, [new Paragraph("other edit")])); f.Owner.Undo();
        Action prepare = () => f.NoteOwner.PrepareBatch([request]); prepare.Should().Throw<InvalidOperationException>();
        f.NoteOwner.Roots.Should().ContainSingle(); AssertGraph(f);
    }

    [Fact]
    public void ControlLockedAncestorAllowsInnerContentSpliceButRefusesDeletingTheEnvelope()
    {
        var f = Create(true); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.CellContentControl = new(new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ControlLocked));
        f.View.Execute(Splice(f, 0, 0, [table])); var wrapper = cell.CellContentControl;
        var replacement = new Paragraph("editable content");
        f.View.Execute(new NoteStoryEditCommand(f.NoteOwner.PrepareSplice(f.NoteOwner.CellContainer(cell), 0, 1, [replacement])));
        cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(replacement); cell.CellContentControl.Should().BeSameAs(wrapper);
        Action remove = () => f.View.Execute(Splice(f, 0, 1, [])); remove.Should().Throw<InvalidOperationException>(); AssertGraph(f);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CandidateWrapperCannotAlsoBeAnAncestorOfAForeignBodyOrTextBoxEnvelope(bool textBox, bool afterPreparation)
    {
        var f = Create(true);
        var shared = new BlockContentControl(BlockContentControlKind.Group, Tag: "shared-parent");
        var candidate = new Paragraph("note candidate") { BlockContentControl = shared };
        var foreign = new Paragraph("foreign content")
        {
            BlockContentControl = new(BlockContentControlKind.Group, Tag: "foreign-leaf", Parent: shared)
        };
        NoteStoryEdit? prepared = afterPreparation
            ? f.NoteOwner.PrepareSplice(f.NoteOwner.RootContainer(), 0, 0, [candidate]) : null;
        AddForeign(f, foreign, textBox);
        var formats = f.Document.MultiLevelList.NumberFormats.ToArray(); var notifications = 0;
        f.Owner.Changed += () => notifications++;
        if (afterPreparation)
        {
            Action apply = () => f.Owner.Execute(new CompositeDocumentCommand("foreign wrapper", [Resource(), new NoteStoryEditCommand(prepared!)]));
            apply.Should().Throw<NoteStoryIntegrityException>().WithMessage("*wrapper is shared*");
        }
        else
        {
            Action prepare = () => f.NoteOwner.PrepareSplice(f.NoteOwner.RootContainer(), 0, 0, [candidate]);
            prepare.Should().Throw<NoteStoryIntegrityException>().WithMessage("*wrapper is shared*");
        }
        f.Aliases.Should().BeEmpty(); f.IsOrdered.Should().BeFalse(); f.NoteOwner.Roots.Should().BeEmpty();
        f.Document.MultiLevelList.NumberFormats.Should().Equal(formats); notifications.Should().Be(0);
        f.Owner.CanUndo.Should().BeFalse(); foreign.PlainText.Should().Be("foreign content");
        foreign.BlockContentControl!.Parent.Should().BeSameAs(shared);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedNestedForeignBlockWrappersRemainAccepted(bool textBox)
    {
        var f = Create(false);
        var independent = new BlockContentControl(BlockContentControlKind.Group, Tag: "foreign-parent");
        var leaf = new BlockContentControl(BlockContentControlKind.Group, Tag: "foreign-leaf", Parent: independent);
        var foreign = new Paragraph("foreign content") { BlockContentControl = leaf }; AddForeign(f, foreign, textBox);
        var own = new BlockContentControl(BlockContentControlKind.Group, Tag: "note-envelope");
        var candidate = new Paragraph("note content") { BlockContentControl = own };
        f.View.Execute(Splice(f, 0, 0, [candidate]));
        f.Aliases.Should().ContainSingle().Which.Should().BeSameAs(candidate);
        foreign.BlockContentControl.Should().BeSameAs(leaf); leaf.Parent.Should().BeSameAs(independent);
        candidate.BlockContentControl.Should().BeSameAs(own); candidate.BlockContentControl!.Parent.Should().BeNull();
        f.Owner.Undo(); f.Aliases.Should().BeEmpty(); f.Owner.Redo(); f.Aliases[0].Should().BeSameAs(candidate);
    }

    private static void AddForeign(Fixture f, Paragraph foreign, bool textBox)
    {
        if (!textBox) { f.Document.Blocks.Add(foreign); return; }
        var shape = new Shape(); shape.TextParagraphs.Add(foreign);
        var host = new Paragraph(); host.Runs.Add(Run.FromShape(shape)); f.Document.Blocks.Add(host);
    }

    private static Fixture Populated()
    {
        var f = Create(true); f.View.Execute(Splice(f, 0, 0, [Table.Create(1, 1)])); return f;
    }
    private static Fixture Create(bool footnote)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body trap"));
        if (footnote) document.Footnotes[47] = new Footnote(47); else document.Endnotes[47] = new Endnote(47);
        var owner = new DocumentCommandBus(new Context(document)); var projection = TextDocument.CreateEmpty();
        var view = DocumentCommandBus.CreateNoteBound(owner, document, 47, footnote, new Context(projection));
        return new(document, owner, view, projection, NoteStoryOwner.Capture(document, 47, footnote), footnote);
    }
    private static NoteStoryEditCommand Splice(Fixture f, int start, int count, IReadOnlyList<Block> replacement) =>
        new(f.NoteOwner.PrepareSplice(f.NoteOwner.RootContainer(), start, count, replacement));
    private static IDocumentCommand Resource() => new SetMultiLevelNumberFormatsCommand(MultiLevelListFormat.DecimalLowerLetterLowerRomanNumberFormats);
    private static void AssertGraph(Fixture f)
    {
        f.Story?.EnsureValidStructure();
        if (f.NoteOwner.Roots.Count == 0) f.Projection.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>();
        else f.Projection.Blocks.Should().Equal(f.NoteOwner.Roots);
        f.Document.Blocks[0].Should().BeSameAs(f.Body);
        f.Body.PlainText.Should().Be("body trap");
    }
    private sealed record Fixture(TextDocument Document, DocumentCommandBus Owner, DocumentCommandBus View,
        TextDocument Projection, NoteStoryOwner NoteOwner, bool Footnote)
    {
        internal Paragraph Body { get; } = (Paragraph)Document.Blocks[0];
        internal List<Paragraph> Aliases => Footnote ? Document.Footnotes[47].Content : Document.Endnotes[47].Content;
        internal NoteOrderedStory? Story => Footnote ? Document.Footnotes[47].OrderedStory : Document.Endnotes[47].OrderedStory;
        internal bool IsOrdered => Story is not null;
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
    private sealed class RecordingFaultContext(TextDocument document) : IDocumentCommandContext
    {
        private int _remaining;
        public int Faults { get; private set; }
        public void Arm(bool failCompensation) => _remaining = failCompensation ? 2 : 1;
        public TextDocument Document
        {
            get
            {
                if (_remaining > 0 && document.Footnotes[47].HasOrderedBlocks)
                {
                    _remaining--; Faults++;
                    throw new InvalidOperationException(Faults == 1 ? "after-capture failure" : "recording compensation failure");
                }
                return document;
            }
        }
    }
    private sealed class MutatingUnknown : IDocumentCommand
    {
        public int Calls { get; private set; }
        public string Label => "unrepresented";
        public void Apply(IDocumentCommandContext context) { Calls++; context.Document.Blocks.Clear(); }
        public void Revert(IDocumentCommandContext context) { }
    }
    private sealed class Decoration(IDocumentCommand command) : IDocumentCommand
    {
        public string Label => command.Label;
        public void Apply(IDocumentCommandContext context) => command.Apply(context);
        public void Revert(IDocumentCommandContext context) => command.Revert(context);
    }
}
