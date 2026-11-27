namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterTableContentControlTests
{
    public static IEnumerable<object[]> TransformSlots() => Enumerable.Range(0, 6).SelectMany(slot => new[] { "clone", "merge", "compare" }.Select(kind => new object[] { slot, kind }));

    [Theory]
    [MemberData(nameof(TransformSlots))]
    public void ActualShapedDateCellAndSeparateInlineTitleSurvivePublicTransforms(int slot, string transform)
    {
        var source = ActualDateStory(); var doc = TextDocument.CreateEmpty(); Set(doc.FinalSectionHeadersFooters, slot, source);
        var output = transform == "clone" ? DocumentModelCloner.CloneSectionHeadersFooters(doc.FinalSectionHeadersFooters, RevisionClonePolicy.Preserve)
            : transform == "merge" ? MailMerge.MergeRecord(doc, new Dictionary<string, string> { ["PublishDate"] = "must not evaluate" }).FinalSectionHeadersFooters
            : DocumentCompare.Compare(TextDocument.CreateEmpty(), doc, "Reviewer", "2026-01-01T00:00:00Z").FinalSectionHeadersFooters;
        var clone = Get(output, slot)!; clone.EnsureValidStructure(); var originalTable = (Table)source.OrderedBlocks![1]; var table = (Table)clone.OrderedBlocks![1];
        var date = table.Rows[0].Cells[1].CellContentControl; date.Should().NotBeNull(); date.Should().NotBeSameAs(originalTable.Rows[0].Cells[1].CellContentControl); date!.Properties.Should().Be(originalTable.Rows[0].Cells[1].CellContentControl!.Properties);
        table.Rows[0].Cells.Should().HaveCount(3); table.Rows[0].Cells[1].Paragraphs[0].PlainText.Should().Be("cached source date"); table.Rows[0].Cells[1].Paragraphs[0].Runs.Should().OnlyContain(run => run.Control == null);
        var title = table.Rows[0].Cells[2].Paragraphs[0].Runs.Single(); title.Control!.Alias.Should().Be("Title"); title.Formatting.Bold.Should().BeTrue(); title.Formatting.AllCaps.Should().BeTrue(); title.Formatting.FontSizePt.Should().Be(12);
        clone.Paragraphs.Should().Equal(new[] { (Paragraph)clone.OrderedBlocks[0], table.Rows[0].Cells[0].Paragraphs[0], table.Rows[0].Cells[1].Paragraphs[0], table.Rows[0].Cells[2].Paragraphs[0], (Paragraph)clone.OrderedBlocks[2] });
        originalTable.Rows[0].Cells[1].Paragraphs[0].PlainText.Should().Be("cached source date"); source.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloningKeepsOneNewWrapperPerGroupAndFreshPublicOperation(bool merge)
    {
        var story = GroupStory(true); var table = (Table)story.OrderedBlocks![0]; var sourceGroup = table.Rows[0].RowContentControl; var doc = TextDocument.CreateEmpty(); doc.Header = doc.Footer = story;
        SectionHeadersFooters Copy() => merge ? MailMerge.MergeRecord(doc, new Dictionary<string, string>()).FinalSectionHeadersFooters : DocumentModelCloner.CloneSectionHeadersFooters(doc.FinalSectionHeadersFooters, RevisionClonePolicy.Preserve);
        var one = Copy(); var two = Copy(); one.Header.Should().BeSameAs(one.Footer); var oneRows = ((Table)one.Header!.OrderedBlocks![0]).Rows; var twoRows = ((Table)two.Header!.OrderedBlocks![0]).Rows;
        oneRows[0].RowContentControl.Should().NotBeNull(); oneRows[0].RowContentControl.Should().BeSameAs(oneRows[1].RowContentControl); oneRows[0].RowContentControl.Should().NotBeSameAs(sourceGroup); oneRows[0].RowContentControl.Should().NotBeSameAs(twoRows[0].RowContentControl);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CanonicalCaptureRejectsDiscontiguousOrCrossContainerGroups(bool rows, bool crossContainer)
    {
        var wrapper = Group(); var table = Table.Create(3, 3);
        if (rows) { table.Rows[0].RowContentControl = wrapper; table.Rows[2].RowContentControl = wrapper; }
        else { table.Rows[0].Cells[0].CellContentControl = wrapper; table.Rows[crossContainer ? 1 : 0].Cells[2].CellContentControl = wrapper; }
        var roots = new List<Block> { table };
        if (rows && crossContainer) { table.Rows[2].RowContentControl = null; var other = Table.Create(1, 1); other.Rows[0].RowContentControl = wrapper; roots.Add(other); }
        Action capture = () => HeaderFooter.FromOrderedBlocks(roots); capture.Should().Throw<HeaderFooterIntegrityException>().Which.Path.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialGroupSpliceRefusesBeforeAnyMembershipChanges(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var before = story.Paragraphs.ToArray();
        var error = Record.Exception(() => { if (rows) story.PrepareRowsSplice(story.ResolveTable(table), 0, 1, Array.Empty<TableRow>()).Apply(); else story.PrepareCellsSplice(story.ResolveRow(table.Rows[0]), 0, 1, Array.Empty<TableCell>()).Apply(); });
        story.Paragraphs.Should().Equal(before); error.Should().BeOfType<HeaderFooterIntegrityException>(); story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LatePartialGroupRequestLeavesEarlierRootAndRunAliasesUntouched(bool rows)
    {
        var grouped = GroupStory(rows); var table = (Table)grouped.OrderedBlocks![0]; var early = new Paragraph("early"); var run = early.Runs[0]; var story = HeaderFooter.FromOrderedBlocks(new Block[] { early, table }); var before = story.Paragraphs.ToArray();
        var error = Record.Exception(() =>
        {
            var first = HeaderFooterEditRequest.Splice(story.RootRange(0, 1), new Block[] { new Paragraph("wrong") });
            var late = rows ? story.RowsRequest(story.ResolveTable(table), 0, 1, Array.Empty<TableRow>()) : story.CellsRequest(story.ResolveRow(table.Rows[0]), 0, 1, Array.Empty<TableCell>());
            story.PrepareBatch(new[] { first, late }).Apply();
        });
        story.OrderedBlocks![0].Should().BeSameAs(early); story.Paragraphs.Should().Equal(before); early.Runs.Should().Equal(run); run.Text.Should().Be("early"); error.Should().BeOfType<HeaderFooterIntegrityException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachedRewrapInvalidatesTheOldParagraphAndContainerOwner(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var address = story.ResolveParagraph(0); var container = address.Container;
        if (rows) { var originals = table.Rows.ToArray(); story.PrepareRowsSplice(story.ResolveTable(table), 0, 2, Array.Empty<TableRow>()).Apply(); originals[0].RowContentControl = Group(); story.PrepareRowsSplice(story.ResolveTable(table), 0, 0, originals).Apply(); }
        else { var row = table.Rows[0]; var originals = row.Cells.ToArray(); story.PrepareCellsSplice(story.ResolveRow(row), 0, 2, Array.Empty<TableCell>()).Apply(); originals[0].CellContentControl = Group(); story.PrepareCellsSplice(story.ResolveRow(row), 0, 0, originals).Apply(); }
        story.EnsureValidStructure(); story.TryGetFlatIndex(address, out _).Should().BeFalse(); Action read = () => story.GetContainerBlocks(container); read.Should().Throw<HeaderFooterIntegrityException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PoisonedDetachedWrapperRefusesUndoBeforeAnyAliasesAreRestored(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; HeaderFooterEditReceipt receipt;
        if (rows) { var first = table.Rows[0]; receipt = story.PrepareRowsSplice(story.ResolveTable(table), 0, 2, Array.Empty<TableRow>()).Apply(); first.RowContentControl = Group(); }
        else { var row = table.Rows[0]; var first = row.Cells[0]; receipt = story.PrepareCellsSplice(story.ResolveRow(row), 0, 2, Array.Empty<TableCell>()).Apply(); first.CellContentControl = Group(); }
        var error = Record.Exception(receipt.Undo); story.Paragraphs.Should().BeEmpty(); error.Should().BeOfType<HeaderFooterIntegrityException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialGroupBulkRevisionRefusalPrecedesEarlierRunRevisionChanges(bool accept)
    {
        var story = GroupStory(true); var table = (Table)story.OrderedBlocks![0]; table.Rows[0].RowRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        var early = new Paragraph("early"); early.Runs[0].Revision = RevisionKind.Inserted; var doc = TextDocument.CreateEmpty(); doc.Blocks.Clear(); doc.Blocks.Add(early); doc.Header = story; var before = story.Paragraphs.ToArray();
        var error = Record.Exception(() => { if (accept) TrackChanges.AcceptAll(doc); else TrackChanges.RejectAll(doc); });
        early.Runs.Should().ContainSingle(); early.Runs[0].Revision.Should().Be(RevisionKind.Inserted); story.Paragraphs.Should().Equal(before); error.Should().BeOfType<HeaderFooterIntegrityException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WholeGroupRowResolutionAndCoordinatorHistoryKeepExactWrapperIdentity(bool ordered)
    {
        var story = GroupStory(true); var table = (Table)story.OrderedBlocks![0]; var rows = table.Rows.ToArray(); var wrapper = rows[0].RowContentControl; foreach (var row in rows) row.RowRevision = RevisionKind.Deleted;
        var doc = TextDocument.CreateEmpty(); if (ordered) doc.Header = story; else doc.Blocks.Add(table); var bus = new DocumentCommandBus(new Context(doc)); RevisionResolutionCoordinator.AcceptAll(bus, doc).Should().BeTrue(); table.Rows.Should().BeEmpty(); if (ordered) story.OrderedBlocks.Should().Equal(table); bus.Undo().Should().BeTrue(); table.Rows.Should().Equal(rows); rows.Should().AllSatisfy(row => row.RowContentControl.Should().BeSameAs(wrapper)); bus.Redo().Should().BeTrue(); table.Rows.Should().BeEmpty();
    }

    [Fact]
    public void NullDefaultsAndLegacyCustomOrderRemainCompatible()
    {
        var table = Table.Create(1, 2); table.Rows[0].RowContentControl.Should().BeNull(); table.Rows[0].Cells.Should().OnlyContain(cell => cell.CellContentControl == null); var first = table.Rows[0].Cells[0].Paragraphs[0]; var second = table.Rows[0].Cells[1].Paragraphs[0]; var story = new HeaderFooter { Table = table }; story.Paragraphs.AddRange(new[] { second, first }); var list = story.Paragraphs;
        var clone = DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!; story.Paragraphs.Should().BeSameAs(list); clone.Paragraphs.Should().Equal(clone.Table!.Rows[0].Cells[1].Paragraphs[0], clone.Table.Rows[0].Cells[0].Paragraphs[0]); clone.HasOrderedBlocks.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitWholeGroupRewrapAndUnwrapPreserveNodesAndReviveOldOwnersOnUndo(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var old = story.ResolveParagraph(0); var oldRow = story.ResolveRow(table.Rows[0]);
        var original = rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl; var replacement = Group(); var flat = story.Paragraphs.ToArray();
        HeaderFooterEditRequest Request(TableContentControl? wrapper) => rows ? story.SetRowContentControlRequest(story.ResolveTable(table), 0, 2, wrapper) : story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 2, wrapper);
        var receipt = story.PrepareBatch(new[] { Request(replacement) }).Apply(); story.Paragraphs.Should().Equal(flat); story.TryGetFlatIndex(old, out _).Should().BeFalse();
        if (rows) { Action staleRow = () => story.CellsRequest(oldRow, 0, 0, Array.Empty<TableCell>()); staleRow.Should().Throw<HeaderFooterIntegrityException>(); }
        var current = story.ResolveParagraph(0); story.GetContainerBlocks(current.Container).Should().Equal(flat[0]);
        receipt.Undo(); story.TryGetFlatIndex(old, out var index).Should().BeTrue(); index.Should().Be(0); (rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl).Should().BeSameAs(original);
        receipt.Redo(); (rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl).Should().BeSameAs(replacement);
        var unwrap = story.PrepareBatch(new[] { Request(null) }).Apply(); story.Paragraphs.Should().Equal(flat); (rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl).Should().BeNull(); unwrap.Undo(); story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RewrapRequestsAreAtomicAgainstRemovedParticipantsAndLateInvalidGroups(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var aliases = story.Paragraphs.ToArray(); var original = rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl;
        var metadata = rows ? story.SetRowContentControlRequest(story.ResolveTable(table), 0, 2, Group()) : story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 2, Group());
        var remove = HeaderFooterEditRequest.Splice(story.RootRange(0, 1), Array.Empty<Block>());
        Action removed = () => story.PrepareBatch(new[] { metadata, remove }).Apply(); removed.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(aliases);
        Action partial = () => { var late = rows ? story.SetRowContentControlRequest(story.ResolveTable(table), 0, 1, null) : story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 1, null); story.PrepareBatch(new[] { remove, late }).Apply(); };
        partial.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(aliases); (rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl).Should().BeSameAs(original);
        Action overlap = () => story.PrepareBatch(new[] { metadata, metadata }).Apply(); overlap.Should().Throw<HeaderFooterIntegrityException>(); story.EnsureValidStructure();
        Action empty = () => { if (rows) story.SetRowContentControlRequest(story.ResolveTable(table), 0, 0, null); else story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 0, null); }; empty.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RewrapInvalidatesNestedTableAndRowPathsWithoutInvalidatingOuterTable(bool rows)
    {
        var story = GroupStory(rows); var outer = (Table)story.OrderedBlocks![0]; var cell = outer.Rows[0].Cells[0]; var inner = Table.Create(1, 1);
        story.PrepareSplice(story.CellRange(story.ResolveCellContainer(cell), 0, 0), new Block[] { inner }).Apply();
        var oldInner = story.ResolveTable(inner); var oldInnerRow = story.ResolveRow(inner.Rows[0]); var oldOuter = story.ResolveTable(outer);
        var request = rows ? story.SetRowContentControlRequest(oldOuter, 0, 2, Group()) : story.SetCellContentControlRequest(story.ResolveRow(outer.Rows[0]), 0, 2, Group()); var receipt = story.PrepareBatch(new[] { request }).Apply();
        Action staleTable = () => story.RowsRequest(oldInner, 0, 0, Array.Empty<TableRow>()); staleTable.Should().Throw<HeaderFooterIntegrityException>();
        Action staleRow = () => story.CellsRequest(oldInnerRow, 0, 0, Array.Empty<TableCell>()); staleRow.Should().Throw<HeaderFooterIntegrityException>();
        story.RowsRequest(oldOuter, outer.Rows.Count, 0, Array.Empty<TableRow>()).Should().NotBeNull(); receipt.Undo(); story.RowsRequest(oldInner, 1, 0, Array.Empty<TableRow>()).Should().NotBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameOwnerGroupReorderKeepsParagraphAddressAndMetadataRequestsGenerationBound(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var address = story.ResolveParagraph(0);
        var stale = rows ? story.SetRowContentControlRequest(story.ResolveTable(table), 0, 2, null) : story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 2, null);
        if (rows) story.PrepareRowsSplice(story.ResolveTable(table), 0, 2, table.Rows.AsEnumerable().Reverse().ToArray()).Apply();
        else story.PrepareCellsSplice(story.ResolveRow(table.Rows[0]), 0, 2, table.Rows[0].Cells.AsEnumerable().Reverse().ToArray()).Apply();
        story.TryGetFlatIndex(address, out var index).Should().BeTrue(); index.Should().Be(1); Action applyStale = () => story.PrepareBatch(new[] { stale }); applyStale.Should().Throw<HeaderFooterIntegrityException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForeignStructuralControlIdentityRefusesBulkBeforeAnyRunWrites(bool body)
    {
        var story = GroupStory(true); var table = (Table)story.OrderedBlocks![0]; var wrapper = table.Rows[0].RowContentControl; var other = Table.Create(1, 1); other.Rows[0].RowContentControl = wrapper;
        var doc = TextDocument.CreateEmpty(); var early = (Paragraph)doc.Blocks[0]; early.Runs.Add(new Run("early") { Revision = RevisionKind.Inserted }); doc.Header = story;
        if (body) doc.Blocks.Add(other); else doc.Footer = HeaderFooter.FromOrderedBlocks(new Block[] { other });
        Action resolve = () => TrackChanges.AcceptAll(doc); resolve.Should().Throw<HeaderFooterIntegrityException>(); early.Runs[0].Revision.Should().Be(RevisionKind.Inserted); table.Rows.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableCompareClonesStructuralOwnershipButOrdinaryTablesKeepTextRevisions(bool wrapped)
    {
        var one = TextDocument.CreateEmpty(); var two = TextDocument.CreateEmpty(); one.Blocks.Clear(); two.Blocks.Clear(); var a = Table.Create(1, 1); var b = Table.Create(1, 1); a.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("old")); b.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("new"));
        if (wrapped) b.Rows[0].Cells[0].CellContentControl = Group(); one.Blocks.Add(a); two.Blocks.Add(b);
        var compared = (Table)DocumentCompare.Compare(one, two, "Reviewer", null).Blocks[0]; var cell = compared.Rows[0].Cells[0];
        if (wrapped) { cell.CellContentControl.Should().NotBeNull().And.NotBeSameAs(b.Rows[0].Cells[0].CellContentControl); cell.Paragraphs[0].PlainText.Should().Be("new"); cell.Paragraphs[0].Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None); }
        else cell.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().Contain(run => run.Revision == RevisionKind.Inserted).And.Contain(run => run.Revision == RevisionKind.Deleted);
    }

    [Fact]
    public void EqualMetadataDoesNotMergeDistinctAdjacentGroupsAndZeroRootStoriesStayValid()
    {
        var table = Table.Create(2, 1); table.Rows[0].RowContentControl = Group(); table.Rows[1].RowContentControl = Group(); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); story.PrepareRowsSplice(story.ResolveTable(table), 0, 1, Array.Empty<TableRow>()).Apply(); table.Rows.Should().ContainSingle();
        var empty = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); empty.EnsureValidStructure(); empty.Paragraphs.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ContentControlKind.DatePicker)]
    [InlineData(ContentControlKind.RichText)]
    [InlineData(ContentControlKind.PlainText)]
    [InlineData(ContentControlKind.Group)]
    public void OnlyDeclaredStructuralKindsArePreservationCarriers(ContentControlKind kind)
    {
        new TableContentControl(new ContentControl(kind)).Properties.Kind.Should().Be(kind); Action unsupported = () => new TableContentControl(new ContentControl(ContentControlKind.CheckBox)); unsupported.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoordinatorUndoRefusesDetachedRewrapBeforeRestoringEarlierText(bool ordered)
    {
        var story = GroupStory(true); var table = (Table)story.OrderedBlocks![0]; var removed = table.Rows[0]; foreach (var row in table.Rows) row.RowRevision = RevisionKind.Deleted;
        var doc = TextDocument.CreateEmpty(); var early = (Paragraph)doc.Blocks[0]; early.Runs.Add(new Run("removed") { Revision = RevisionKind.Deleted }); if (ordered) doc.Header = story; else doc.Blocks.Add(table);
        var bus = new DocumentCommandBus(new Context(doc)); RevisionResolutionCoordinator.AcceptAll(bus, doc).Should().BeTrue(); early.Runs.Should().BeEmpty(); table.Rows.Should().BeEmpty(); removed.RowContentControl = Group();
        var failure = Record.Exception(() => bus.Undo()); early.Runs.Should().BeEmpty(); table.Rows.Should().BeEmpty(); failure.Should().BeOfType<HeaderFooterIntegrityException>();
    }

    [Fact]
    public void PublicTableCloneRejectsDiscontiguousStructuralGroupWithoutChangingSource()
    {
        var table = Table.Create(3, 1); var group = Group(); table.Rows[0].RowContentControl = table.Rows[2].RowContentControl = group; var rows = table.Rows.ToArray();
        Action clone = () => DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve); clone.Should().Throw<HeaderFooterIntegrityException>(); table.Rows.Should().Equal(rows); rows[0].RowContentControl.Should().BeSameAs(group);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetadataAssignmentAndSiblingReorderPublishOneCandidateAndUndoExactAliases(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var flatList = story.Paragraphs; var before = flatList.ToArray(); var group = Group();
        var assignment = rows ? story.SetRowContentControlRequest(story.ResolveTable(table), 0, 2, group) : story.SetCellContentControlRequest(story.ResolveRow(table.Rows[0]), 0, 2, group);
        var reorder = rows ? story.RowsRequest(story.ResolveTable(table), 0, 2, table.Rows.AsEnumerable().Reverse().ToArray()) : story.CellsRequest(story.ResolveRow(table.Rows[0]), 0, 2, table.Rows[0].Cells.AsEnumerable().Reverse().ToArray());
        var receipt = story.PrepareBatch(new[] { assignment, reorder }).Apply(); story.EnsureValidStructure(); story.Paragraphs.Should().BeSameAs(flatList).And.Equal(before.Reverse()); var address = story.ResolveParagraph(0); story.TryGetFlatIndex(address, out _).Should().BeTrue();
        receipt.Undo(); story.Paragraphs.Should().BeSameAs(flatList).And.Equal(before); receipt.Redo(); story.EnsureValidStructure(); story.TryGetFlatIndex(address, out _).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredOutOfBandRewrapGivesPathExpectedActualAndOwner(bool rows)
    {
        var story = GroupStory(rows); var table = (Table)story.OrderedBlocks![0]; var expected = rows ? table.Rows[0].RowContentControl : table.Rows[0].Cells[0].CellContentControl; var changed = Group();
        if (rows) table.Rows[0].RowContentControl = changed; else table.Rows[0].Cells[0].CellContentControl = changed;
        var validation = story.ValidateStructure(); validation.IsValid.Should().BeFalse(); validation.Path.Should().EndWith(rows ? "/rowContentControl" : "/cellContentControl"); validation.Expected.Should().BeSameAs(expected); validation.Actual.Should().BeSameAs(changed); validation.Owner.Should().BeSameAs(rows ? (object)table.Rows[0] : table.Rows[0].Cells[0]);
    }

    [Fact]
    public void NestedRowAndDateCellGroupsCloneIndependentlyWithExactFlatAliases()
    {
        var outer = Table.Create(1, 1); outer.Rows[0].RowContentControl = Group(); var container = outer.Rows[0].Cells[0]; var date = ActualDateStory(); var inner = (Table)date.OrderedBlocks![1]; inner.Rows[0].RowContentControl = Group(); container.NestedTables.Add(inner); container.NestedTableParagraphOffsets.Add(0);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph(), outer, new Paragraph() }); var clone = DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!; clone.EnsureValidStructure();
        var clonedOuter = (Table)clone.OrderedBlocks![1]; var clonedInner = clonedOuter.Rows[0].Cells[0].NestedTables[0]; clonedOuter.Rows[0].RowContentControl.Should().NotBeSameAs(outer.Rows[0].RowContentControl); clonedInner.Rows[0].RowContentControl.Should().NotBeSameAs(inner.Rows[0].RowContentControl).And.NotBeSameAs(clonedOuter.Rows[0].RowContentControl);
        clonedInner.Rows[0].Cells[1].CellContentControl!.Properties.Kind.Should().Be(ContentControlKind.DatePicker); var nestedParagraph = clonedInner.Rows[0].Cells[1].Paragraphs[0]; var address = clone.ResolveParagraph(clone.Paragraphs.IndexOf(nestedParagraph)); address.Container.Path.Should().HaveCount(2); clone.GetContainerBlocks(address.Container).Should().Equal(nestedParagraph); story.EnsureValidStructure();
    }

    private static TableContentControl Group() => new(new ContentControl(ContentControlKind.RichText, Alias: "Group", WordMetadata: new(Id: "501")));
    private static HeaderFooter GroupStory(bool rows)
    {
        var table = Table.Create(rows ? 2 : 1, rows ? 1 : 2); var wrapper = Group();
        if (rows) foreach (var row in table.Rows) row.RowContentControl = wrapper; else foreach (var cell in table.Rows[0].Cells) cell.CellContentControl = wrapper;
        return HeaderFooter.FromOrderedBlocks(new Block[] { table });
    }
    private static HeaderFooter ActualDateStory()
    {
        var table = Table.Create(1, 3); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("left")); var cell = table.Rows[0].Cells[1]; cell.Paragraphs[0].Runs.Add(new Run("cached source date"));
        cell.CellContentControl = new(new ContentControl(ContentControlKind.DatePicker, Alias: "Date", DateFormat: "MMMM d, yyyy", WordMetadata: new(Id: "301", DataBinding: new("{00000000-1111-2222-3333-444444444444}", "/cp:CoverPageProperties[1]/cp:PublishDate[1]", "xmlns:cp='http://schemas.microsoft.com/office/2006/coverPageProps'"), PlaceholderDocPart: "DatePlaceholder"), DateMetadata: new("2008-08-20T00:00:00Z", "gregorian", "en-US", "dateTime")));
        var title = Run.PlainTextControl("Title", tag: "Title"); title.Control = title.Control! with { Alias = "Title", WordMetadata = new(Id: "302") }; title.Formatting = new RunFormatting { Bold = true, AllCaps = true, FontSizePt = 12 }; table.Rows[0].Cells[2].Paragraphs[0].Runs.Add(title);
        return HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("lead"), table, new Paragraph() });
    }
    private static void Set(SectionHeadersFooters h, int slot, HeaderFooter value) { switch (slot) { case 0: h.Header = value; break; case 1: h.Footer = value; break; case 2: h.EvenHeader = value; break; case 3: h.EvenFooter = value; break; case 4: h.FirstHeader = value; break; default: h.FirstFooter = value; break; } }
    private static HeaderFooter? Get(SectionHeadersFooters h, int slot) => slot switch { 0 => h.Header, 1 => h.Footer, 2 => h.EvenHeader, 3 => h.EvenFooter, 4 => h.FirstHeader, _ => h.FirstFooter };
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
