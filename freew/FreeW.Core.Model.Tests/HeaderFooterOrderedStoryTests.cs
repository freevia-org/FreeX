namespace FreeW.Core.Model.Tests;

public sealed class HeaderFooterOrderedStoryTests
{
    private static HeaderFooter Ordered(params Block[] roots) => HeaderFooter.FromOrderedBlocks(roots);

    [Fact]
    public void MixedRootsPreserveAuthoredEmptyParagraphsAndTwoDistinctTables()
    {
        var before = new Paragraph("before"); var empty = new Paragraph { StyleId = "Footer" };
        var first = Table.Create(1, 1); var second = Table.Create(1, 1);
        var after = new Paragraph("after");
        var story = Ordered(before, first, empty, second, after);
        ((IReadOnlyList<Block>)story.OrderedBlocks!).Should().Equal(before, first, empty, second, after);
        ((HeaderFooter)story).Paragraphs.Should().Equal(before, first.Rows[0].Cells[0].Paragraphs[0], empty, second.Rows[0].Cells[0].Paragraphs[0], after);
        ((HeaderFooter)story).Table.Should().BeNull();
        ((bool)story.HasOrderedBlocks).Should().BeTrue();
        HeaderFooterTableParagraphMap.AreInSameCell(story, 1, 3).Should().BeFalse();
        HeaderFooterTableParagraphMap.CanSplice(story, 1, 2).Should().BeFalse();
    }

