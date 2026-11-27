namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterOrderedTransformTests
{
    private const string Date = "2026-01-01T00:00:00Z";
    public static IEnumerable<object[]> TransformSlots() => Enumerable.Range(0, 6).SelectMany(slot => new[] { "clone", "merge", "compare" }.Select(kind => new object[] { slot, kind }));

    [Theory]
    [MemberData(nameof(TransformSlots))]
    public void TransformsRetainCanonicalMixedRootsNestedAliasesAndOwnedWrapperGroups(int slot, string transform)
    {
        var source = Mixed(); var document = Body(); Set(document.FinalSectionHeadersFooters, slot, source);
        HeaderFooter clone;
        if (transform == "clone") clone = Get(DocumentModelCloner.CloneSectionHeadersFooters(document.FinalSectionHeadersFooters, RevisionClonePolicy.Preserve), slot)!;
        else if (transform == "merge") clone = Get(MailMerge.MergeRecord(document, new Dictionary<string, string> { ["Name"] = "value" }).FinalSectionHeadersFooters, slot)!;
        else
        {
            var original = Body(); Set(original.FinalSectionHeadersFooters, slot, Mixed());
            clone = Get(DocumentCompare.Compare(original, document, "Reviewer", Date).FinalSectionHeadersFooters, slot)!;
        }
        AssertGraph(source, clone);
        clone.Paragraphs[0].PlainText.Should().Be(transform == "merge" ? "root value" : "root «Name»");
        source.Paragraphs[0].PlainText.Should().Be("root «Name»");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedOrderedSlotIdentityIsClonedAndMergedOnce(bool merge)
    {
        var source = Mixed(); var document = Body(); document.Header = source; document.Footer = source;
        var output = merge ? MailMerge.MergeRecord(document, new Dictionary<string, string>()) .FinalSectionHeadersFooters
            : DocumentModelCloner.CloneSectionHeadersFooters(document.FinalSectionHeadersFooters, RevisionClonePolicy.Preserve);
        output.Header.Should().BeSameAs(output.Footer); output.Header.Should().NotBeSameAs(source); AssertGraph(source, output.Header!);
    }

    public static IEnumerable<object[]> TraversalSlots() => Enumerable.Range(0, 6).SelectMany(slot => new[] { false, true }.Select(invalid => new object[] { slot, invalid }));
    [Theory]
    [MemberData(nameof(TraversalSlots))]
    public void TraversalUsesCanonicalNestedReadingOrderAndRejectsInvalidAliases(int slot, bool invalid)
    {
        var story = Mixed(); var document = Body(); Set(document.FinalSectionHeadersFooters, slot, story);
        if (invalid)
        {
            story.Paragraphs.Reverse();
            Action walk = () => TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.HeadersFooters).ToArray();
            walk.Should().Throw<HeaderFooterIntegrityException>();
        }
        else TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.HeadersFooters).Should().Equal(story.Paragraphs);
    }

    public static IEnumerable<object[]> ResolutionSlots() => Enumerable.Range(0, 6).SelectMany(slot => new[] { false, true }.Select(accept => new object[] { slot, accept }));
    [Theory]
    [MemberData(nameof(ResolutionSlots))]
    public void BulkResolutionUsesRealRootCellAndRowOwnersWithUndoRedo(int slot, bool accept)
    {
        var story = Mixed(); var document = Body(); Set(document.FinalSectionHeadersFooters, slot, story);
        var roots = story.OrderedBlocks!.ToArray(); var view = story.OrderedBlocks; var flat = story.Paragraphs; var originalFlat = flat.ToArray();
        var outer = (Table)roots[1]; var cell = outer.Rows[0].Cells[0]; var cells = cell.Paragraphs; var cellMembership = cells.ToArray();
        var nested = cell.NestedTables[0]; var second = (Table)roots[3]; var rows = second.Rows; var removed = new TableRow(); removed.Cells.Add(new TableCell()); removed.Cells[0].Paragraphs.Add(new Paragraph("removed"));
        // Attach through the canonical API before capturing the command snapshot.
        story.PrepareRowsSplice(story.ResolveTable(second), 1, 0, new[] { removed }).Apply();
        removed.RowRevision = Drop(accept); removed.RowRevisionAuthor = "Reviewer"; removed.RowRevisionDateXml = Date;
        var first = story.Paragraphs[0]; first.MarkRevision = Drop(accept); first.MarkRevisionAuthor = "Reviewer"; first.MarkRevisionDateXml = Date;
        var beforeNested = cell.Paragraphs[0]; beforeNested.MarkRevision = Drop(accept);
        var nestedRun = nested.Rows[0].Cells[0].Paragraphs[0].Runs[0]; nestedRun.Revision = Drop(accept); nestedRun.RevisionAuthor = "Reviewer"; nestedRun.RevisionDateXml = Date;
        var snapshotFlat = story.Paragraphs.ToArray(); var stale = story.PrepareSplice(story.RootRange(0, 0), Array.Empty<Block>());
        var bus = new DocumentCommandBus(new Context(document));
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document) : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        AssertResolved(); bus.Undo().Should().BeTrue(); AssertRestored(); bus.Redo().Should().BeTrue(); AssertResolved(); bus.Undo().Should().BeTrue(); AssertRestored();
        Action staleApply = () => stale.Apply(); staleApply.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StalePlan");
        void AssertResolved()
        {
            story.EnsureValidStructure(); story.HasOrderedBlocks.Should().BeTrue(); story.OrderedBlocks.Should().Equal(roots);
            story.OrderedBlocks.Should().BeSameAs(view); story.Paragraphs.Should().BeSameAs(flat); second.Rows.Should().BeSameAs(rows);
            second.Rows.Should().NotContain(removed); first.PlainText.Should().Be("root «Name»"); first.MarkRevision.Should().Be(RevisionKind.None);
            beforeNested.PlainText.Should().Be("before"); cell.Paragraphs.Should().Equal(cellMembership); nestedRun.Revision.Should().Be(Drop(accept));
            nested.Rows[0].Cells[0].Paragraphs[0].Runs.Should().BeEmpty(); TrackChanges.HasRevisions(document).Should().BeFalse();
        }
        void AssertRestored()
        {
            story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(snapshotFlat);
            story.Paragraphs.Should().BeSameAs(flat); cell.Paragraphs.Should().BeSameAs(cells); cell.Paragraphs.Should().Equal(cellMembership); second.Rows.Should().Contain(removed);
            first.MarkRevision.Should().Be(Drop(accept)); first.MarkRevisionAuthor.Should().Be("Reviewer"); first.MarkRevisionDateXml.Should().Be(Date);
            removed.RowRevision.Should().Be(Drop(accept)); removed.RowRevisionAuthor.Should().Be("Reviewer"); nested.Rows[0].Cells[0].Paragraphs[0].Runs.Single().Should().BeSameAs(nestedRun);
            nestedRun.RevisionAuthor.Should().Be("Reviewer"); nestedRun.RevisionDateXml.Should().Be(Date);
            story.Paragraphs.Take(originalFlat.Length).Should().Contain(originalFlat[0]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SingleMarkDoesNotJoinAcrossTableCellOrWrapperBarriers(bool accept)
    {
        var left = new Paragraph("left") { MarkRevision = Drop(accept), BlockCustomXml = new("left", "urn:test") };
        var right = new Paragraph("right") { BlockCustomXml = new("right", "urn:test") }; var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cell1")); table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("cell2"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { left, right, table }); var document = Body(); document.Header = story;
        var entry = RevisionList.Enumerate(document).Single(x => ReferenceEquals(x.Paragraph, left));
        (accept ? RevisionList.Accept(document, entry) : RevisionList.Reject(document, entry)).Should().BeTrue();
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(left, right, table); right.PlainText.Should().Be("right"); left.PlainText.Should().Be("left");
        var p = table.Rows[0].Cells[0].Paragraphs[0]; p.MarkRevision = Drop(accept);
        entry = RevisionList.Enumerate(document).Single(x => ReferenceEquals(x.Paragraph, p));
        (accept ? RevisionList.Accept(document, entry) : RevisionList.Reject(document, entry)).Should().BeTrue();
        story.EnsureValidStructure(); table.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(p); table.Rows[0].Cells[1].Paragraphs[0].PlainText.Should().Be("cell2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompatibleParagraphMarkJoinsOnceInSharedOrderedSlot(bool accept)
    {
        var wrapper = new BlockContentControl(BlockContentControlKind.RichText, Tag: "same");
        var left = new Paragraph("left") { MarkRevision = Drop(accept), BlockContentControl = wrapper }; var right = new Paragraph("right") { BlockContentControl = wrapper };
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { left, right }); var doc = Body(); doc.Header = story; doc.Footer = story;
        (accept ? (Action<TextDocument>)TrackChanges.AcceptAll : TrackChanges.RejectAll)(doc);
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(right); right.PlainText.Should().Be("leftright");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void PlainOrderedCompareRetainsSupportedTextRevisionsAndSourceIndependence(int slot)
    {
        var original = Body(); var revised = Body(); var old = new Paragraph("old text"); var changed = new Paragraph("new text");
        Set(original.FinalSectionHeadersFooters, slot, HeaderFooter.FromOrderedBlocks(new Block[] { old }));
        Set(revised.FinalSectionHeadersFooters, slot, HeaderFooter.FromOrderedBlocks(new Block[] { changed }));
        var result = Get(DocumentCompare.Compare(original, revised, "Reviewer", Date).FinalSectionHeadersFooters, slot)!;
        result.HasOrderedBlocks.Should().BeTrue(); result.EnsureValidStructure();
        result.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.Revision == RevisionKind.Inserted).And.Contain(r => r.Revision == RevisionKind.Deleted);
        old.PlainText.Should().Be("old text"); changed.PlainText.Should().Be("new text"); old.Runs[0].Revision.Should().Be(RevisionKind.None); changed.Runs[0].Revision.Should().Be(RevisionKind.None);
        result.Paragraphs.Should().NotContain(old).And.NotContain(changed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrderedCompareMissingSlotKeepsExistingNullAndCloneSemantics(bool revisedPresent)
    {
        var original = Body(); var revised = Body();
        if (revisedPresent) revised.Header = Mixed(); else original.Header = Mixed();
        var output = DocumentCompare.Compare(original, revised, "Reviewer", Date);
        if (revisedPresent) AssertGraph(revised.Header!, output.Header!); else output.Header.Should().BeNull();
    }

    [Theory]
    [InlineData("clone")]
    [InlineData("merge")]
    [InlineData("compare")]
    public void RunlessMultipleTablesAndAuthoredBlankRootsSurviveTransforms(string operation)
    {
        var table = Table.Create(1, 2); table.Rows[0].HeightPt = 32; table.Rows[0].Cells[1].ShadingColorHex = "#AABBCC";
        var source = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph { StyleId = "Blank" }, table, Table.Create(1, 1), new Paragraph() });
        source.IsEmpty.Should().BeTrue(); source.HasContent.Should().BeTrue(); source.Table.Should().BeNull();
        var doc = Body(); doc.Header = source;
        var output = operation switch
        {
            "clone" => DocumentModelCloner.CloneHeaderFooter(source, RevisionClonePolicy.Preserve)!,
            "merge" => MailMerge.MergeRecord(doc, new Dictionary<string, string>()).Header!,
            _ => DocumentCompare.Compare(Body(), doc, "Reviewer", Date).Header!
        };
        output.EnsureValidStructure(); output.HasOrderedBlocks.Should().BeTrue(); output.IsEmpty.Should().BeTrue(); output.HasContent.Should().BeTrue();
        output.OrderedBlocks!.Select(x => x.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Table), typeof(Paragraph));
        output.Paragraphs.Should().HaveCount(5); output.Paragraphs[0].StyleId.Should().Be("Blank");
        ((Table)output.OrderedBlocks![1]).Rows[0].Cells[1].ShadingColorHex.Should().Be("#AABBCC");
        ((Table)output.OrderedBlocks![1]).Rows[0].HeightPt.Should().Be(32);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RowOnlyRevisionInMixedOrderedStoryIsDetectedAndResolved(bool accept)
    {
        var source = Mixed(); var table = (Table)source.OrderedBlocks![3]; table.Rows[0].RowRevision = Drop(accept);
        var doc = Body(); doc.Header = source; TrackChanges.HasRevisions(doc).Should().BeTrue();
        (accept ? (Action<TextDocument>)TrackChanges.AcceptAll : TrackChanges.RejectAll)(doc);
        source.EnsureValidStructure(); source.OrderedBlocks[3].Should().BeSameAs(table); table.Rows.Should().BeEmpty(); TrackChanges.HasRevisions(doc).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameCellMarkJoinUpdatesCanonicalNestedOffsetAndCoordinatorUndoRestoresIt(bool accept)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; var left = cell.Paragraphs[0]; left.Runs.Add(new Run("left")); left.MarkRevision = Drop(accept);
        var right = new Paragraph("right"); var tail = new Paragraph("tail"); cell.Paragraphs.AddRange(new[] { right, tail }); cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(2);
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var doc = Body(); doc.Header = story; var bus = new DocumentCommandBus(new Context(doc));
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, doc) : RevisionResolutionCoordinator.RejectAll(bus, doc)).Should().BeTrue();
        story.EnsureValidStructure(); cell.Paragraphs.Should().Equal(right, tail); right.PlainText.Should().Be("leftright"); cell.NestedTableParagraphOffsets.Should().Equal(1);
        bus.Undo().Should().BeTrue(); story.EnsureValidStructure(); cell.Paragraphs.Should().Equal(left, right, tail); cell.NestedTableParagraphOffsets.Should().Equal(2); right.PlainText.Should().Be("right");
        bus.Redo().Should().BeTrue(); story.EnsureValidStructure(); cell.Paragraphs.Should().Equal(right, tail); cell.NestedTableParagraphOffsets.Should().Equal(1);
    }

    [Fact]
    public void BulkUndoValidatesAllOrderedStoriesBeforeRestoringAny()
    {
        var first = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("left") { MarkRevision = RevisionKind.Deleted }, new Paragraph("right") });
        var second = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("second") { MarkRevision = RevisionKind.Deleted }, new Paragraph("tail") });
        var doc = Body(); doc.Header = first; doc.Footer = second; var bus = new DocumentCommandBus(new Context(doc));
        RevisionResolutionCoordinator.AcceptAll(bus, doc).Should().BeTrue();
        var resolvedRoots = first.OrderedBlocks!.ToArray(); var text = first.Paragraphs[0].PlainText;
        second.PrepareSplice(second.RootRange(0, 0), new Block[] { new Paragraph("later edit") }).Apply();
        Action undo = () => bus.Undo(); undo.Should().Throw<HeaderFooterIntegrityException>();
        first.EnsureValidStructure(); first.OrderedBlocks.Should().Equal(resolvedRoots); first.Paragraphs[0].PlainText.Should().Be(text);
        second.EnsureValidStructure(); second.Paragraphs[0].PlainText.Should().Be("later edit");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SectionBreaksRetainCanonicalOwnedStoriesInCloneAndMerge(bool merge)
    {
        var source = Mixed(); var doc = Body(); var section = new Paragraph("section") { SectionBreak = new Section(new PageSettings()) }; section.SectionBreak.HeadersFooters.FirstFooter = source; doc.Blocks.Add(section);
        var result = merge ? MailMerge.MergeRecord(doc, new Dictionary<string, string>()).Blocks : DocumentModelCloner.CloneBlocks(doc, RevisionClonePolicy.Preserve);
        AssertGraph(source, ((Paragraph)result[1]).SectionBreak!.HeadersFooters.FirstFooter!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneOperationPreservesOrderedSharingAcrossSectionShellsButNewOperationsStayIndependent(bool merge)
    {
        var story = Mixed(); var doc = Body(); doc.Header = story;
        var first = new Paragraph("one") { SectionBreak = new Section(new PageSettings()) }; first.SectionBreak.HeadersFooters.Footer = story;
        var second = new Paragraph("two") { SectionBreak = new Section(new PageSettings()) }; second.SectionBreak.HeadersFooters.FirstHeader = story;
        doc.Blocks.Add(first); doc.Blocks.Add(second);
        if (merge)
        {
            var one = MailMerge.MergeRecord(doc, new Dictionary<string, string> { ["Name"] = "one" });
            var two = MailMerge.MergeRecord(doc, new Dictionary<string, string> { ["Name"] = "two" });
            one.Header.Should().BeSameAs(((Paragraph)one.Blocks[1]).SectionBreak!.HeadersFooters.Footer).And.BeSameAs(((Paragraph)one.Blocks[2]).SectionBreak!.HeadersFooters.FirstHeader);
            one.Header!.Paragraphs[0].PlainText.Should().Be("root one"); two.Header!.Paragraphs[0].PlainText.Should().Be("root two"); one.Header.Should().NotBeSameAs(two.Header);
            story.Paragraphs[0].PlainText.Should().Be("root «Name»");
        }
        else
        {
            var one = DocumentModelCloner.CloneBlocks(doc, RevisionClonePolicy.Preserve); var two = DocumentModelCloner.CloneBlocks(doc, RevisionClonePolicy.Preserve);
            var oneStory = ((Paragraph)one[1]).SectionBreak!.HeadersFooters.Footer!; var twoStory = ((Paragraph)two[1]).SectionBreak!.HeadersFooters.Footer!;
            oneStory.Should().BeSameAs(((Paragraph)one[2]).SectionBreak!.HeadersFooters.FirstHeader).And.NotBeSameAs(twoStory);
            oneStory.Paragraphs[0].Runs[0].Text = "changed"; twoStory.Paragraphs[0].PlainText.Should().Be("root «Name»"); story.Paragraphs[0].PlainText.Should().Be("root «Name»");
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CrossStoryTableOwnershipIsRejectedBeforeAnyBulkMutation(bool bodyOwner, bool coordinator)
    {
        var table = Table.Create(2, 1); var removedRow = table.Rows[0]; removedRow.RowRevision = RevisionKind.Deleted;
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("header"), table });
        var doc = Body(); var bodyRun = ((Paragraph)doc.Blocks[0]).Runs[0]; bodyRun.Revision = RevisionKind.Inserted; doc.Header = story;
        HeaderFooter? second = null;
        if (bodyOwner) doc.Blocks.Add(table);
        else { second = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("footer"), table }); doc.Footer = second; }
        var flat = story.Paragraphs.ToArray(); var rows = table.Rows.ToArray(); var bus = new DocumentCommandBus(new Context(doc));
        Action resolve = coordinator ? () => RevisionResolutionCoordinator.AcceptAll(bus, doc) : () => TrackChanges.AcceptAll(doc);
        var error = resolve.Should().Throw<HeaderFooterIntegrityException>().Which;
        bodyRun.Revision.Should().Be(RevisionKind.Inserted); table.Rows.Should().Equal(rows); removedRow.RowRevision.Should().Be(RevisionKind.Deleted);
        story.EnsureValidStructure(); second?.EnsureValidStructure(); story.Paragraphs.Should().Equal(flat); bus.CanUndo.Should().BeFalse(); error.Reason.Should().Be("CrossStoryOwnership");
    }

    [Fact]
    public void SharedOrderedFieldsAndPromptsAreMaterializedOnceAcrossSectionShells()
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.ComplexFieldRun(" MERGEFIELD Name ", "cached")); paragraph.Runs.Add(Run.ComplexFieldRun(" FILLIN \"Prompt\" ", "cached"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { paragraph }); var doc = Body(); doc.Header = story; doc.Footer = story;
        var section = new Paragraph("section") { SectionBreak = new Section(new PageSettings()) }; section.SectionBreak.HeadersFooters.FirstHeader = story; doc.Blocks.Add(section);
        var calls = 0; var state = new MergeState { RecordPromptResolver = (_, _) => { calls++; return "«Other»"; } };
        var merged = MailMerge.MergeRecordWithRules(doc, new Dictionary<string, string> { ["Name"] = "«Other»", ["Other"] = "wrong second substitution" }, state, 1);
        calls.Should().Be(1); merged.Header.Should().BeSameAs(merged.Footer).And.BeSameAs(((Paragraph)merged.Blocks[1]).SectionBreak!.HeadersFooters.FirstHeader);
        merged.Header!.Paragraphs.Single().PlainText.Should().Be("«Other»«Other»"); paragraph.Runs.Should().OnlyContain(r => r.ComplexField != null && r.Text == "cached");
    }

    [Fact]
    public void DetachedRestoreNodesAreValidatedBeforeAnyOrderedOrLegacyContentRestore()
    {
        var removed = new Paragraph("removed") { MarkRevision = RevisionKind.Deleted };
        var first = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("first") { MarkRevision = RevisionKind.Deleted }, new Paragraph("tail") });
        var second = HeaderFooter.FromOrderedBlocks(new Block[] { removed, new Paragraph("second") });
        var doc = Body(); var bodyRun = ((Paragraph)doc.Blocks[0]).Runs[0]; bodyRun.Revision = RevisionKind.Inserted; doc.Header = first; doc.Footer = second;
        var bus = new DocumentCommandBus(new Context(doc)); RevisionResolutionCoordinator.AcceptAll(bus, doc).Should().BeTrue(); var roots = first.OrderedBlocks!.ToArray();
        removed.BlockCustomXml = new BlockCustomXml("changed detached owner", "urn:test");
        Action undo = () => bus.Undo(); undo.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StagedStructureChanged");
        bodyRun.Revision.Should().Be(RevisionKind.None); first.EnsureValidStructure(); first.OrderedBlocks.Should().Equal(roots); first.Paragraphs.Single().PlainText.Should().Be("firsttail"); second.EnsureValidStructure();
    }

    private static HeaderFooter Mixed()
    {
        var control = new BlockContentControl(BlockContentControlKind.RichText, Tag: "group"); var custom = new BlockCustomXml("group", "urn:test", "<properties/>");
        var first = new Paragraph("root «Name»") { StyleId = "Root", BlockContentControl = control }; first.BookmarkNames.Add("RootMark");
        var outer = Table.Create(1, 1); outer.BlockContentControl = control; outer.Rows[0].HeightPt = 29; var cell = outer.Rows[0].Cells[0]; cell.ShadingColorHex = "#AABBCC";
        cell.Paragraphs[0].Runs.Add(new Run("before")); cell.Paragraphs.Add(new Paragraph("after")); var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var empty = new Paragraph { BlockCustomXml = custom, StyleId = "AuthoredEmpty", MarkFormatting = RunFormatting.Default with { Bold = true } };
        var second = Table.Create(1, 1); second.BlockCustomXml = custom; second.Rows[0].Cells[0].ShadingColorHex = "#DDEEFF";
        return HeaderFooter.FromOrderedBlocks(new Block[] { first, outer, empty, second, new Paragraph("tail") });
    }
    private static void AssertGraph(HeaderFooter source, HeaderFooter clone)
    {
        clone.HasOrderedBlocks.Should().BeTrue(); clone.EnsureValidStructure(); source.EnsureValidStructure();
        clone.OrderedBlocks!.Select(x => x.GetType()).Should().Equal(source.OrderedBlocks!.Select(x => x.GetType()));
        clone.Paragraphs.Distinct(ReferenceEqualityComparer.Instance).Count().Should().Be(clone.Paragraphs.Count);
        clone.Paragraphs.Zip(source.Paragraphs).Should().OnlyContain(pair => !ReferenceEquals(pair.First, pair.Second));
        clone.OrderedBlocks![0].BlockContentControl.Should().BeSameAs(clone.OrderedBlocks![1].BlockContentControl);
        clone.OrderedBlocks![0].BlockContentControl.Should().NotBeSameAs(source.OrderedBlocks![0].BlockContentControl);
        clone.OrderedBlocks![2].BlockCustomXml.Should().BeSameAs(clone.OrderedBlocks![3].BlockCustomXml);
        clone.OrderedBlocks![2].BlockCustomXml.Should().NotBeSameAs(source.OrderedBlocks![2].BlockCustomXml);
        clone.Paragraphs[0].StyleId.Should().Be("Root"); clone.Paragraphs[0].BookmarkNames.Should().Contain("RootMark"); clone.Paragraphs[4].Runs.Should().BeEmpty(); clone.Paragraphs[4].StyleId.Should().Be("AuthoredEmpty"); clone.Paragraphs[4].MarkFormatting!.Bold.Should().BeTrue();
        var outer = (Table)clone.OrderedBlocks![1]; var cell = outer.Rows[0].Cells[0]; outer.Rows[0].HeightPt.Should().Be(29); cell.ShadingColorHex.Should().Be("#AABBCC"); cell.NestedTableParagraphOffsets.Should().Equal(1);
        clone.Paragraphs.Should().Equal((Paragraph)clone.OrderedBlocks![0], cell.Paragraphs[0], cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0], cell.Paragraphs[1], (Paragraph)clone.OrderedBlocks![2], ((Table)clone.OrderedBlocks![3]).Rows[0].Cells[0].Paragraphs[0], (Paragraph)clone.OrderedBlocks![4]);
    }
    private static TextDocument Body() { var doc = new TextDocument(); doc.Blocks.Add(new Paragraph("body")); return doc; }
    private static RevisionKind Drop(bool accept) => accept ? RevisionKind.Deleted : RevisionKind.Inserted;
    private static HeaderFooter? Get(SectionHeadersFooters s, int i) => i switch { 0 => s.Header, 1 => s.Footer, 2 => s.EvenHeader, 3 => s.EvenFooter, 4 => s.FirstHeader, _ => s.FirstFooter };
    private static void Set(SectionHeadersFooters s, int i, HeaderFooter h) { switch(i) { case 0: s.Header=h; break; case 1: s.Footer=h; break; case 2: s.EvenHeader=h; break; case 3: s.EvenFooter=h; break; case 4: s.FirstHeader=h; break; default: s.FirstFooter=h; break; } }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