    [Fact]
    public void SoleTableAliasRetainsAdjacentStyledRunlessRootsAndLegacyEmptiness()
    {
        var empty = new Paragraph { StyleId = "Header" }; var table = Table.Create(1, 1);
        var story = Ordered(empty, table, new Paragraph());
        story.Table.Should().BeSameAs(table); story.IsEmpty.Should().BeTrue(); story.HasContent.Should().BeTrue();
        Action clear = () => story.Table = null; clear.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RootReadViewAndInputSequenceCannotMutatePrivateCanonicalRoots()
    {
        var paragraph = new Paragraph("kept"); Block[] input = [paragraph];
        var story = Ordered(input); input[0] = new Paragraph("external");
        var roots = (IReadOnlyList<Block>)story.OrderedBlocks!;
        roots.Should().Equal(paragraph); roots.Should().NotBeOfType<List<Block>>();
        Action replace = () => ((IList<Block>)roots)[0] = new Paragraph("invalid");
        replace.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void NestedTableTraversalAndAddressPreserveActualContainerAndBarrier()
    {
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        var before = cell.Paragraphs[0]; var after = new Paragraph("after"); cell.Paragraphs.Add(after);
        var nested = Table.Create(1, 1); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var story = Ordered(outer);
        ((HeaderFooter)story).Paragraphs.Should().Equal(before, nested.Rows[0].Cells[0].Paragraphs[0], after);
        var address = story.ResolveParagraph(1);
        ((int)address.Container.Path.Count).Should().Be(2);
        HeaderFooterTableParagraphMap.CanSplice((HeaderFooter)story, 0, 2).Should().BeFalse();
    }

    [Fact]
    public void RootSpliceUndoRedoPreservesExactNodesAndThePublicListInstance()
    {
        var original = new Paragraph("old"); var table = Table.Create(1, 1); var story = Ordered(original, table);
        var flat = ((HeaderFooter)story).Paragraphs; var first = new Paragraph("first"); var second = new Paragraph("second");
        var receipt = story.PrepareParagraphSplice(story.ResolveParagraph(0), 1, new Paragraph[] { first, second }).Apply();
        flat.Should().Equal(first, second, table.Rows[0].Cells[0].Paragraphs[0]);
        receipt.Undo(); flat.Should().Equal(original, table.Rows[0].Cells[0].Paragraphs[0]);
        receipt.Redo(); ((HeaderFooter)story).Paragraphs.Should().BeSameAs(flat); flat[0].Should().BeSameAs(first);
    }

    [Fact]
    public void CellSpliceUpdatesNestedOffsetsAndUndoRestoresTheOriginalRawHints()
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; var original = cell.Paragraphs[0];
        var nested = Table.Create(1, 1); cell.NestedTables.Add(nested); // missing hint means before paragraphs
        var story = Ordered(table); var address = story.ResolveParagraph(1);
        var first = new Paragraph("first"); var second = new Paragraph("second");
        var receipt = story.PrepareParagraphSplice(address, 1, new Paragraph[] { first, second }).Apply();
        cell.Paragraphs.Should().Equal(first, second); cell.NestedTableParagraphOffsets.Should().Equal(0);
        receipt.Undo(); cell.Paragraphs.Should().Equal(original); cell.NestedTableParagraphOffsets.Should().BeEmpty();
        ((HeaderFooter)story).Paragraphs[1].Should().BeSameAs(original);
    }

    [Fact]
    public void PreparedPlanIsStaleAfterAnotherMutationAndCannotPartiallyApply()
    {
        var first = new Paragraph("first"); var story = Ordered(first);
        var stale = story.PrepareParagraphSplice(story.ResolveParagraph(0), 1, new Paragraph[] { new("stale") });
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { new Paragraph("inserted") }).Apply();
        Action apply = () => stale.Apply(); apply.Should().Throw<InvalidOperationException>();
        ((HeaderFooter)story).Paragraphs.Select(p => p.PlainText).Should().Equal("inserted", "first");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutOfBandFlatOrTopologyMutationIsRejectedWithoutReconciliation(bool topology)
    {
        var table = Table.Create(1, 1); var story = Ordered(table); var ordered = story;
        if (topology) table.Rows.Add(new TableRow()); else story.Paragraphs.Clear();
        var diagnostic = ordered.ValidateStructure();
        diagnostic.IsValid.Should().BeFalse(); diagnostic.Path.Should().NotBeNullOrEmpty();
        if (!topology) diagnostic.Expected.Should().BeSameAs(table.Rows[0].Cells[0].Paragraphs[0]);
        Action validate = () => ordered.EnsureValidStructure(); validate.Should().Throw<InvalidOperationException>();
        if (topology) table.Rows.Should().HaveCount(2); else story.Paragraphs.Should().BeEmpty();
    }

    [Fact]
    public void ParagraphSpliceCannotJoinAcrossAnEmptyTableOrEraseTheLastCellParagraph()
    {
        var story = Ordered(new Paragraph("first"), new Table(), new Paragraph("second"));
        Action cross = () => story.PrepareParagraphSplice(story.ResolveParagraph(0), 2, Array.Empty<Paragraph>());
        cross.Should().Throw<InvalidOperationException>();
        var table = Table.Create(1, 1); var cellStory = Ordered(table);
        Action empty = () => cellStory.PrepareParagraphSplice(cellStory.ResolveParagraph(0), 1, Array.Empty<Paragraph>());
        empty.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void DuplicateOwnershipAndCyclesAreRejectedWithoutChangingSuppliedNodes()
    {
        var paragraph = new Paragraph("same"); Action duplicate = () => Ordered(paragraph, paragraph);
        duplicate.Should().Throw<InvalidOperationException>(); paragraph.PlainText.Should().Be("same");
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].NestedTables.Add(table);
        Action cycle = () => Ordered(table); cycle.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void IdentityAddressesSurviveUnrelatedRootsRowsAndCellsButNotMovesToAnotherParent()
    {
        var table = Table.Create(1, 1); var row = table.Rows[0]; var cell = row.Cells[0]; var paragraph = cell.Paragraphs[0];
        var story = Ordered(table); var address = story.ResolveParagraph(0); var tableAddress = story.ResolveTable(table);
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { new Paragraph("before") }).Apply();
        var added = Table.Create(1, 1).Rows[0];
        story.PrepareRowsSplice(tableAddress, 0, 0, new[] { added }).Apply();
        story.PrepareCellsSplice(story.ResolveRow(row), 0, 0, new[] { new TableCell("left") }).Apply();
        story.TryGetFlatIndex(address, out var flat).Should().BeTrue(); story.Paragraphs[flat].Should().BeSameAs(paragraph);
        var removed = story.PrepareCellsSplice(story.ResolveRow(row), 1, 1, Array.Empty<TableCell>()).Apply();
        story.TryGetFlatIndex(address, out _).Should().BeFalse();
        removed.Undo(); story.TryGetFlatIndex(address, out _).Should().BeTrue();
        var foreign = Ordered(new Paragraph("foreign")); foreign.TryGetFlatIndex(address, out _).Should().BeFalse();
    }

    [Fact]
    public void BatchEditsTwoCellsAtomicallyAndRejectsAnInvalidOrRemovedParticipant()
    {
        var table = Table.Create(1, 2); var first = table.Rows[0].Cells[0]; var second = table.Rows[0].Cells[1];
        var p0 = first.Paragraphs[0]; var p1 = second.Paragraphs[0]; var story = Ordered(table);
        var r0 = story.CellRange(story.ResolveParagraph(0).Container, 0, 1);
        var r1 = story.CellRange(story.ResolveParagraph(1).Container, 0, 1);
        var a = new Paragraph("a"); var b = new Paragraph("b");
        Action invalid = () => story.PrepareBatch(new[] { HeaderFooterEditRequest.Splice(r0, new Block[] { a }), HeaderFooterEditRequest.Splice(r1, Array.Empty<Block>()) });
        invalid.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(p0, p1);
        Action removed = () => story.PrepareBatch(new[] { HeaderFooterEditRequest.Splice(story.RootRange(0, 1), Array.Empty<Block>()), HeaderFooterEditRequest.Splice(r0, new Block[] { a }) });
        removed.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(p0, p1);
        var receipt = story.PrepareBatch(new[] { HeaderFooterEditRequest.Splice(r0, new Block[] { a }), HeaderFooterEditRequest.Splice(r1, new Block[] { b }) }).Apply();
        story.Paragraphs.Should().Equal(a, b); first.Paragraphs.Should().Equal(a); second.Paragraphs.Should().Equal(b);
        receipt.Undo(); story.Paragraphs.Should().Equal(p0, p1); receipt.Redo(); story.Paragraphs.Should().Equal(a, b);
    }

    [Fact]
    public void DisjointRootBatchUsesOnePreStateAndRejectsOverlaps()
    {
        var p0 = new Paragraph("0"); var p1 = new Paragraph("1"); var p2 = new Paragraph("2"); var story = Ordered(p0, p1, p2);
        var first = HeaderFooterEditRequest.Splice(story.RootRange(0, 1), new Block[] { new Paragraph("a"), new Paragraph("b") });
        var last = HeaderFooterEditRequest.Splice(story.RootRange(2, 1), Array.Empty<Block>());
        Action overlap = () => story.PrepareBatch(new[] { first, HeaderFooterEditRequest.Splice(story.RootRange(0, 2), Array.Empty<Block>()) });
        overlap.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(p0, p1, p2);
        var receipt = story.PrepareBatch(new[] { first, last }).Apply(); story.Paragraphs.Select(p => p.PlainText).Should().Equal("a", "b", "1");
        receipt.Undo(); story.Paragraphs.Should().Equal(p0, p1, p2);
    }

    [Fact]
    public void WrapperGroupsArePreservedAndParagraphJoinsCannotCrossThem()
    {
        var control = new BlockContentControl(BlockContentControlKind.RichText, Tag: "group");
        var first = new Paragraph("first") { BlockContentControl = control }; var second = new Paragraph("second");
        var story = Ordered(first, second);
        Action merge = () => story.PrepareParagraphSplice(story.ResolveParagraph(0), 2, new[] { new Paragraph("merged") });
        merge.Should().Throw<HeaderFooterIntegrityException>();
        Action splitWrapper = () => Ordered(first, second, new Paragraph("third") { BlockContentControl = control });
        splitWrapper.Should().Throw<HeaderFooterIntegrityException>();
        Action nested = () => Ordered(new Paragraph("nested") { BlockContentControl = control with { Parent = control } });
        nested.Should().Throw<HeaderFooterIntegrityException>();
        var clone = new Paragraph("replacement") { BlockContentControl = control };
        var receipt = story.PrepareParagraphSplice(story.ResolveParagraph(0), 1, new[] { clone }).Apply();
        clone.BlockContentControl.Should().BeSameAs(control); receipt.Undo(); story.Paragraphs[0].Should().BeSameAs(first);
    }

    [Fact]
    public void PreparedReplacementAndDetachedUndoNodesCannotBeSilentlyReconciled()
    {
        var story = Ordered(new Paragraph("first")); var replacement = Table.Create(1, 1);
        var edit = story.PrepareSplice(story.RootRange(0, 1), new Block[] { replacement });
        replacement.Rows[0].Cells.Add(new TableCell("new"));
        Action apply = () => edit.Apply(); apply.Should().Throw<HeaderFooterIntegrityException>();
        story.Paragraphs.Single().PlainText.Should().Be("first"); replacement.Rows[0].Cells.Should().HaveCount(2);
        var table = Table.Create(1, 1); var tableStory = Ordered(table);
        var receipt = tableStory.PrepareSplice(tableStory.RootRange(0, 1), Array.Empty<Block>()).Apply();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("external"));
        Action undo = () => receipt.Undo(); undo.Should().Throw<HeaderFooterIntegrityException>();
        tableStory.Paragraphs.Should().BeEmpty(); table.Rows[0].Cells[0].Paragraphs.Should().HaveCount(2);
    }

    [Fact]
    public void OrderedCoreCommandSpliceRedoReusesFactoryResultAndUndoUsesOriginalTarget()
    {
        var original = new Paragraph("original"); var story = Ordered(original); var document = TextDocument.CreateEmpty(); document.Header = story;
        var bus = new DocumentCommandBus(new Context(document)); var calls = 0; var replacement = new Paragraph("replacement");
        bus.Execute(new SpliceHeaderFooterParagraphsCommand(0, true, 0, 0, () => { calls++; return new[] { replacement }; }));
        story.Paragraphs.Single().Should().BeSameAs(replacement); bus.Undo().Should().BeTrue(); story.Paragraphs.Single().Should().BeSameAs(original);
        bus.Redo().Should().BeTrue(); calls.Should().Be(1); story.Paragraphs.Single().Should().BeSameAs(replacement);
        bus.Undo();
        bus.Execute(new EditHeaderFooterParagraphCommand(0, true, 0, 0, paragraph => paragraph.Runs.Add(new Run("x"))));
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { new Paragraph("before") }).Apply();
        bus.Undo().Should().BeTrue(); original.PlainText.Should().Be("original"); story.Paragraphs[0].PlainText.Should().Be("before");
    }

    [Fact]
    public void OrderedBlankRootsAndRunlessAuthoredParagraphHaveDistinctContentSemantics()
    {
        var blank = Ordered(); blank.HasContent.Should().BeFalse(); blank.IsEmpty.Should().BeTrue(); blank.HasOrderedBlocks.Should().BeTrue();
        var authored = Ordered(new Paragraph()); authored.HasContent.Should().BeTrue(); authored.IsEmpty.Should().BeTrue();
        var legacy = new HeaderFooter(); legacy.Paragraphs.Add(new Paragraph()); legacy.HasContent.Should().BeFalse();
    }

    [Fact]
    public void EnsureOrderedBlankUsesCentralMutationAndRetainsModeAcrossUndoRedo()
    {
        var story = Ordered(); var document = TextDocument.CreateEmpty(); document.Header = story;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new EnsureHeaderFooterCommand(false));
        document.Header.Should().BeSameAs(story); story.HasOrderedBlocks.Should().BeTrue();
        var created = story.Paragraphs.Single(); bus.Undo().Should().BeTrue(); story.OrderedBlocks.Should().BeEmpty();
        bus.Redo().Should().BeTrue(); story.Paragraphs.Single().Should().BeSameAs(created);
    }

    [Fact]
    public void UndoDoesNotReviveOldPreparedGenerations()
    {
        var original = new Paragraph("original"); var story = Ordered(original);
        var oldPlan = story.PrepareParagraphSplice(story.ResolveParagraph(0), 1, new[] { new Paragraph("old plan") });
        var receipt = story.PrepareSplice(story.RootRange(0, 0), new Block[] { new Paragraph("temporary") }).Apply();
        receipt.Undo(); story.Paragraphs.Should().Equal(original);
        Action stale = () => oldPlan.Apply(); stale.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StalePlan");
    }

    [Theory]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    [InlineData(false, "add")]
    [InlineData(true, "add")]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    public void DetachedParagraphCannotReuseAnAddressUnderAnotherWrapper(bool customXml, string change)
    {
        var paragraph = new Paragraph("text");
        if (change != "add") SetWrapper(paragraph, customXml);
        var story = Ordered(paragraph); var address = story.ResolveParagraph(0);
        story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply();
        if (change == "remove") { paragraph.BlockContentControl = null; paragraph.BlockCustomXml = null; }
        else SetWrapper(paragraph, customXml); // new wrapper instance, deliberately value-equal
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { paragraph }).Apply();
        story.ValidateStructure().IsValid.Should().BeTrue();
        story.TryGetFlatIndex(address, out _).Should().BeFalse("the original wrapper owner no longer owns this paragraph");
        Action edit = () => story.PrepareParagraphSplice(address, 1, new[] { new Paragraph("wrong owner") });
        edit.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StaleAddress");
        story.Paragraphs.Single().Should().BeSameAs(paragraph); paragraph.PlainText.Should().Be("text");
    }

    public static IEnumerable<object[]> WrapperAddressCases()
    {
        foreach (var custom in new[] { false, true })
        foreach (var position in new[] { "direct", "outer", "inner" })
        foreach (var kind in new[] { "paragraph", "container", "table", "row" }) yield return new object[] { custom, position, kind };
    }

    [Theory]
    [MemberData(nameof(WrapperAddressCases))]
    public void DetachedTableWrapperChangeInvalidatesDirectAndAncestorAddressKinds(bool customXml, string position, string kind)
    {
        var outer = Table.Create(1, 1); var nested = Table.Create(1, 1);
        outer.Rows[0].Cells[0].NestedTables.Add(nested);
        var target = position == "direct" ? outer : nested;
        SetWrapper(position == "inner" ? nested : outer, customXml);
        var story = Ordered(outer); var paragraph = target.Rows[0].Cells[0].Paragraphs[0];
        var paragraphAddress = story.ResolveParagraph(story.Paragraphs.IndexOf(paragraph));
        var cellAddress = paragraphAddress.Container; var tableAddress = story.ResolveTable(target); var rowAddress = story.ResolveRow(target.Rows[0]);
        story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply();
        SetWrapper(position == "inner" ? nested : outer, customXml);
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { outer }).Apply();
        story.EnsureValidStructure();
        if (kind == "paragraph") story.TryGetFlatIndex(paragraphAddress, out _).Should().BeFalse();
        else
        {
            Action use = kind switch
            {
                "container" => () => story.CellRange(cellAddress, 0, 1),
                "table" => () => story.RowsRequest(tableAddress, 0, 0, Array.Empty<TableRow>()),
                _ => () => story.CellsRequest(rowAddress, 0, 0, Array.Empty<TableCell>())
            };
            use.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StaleAddress");
        }
        story.OrderedBlocks.Should().Equal(outer); story.Paragraphs.Should().Contain(paragraph);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoreParagraphUndoCannotEditAReinsertedParagraphOwnedByAnotherWrapper(bool customXml)
    {
        var paragraph = new Paragraph("original"); SetWrapper(paragraph, customXml);
        var story = Ordered(paragraph); var document = TextDocument.CreateEmpty(); document.Header = story;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new EditHeaderFooterParagraphCommand(0, true, 0, 0, p => { p.Runs.Clear(); p.Runs.Add(new Run("edited")); }));
        story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply(); SetWrapper(paragraph, customXml);
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { paragraph }).Apply();
        Action undo = () => bus.Undo();
        undo.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StaleAddress");
        paragraph.PlainText.Should().Be("edited"); story.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameOwnerUndoAndSiblingReorderKeepAddressesLiveWithoutInvalidatingTextFormatting(bool customXml)
    {
        var table = Table.Create(1, 1); var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        SetWrapper(table, customXml); SetWrapper(paragraph, customXml);
        var story = Ordered(table); var p = story.ResolveParagraph(0); var t = story.ResolveTable(table); var row = story.ResolveRow(table.Rows[0]);
        var removal = story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply();
        paragraph.Runs.Add(new Run("text", RunFormatting.Default with { Bold = true })); paragraph.StyleId = "style";
        removal.Undo();
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { new Paragraph("before") }).Apply();
        story.PrepareBatch(new[] { HeaderFooterEditRequest.Splice(story.RootRange(0, 0), new Block[] { table }), HeaderFooterEditRequest.Splice(story.RootRange(1, 1), Array.Empty<Block>()) }).Apply();
        story.TryGetFlatIndex(p, out var index).Should().BeTrue(); story.Paragraphs[index].Should().BeSameAs(paragraph);
        story.CellRange(p.Container, 0, 1).Count.Should().Be(1);
        story.RowsRequest(t, 0, 0, Array.Empty<TableRow>()).Should().NotBeNull();
        story.CellsRequest(row, 0, 0, Array.Empty<TableCell>()).Should().NotBeNull();
        paragraph.PlainText.Should().Be("text"); paragraph.Runs[0].Formatting.Bold.Should().BeTrue();
    }

    [Theory]
    [InlineData("blocks")]
    [InlineData("rows")]
    [InlineData("cells")]
    public void PreparedRequestsStayStaleAfterCentralDetachAndRewrap(string kind)
    {
        var table = Table.Create(1, 1); SetWrapper(table, false); var story = Ordered(table);
        var request = kind switch
        {
            "blocks" => HeaderFooterEditRequest.Splice(story.CellRange(story.ResolveParagraph(0).Container, 0, 0), Array.Empty<Block>()),
            "rows" => story.RowsRequest(story.ResolveTable(table), 0, 0, Array.Empty<TableRow>()),
            _ => story.CellsRequest(story.ResolveRow(table.Rows[0]), 0, 0, Array.Empty<TableCell>())
        };
        story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply(); SetWrapper(table, false);
        story.PrepareSplice(story.RootRange(0, 0), new Block[] { table }).Apply();
        Action stale = () => story.PrepareBatch(new[] { request });
        stale.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StalePlan");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InvalidNestedCellCaptureKeepsItsLocationAndOwnerDiagnostic(bool badOffset, bool checkOwner)
    {
        var outer = Table.Create(1, 1); var nested = Table.Create(1, 1); outer.Rows[0].Cells[0].NestedTables.Add(nested);
        var story = Ordered(outer); var broken = nested.Rows[0].Cells[0];
        if (badOffset) { broken.NestedTables.Add(Table.Create(1, 1)); broken.NestedTableParagraphOffsets.Add(9); }
        else broken.Paragraphs.Clear();
        var diagnostic = story.ValidateStructure(); diagnostic.IsValid.Should().BeFalse();
        if (checkOwner)
            diagnostic.Owner.Should().BeSameAs(broken);
        else
            diagnostic.Path.Should().Be("roots/0/rows/0/cells/0/blocks/0/rows/0/cells/0/" + (badOffset ? "nestedTableOffsets/0" : "paragraphs"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidCellPayloadAndEnsureExceptionPreserveTheSameDiagnosticContext(bool badOffset)
    {
        var table = Table.Create(1, 1); var story = Ordered(table); var cell = table.Rows[0].Cells[0];
        if (badOffset) { cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(9); }
        else cell.Paragraphs.Clear();
        var validation = story.ValidateStructure(); validation.IsValid.Should().BeFalse(); validation.Owner.Should().BeSameAs(cell);
        validation.Expected.Should().Be(badOffset ? "0..0" : "at least one paragraph"); validation.Actual.Should().Be(badOffset ? 9 : 0);
        Action ensure = () => story.EnsureValidStructure(); var error = ensure.Should().Throw<HeaderFooterIntegrityException>().Which;
        error.Path.Should().Be(validation.Path); error.Owner.Should().BeSameAs(cell);
        error.Expected.Should().Be(validation.Expected); error.Actual.Should().Be(validation.Actual);
    }

    private static void SetWrapper(Block block, bool customXml)
    {
        block.BlockContentControl = customXml ? null : new BlockContentControl(BlockContentControlKind.RichText, Tag: "owner");
        block.BlockCustomXml = customXml ? new BlockCustomXml("owner", "urn:test") : null;
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }

    [Fact]
    public void LegacyCustomFlatOrderAndTableAssignmentRemainUntouched()
    {
        var table = Table.Create(1, 2); var first = table.Rows[0].Cells[0].Paragraphs[0]; var second = table.Rows[0].Cells[1].Paragraphs[0];
        var extra = new Paragraph("extra"); var story = new HeaderFooter { Table = table }; var flat = story.Paragraphs;
        flat.AddRange([second, extra, first]);
        var clone = DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!;
        clone.Paragraphs.Select(p => p.PlainText).Should().Equal("", "extra", "");
        story.Table = null; story.Paragraphs.Should().BeSameAs(flat).And.Equal(second, extra, first);
    }
}
