using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using PresentationSplice = FreeW.App.Presentation.DocumentView.SpliceHeaderFooterParagraphsCommand;

namespace FreeW.App.Presentation.Tests;

public sealed class HeaderFooterOrderedPresentationTests
{
    public static IEnumerable<object[]> Slots() => Enum.GetValues<HeaderFooterSlotKind>().Select(slot => new object[] { slot });
    public static IEnumerable<object[]> Barriers() => Slots().SelectMany(slot => new[] { "table", "cell", "nested", "wrapper" }.Select(barrier => new[] { slot[0], barrier }));
    public static IEnumerable<object[]> Dialogs() => Slots().SelectMany(slot => new[] { "page", "plain-date", "date-field", "complex-field" }.Select(operation => new[] { slot[0], operation }));

    [Theory]
    [MemberData(nameof(Slots))]
    public void ExistingSpliceCommandPreservesCanonicalRootsAndReceiptIdentityOnUndoRedo(HeaderFooterSlotKind slot)
    {
        var story = Mixed(); var document = Document(story, slot); var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs; var before = aliases.ToArray();
        var calls = 0; Paragraph? replacement = null;
        var command = new PresentationSplice(0, true, HeaderFooterDialogPlanner.CommandSlotIndexFor(slot), 0, 2,
            () => { calls++; replacement = new Paragraph("merged") { BlockContentControl = roots[0].BlockContentControl }; return new Paragraph[] { replacement! }; });
        var bus = new DocumentCommandBus(new Context(document)); bus.Execute(command);
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(replacement!, roots[2], roots[3], roots[4], roots[5]); story.Paragraphs.Should().BeSameAs(aliases);
        bus.Undo().Should().BeTrue(); story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(before);
        bus.Redo().Should().BeTrue(); story.EnsureValidStructure(); story.OrderedBlocks![0].Should().BeSameAs(replacement); calls.Should().Be(1);
        bus.Undo().Should().BeTrue(); story.Paragraphs.Should().Equal(before); calls.Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void OrderedDeletePlannerSplitsRootNestedAndMultipleTableOwnersWithoutSourceMutation(HeaderFooterSlotKind slot)
    {
        var story = Mixed(); var document = Document(story, slot); var aliases = story.Paragraphs.ToArray(); var text = aliases.Select(p => p.PlainText).ToArray();
        var plan = HeaderFooterTableTextPlanner.PlanDelete(story, new(new(0, 2), new(8, 2)));
        plan.Should().NotBeNull(); plan!.CellPlans.Select(p => p.FirstParagraphIndex).Should().Equal(0, 2, 3, 4, 5, 7, 8);
        plan.CellPlans.Select(p => p.RemoveCount).Should().Equal(2, 1, 1, 1, 1, 1, 1); plan.Caret.Should().Be(new HeaderFooterTextPosition(0, 2));
        story.EnsureValidStructure(); story.Paragraphs.Should().Equal(aliases); story.Paragraphs.Select(p => p.PlainText).Should().Equal(text);
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeSameAs(story);
    }

    [Theory]
    [MemberData(nameof(Barriers))]
    public void GenericOrderedDeleteNeverBuildsAJoinAcrossStructuralOrWrapperBarriers(HeaderFooterSlotKind slot, string barrier)
    {
        var story = Mixed(); var first = barrier switch { "table" => 1, "cell" => 4, "nested" => 2, _ => 0 };
        if (barrier == "wrapper") story = HeaderFooter.FromOrderedBlocks(new Block[]
        {
            new Paragraph("one") { BlockCustomXml = new("one", "urn:test") }, new Paragraph("two") { BlockCustomXml = new("two", "urn:test") }
        });
        _ = Document(story, slot); var roots = story.OrderedBlocks!.ToArray();
        HeaderFooterTextEditPlanner.PlanDelete(story, new(new(first, 1), new(first + 1, 1))).Should().BeNull();
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots);
    }

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void DialogInsertionUsesCanonicalRootAppendAndPreservesAuthoredBlankRoots(HeaderFooterSlotKind slot, string operation)
    {
        var story = operation == "page" ? Mixed() : HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); var document = Document(story, slot); var before = story.OrderedBlocks!.ToArray();
        var result = operation switch
        {
            "page" => HeaderFooterDialogPlanner.AddPageNumberToSlot(story),
            "plain-date" => HeaderFooterDialogPlanner.AppendPlainDateTimeToSlot(story, "2026-01-01"),
            "date-field" => HeaderFooterDialogPlanner.AppendFieldDateTimeToSlot(story, "DATE"),
            _ => HeaderFooterDialogPlanner.AppendComplexFieldToSlot(story, " FILENAME ")
        };
        result.Should().BeSameAs(story); story.EnsureValidStructure(); story.HasOrderedBlocks.Should().BeTrue(); story.OrderedBlocks!.Take(before.Length).Should().Equal(before);
        story.OrderedBlocks.Should().HaveCount(before.Length + 1); story.Paragraphs.Last().Should().BeSameAs(story.OrderedBlocks!.Last());
        if (operation == "page") { HeaderFooterDialogPlanner.AddPageNumberToSlot(story).Should().BeSameAs(story); story.OrderedBlocks.Should().HaveCount(before.Length + 1); }
        HeaderFooterDialogPlanner.GetSlot(document.FinalSectionHeadersFooters, slot).Should().BeSameAs(story);
    }

    [Fact]
    public void SameParagraphFieldDeletionKeepsExistingExpansionAndBookmarkSemantics()
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(new Run("pre", new RunFormatting { Bold = true }) { HyperlinkUrl = "https://example.test" });
        paragraph.Runs.Add(new Run("PAGE") { FieldKind = RunFieldKind.PageNumber }); paragraph.Runs.Add(new Run("post"));
        paragraph.BookmarkNames.Add("mark"); paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "mark")); paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, 3, "mark"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { paragraph });
        var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 4), new(0, 5)))!;
        plan.Caret.Should().Be(new HeaderFooterTextPosition(0, 3)); var replacement = plan.ReplacementParagraphs.Single(); replacement.PlainText.Should().Be("prepost");
        replacement.BookmarkNames.Should().Contain("mark"); replacement.BookmarkBoundaries.Select(b => b.Kind).Should().Equal(BookmarkBoundaryKind.Start, BookmarkBoundaryKind.End);
        replacement.Runs[0].Formatting.Bold.Should().BeTrue(); replacement.Runs[0].HyperlinkUrl.Should().Be("https://example.test"); paragraph.PlainText.Should().Be("prePAGEpost"); story.EnsureValidStructure();
    }

    [Fact]
    public void ExplicitPlainTextReplacementRemainsExplicitAndDoesNotFlattenTheSourceInPlace()
    {
        var source = Mixed(); var roots = source.OrderedBlocks!.ToArray(); var result = HeaderFooterDialogPlanner.BuildPlainTextHeaderFooter("replacement", source)!;
        result.Should().NotBeSameAs(source); result.Paragraphs.Single().PlainText.Should().Be("replacement"); source.EnsureValidStructure(); source.OrderedBlocks.Should().Equal(roots);
    }

    [Fact]
    public void LegacyCustomFlatOrderStillEditsItsActualTableCellAndUndoesExactly()
    {
        var table = Table.Create(1, 2); var left = table.Rows[0].Cells[0].Paragraphs[0]; left.Runs.Add(new Run("left")); var right = table.Rows[0].Cells[1].Paragraphs[0]; right.Runs.Add(new Run("right"));
        var story = new HeaderFooter { Table = table }; story.Paragraphs.AddRange(new[] { right, left }); var document = Document(story, HeaderFooterSlotKind.Header); var bus = new DocumentCommandBus(new Context(document)); var edited = new Paragraph("edited");
        bus.Execute(new PresentationSplice(0, true, 0, 0, 1, () => new[] { edited })); story.Paragraphs.Should().Equal(edited, left); table.Rows[0].Cells[1].Paragraphs.Should().Equal(edited);
        bus.Undo().Should().BeTrue(); story.Paragraphs.Should().Equal(right, left); table.Rows[0].Cells[1].Paragraphs.Should().Equal(right); story.HasOrderedBlocks.Should().BeFalse();
    }

    [Theory]
    [InlineData("selection", false)]
    [InlineData("selection", true)]
    [InlineData("visual", false)]
    [InlineData("visual", true)]
    [InlineData("text", false)]
    [InlineData("text", true)]
    [InlineData("table", false)]
    [InlineData("table", true)]
    [InlineData("field", false)]
    [InlineData("field", true)]
    public void OrderedReadAndPlanningBoundariesRejectInconsistentAliasesBeforeAnyWrite(string operation, bool clear)
    {
        var story = Mixed(); var doc = Document(story, HeaderFooterSlotKind.Header);
        if (clear) story.Paragraphs.Clear(); else story.Paragraphs.Reverse(); var before = story.Paragraphs.ToArray();
        Action read = operation switch
        {
            "selection" => () => HeaderFooterTextSelectionPlanner.Normalize(story, new(0, 0), new(1, 1)),
            "visual" => () => HeaderFooterVisualPlanner.ResolveLineText(story, new(doc, "1", 1, 1, 1)),
            "text" => () => HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 0), new(1, 1))),
            "table" => () => HeaderFooterTableTextPlanner.PlanDelete(story, new(new(0, 0), new(1, 1))),
            _ => () => HeaderFooterDialogPlanner.AddPageNumberToSlot(story)
        };
        read.Should().Throw<HeaderFooterIntegrityException>(); story.Paragraphs.Should().Equal(before);
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void OrderedBatchDeletePublishesAllSegmentsAsOneUndoEntryAndKeepsNontextRoots(HeaderFooterSlotKind slot)
    {
        var story = Mixed(); var doc = Document(story, slot); var roots = story.OrderedBlocks!.ToArray(); var before = story.Paragraphs.ToArray(); var aliasList = story.Paragraphs;
        var plan = HeaderFooterTableTextPlanner.PlanDelete(story, new(new(0, 2), new(8, 2)))!;
        var command = PresentationSplice.ForOrderedDeletePlan(0, true, slot, plan); var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(command);
        AssertAfter(); command.ResultCaret.Should().Be(new HeaderFooterTextPosition(0, 2)); var replacement = story.Paragraphs[0]; bus.Undo().Should().BeTrue(); command.ResultCaret.Should().BeNull(); bus.CanUndo.Should().BeFalse(); story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(before);
        bus.Redo().Should().BeTrue(); AssertAfter(); story.Paragraphs[0].Should().BeSameAs(replacement); bus.Undo().Should().BeTrue(); story.Paragraphs.Should().Equal(before);
        void AssertAfter()
        {
            story.EnsureValidStructure(); story.Paragraphs.Should().BeSameAs(aliasList); story.Paragraphs.Select(p => p.PlainText).Should().Equal("Al", "", "", "", "", "", "", "il");
            story.OrderedBlocks.Should().HaveCount(5); story.OrderedBlocks![1].Should().BeSameAs(roots[2]); story.OrderedBlocks![2].Should().BeSameAs(roots[3]); story.OrderedBlocks![3].Should().BeSameAs(roots[4]);
            ((Paragraph)roots[3]).StyleId.Should().Be("AuthoredBlank"); ((Paragraph)roots[3]).MarkFormatting!.Bold.Should().BeTrue();
            ((Table)roots[2]).Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1); ((Table)roots[2]).Rows[0].Cells.Should().HaveCount(2);
        }
    }

    [Theory]
    [InlineData("field")]
    [InlineData("text")]
    [InlineData("wrapper")]
    [InlineData("slot")]
    public void LaterInvalidSegmentRejectsTheWholeBatchBeforeEarlierRunTextOrAliasChanges(string change)
    {
        var story = Mixed(); var later = story.Paragraphs[7]; later.Runs[0].FieldKind = RunFieldKind.PageNumber;
        var doc = Document(story, HeaderFooterSlotKind.Header); var plan = HeaderFooterTableTextPlanner.PlanDelete(story, new(new(0, 2), new(8, 2)))!;
        if (change == "field") later.Runs[0].FieldKind = RunFieldKind.None;
        else if (change == "text") later.Runs[0].Text = "changed externally";
        else if (change == "wrapper")
        {
            var table = (Table)story.OrderedBlocks![4]; story.PrepareSplice(story.RootRange(4, 1), Array.Empty<Block>()).Apply(); table.BlockCustomXml = new("new owner", "urn:test"); story.PrepareSplice(story.RootRange(4, 0), new Block[] { table }).Apply();
        }
        else doc.Header = Mixed();
        var roots = story.OrderedBlocks!.ToArray(); var aliases = story.Paragraphs.ToArray(); var text = aliases.Select(p => p.PlainText).ToArray(); var firstRun = aliases[0].Runs[0]; var currentSlot = doc.Header;
        var bus = new DocumentCommandBus(new Context(doc)); var command = PresentationSplice.ForOrderedDeletePlan(0, true, HeaderFooterSlotKind.Header, plan);
        Action apply = () => bus.Execute(command); apply.Should().Throw<HeaderFooterIntegrityException>();
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Should().Equal(aliases); story.Paragraphs.Select(p => p.PlainText).Should().Equal(text); story.Paragraphs[0].Runs[0].Should().BeSameAs(firstRun);
        doc.Header.Should().BeSameAs(currentSlot); bus.CanUndo.Should().BeFalse(); command.ResultCaret.Should().BeNull();
    }

    [Fact]
    public void OrderedParagraphJoinMapsEveryBookmarkAndRemovesSelectedEmptyCachedField()
    {
        var first = new Paragraph("Alpha"); var middle = new Paragraph(); middle.Runs.Add(Run.ComplexFieldRun(" DATE ", string.Empty)); var last = new Paragraph("Beta");
        foreach (var item in new[] { (P: first, Key: "a"), (P: middle, Key: "m"), (P: last, Key: "b") })
        {
            item.P.BookmarkNames.Add(item.Key); item.P.BookmarkBoundaries.Add(new(item.Key, BookmarkBoundaryKind.Start, 0, item.Key, ColumnFirst: 1, ColumnLast: 3, DisplacedByCustomXml: "next"));
            item.P.BookmarkBoundaries.Add(new(item.Key, BookmarkBoundaryKind.End, item.P.Runs.Count));
        }
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { first, middle, last }); var doc = Document(story, HeaderFooterSlotKind.Header);
        var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 2), new(2, 2)))!; var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(PresentationSplice.ForOrderedTextPlan(0, true, HeaderFooterSlotKind.Header, plan));
        story.EnsureValidStructure(); var merged = story.Paragraphs.Single(); merged.PlainText.Should().Be("Alta"); merged.Runs.Should().NotContain(r => r.ComplexField != null); merged.BookmarkNames.Should().Equal("a", "m", "b");
        merged.BookmarkBoundaries.Select(b => b.RunIndex).Should().Equal(0, 1, 1, 1, 1, 2); merged.BookmarkBoundaries.Where(b => b.Kind == BookmarkBoundaryKind.Start).Should().OnlyContain(b => b.ColumnFirst == 1 && b.ColumnLast == 3 && b.DisplacedByCustomXml == "next");
        bus.Undo().Should().BeTrue(); story.Paragraphs.Should().Equal(first, middle, last); middle.Runs.Single().ComplexField.Should().NotBeNull();
        bus.Redo().Should().BeTrue(); story.Paragraphs.Single().Should().BeSameAs(merged);
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void LinkedContentEditsUseTheResolvedEarlierOwnerWithoutUnlinking(HeaderFooterSlotKind slot)
    {
        var story = Mixed(); var doc = TextDocument.CreateEmpty(); var section = new Section(new PageSettings()); HeaderFooterDialogPlanner.SetSlot(section.HeadersFooters, slot, story);
        doc.Blocks.Add(new Paragraph("section") { SectionBreak = section }); var owner = HeaderFooterPagePlanner.ResolveSlotOwner(doc.Sections, 1, slot); owner.Should().BeSameAs(section.HeadersFooters);
        var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 1), new(0, 3)))!; var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(PresentationSplice.ForOrderedTextPlan(0, false, slot, plan)); story.EnsureValidStructure(); story.Paragraphs[0].PlainText.Should().Be("Aha"); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeNull();
        bus.Undo().Should().BeTrue(); story.Paragraphs[0].PlainText.Should().Be("Alpha"); bus.Redo().Should().BeTrue(); story.Paragraphs[0].PlainText.Should().Be("Aha");
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void ExplicitBlankUnlinkFieldInsertionAndSlotUndoPreserveOwnEmptyIdentity(HeaderFooterSlotKind slot)
    {
        var source = Mixed(); var doc = TextDocument.CreateEmpty(); var section = new Section(new PageSettings()); HeaderFooterDialogPlanner.SetSlot(section.HeadersFooters, slot, source); doc.Blocks.Add(new Paragraph("section") { SectionBreak = section });
        var blank = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); HeaderFooterDialogPlanner.SetSlot(doc.FinalSectionHeadersFooters, slot, blank);
        var clone = DocumentModelCloner.CloneHeaderFooter(blank, RevisionClonePolicy.Preserve)!; HeaderFooterDialogPlanner.AddPageNumberToSlot(clone); var before = source.Paragraphs.ToArray(); var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new ReplaceHeaderFooterSlotCommand(1, slot, clone)); clone.EnsureValidStructure(); HeaderFooterPagePlanner.ResolveSlotOwner(doc.Sections, 1, slot).Should().BeSameAs(doc.FinalSectionHeadersFooters);
        bus.Undo().Should().BeTrue(); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeSameAs(blank); blank.OrderedBlocks.Should().BeEmpty(); blank.HasOrderedBlocks.Should().BeTrue(); source.Paragraphs.Should().Equal(before);
        bus.Redo().Should().BeTrue(); HeaderFooterDialogPlanner.GetSlot(doc.FinalSectionHeadersFooters, slot).Should().BeSameAs(clone); source.EnsureValidStructure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndoRedoRejectReplacementSlotBeforeTouchingTheOriginalGraph(bool beforeUndo)
    {
        var story = Mixed(); var doc = Document(story, HeaderFooterSlotKind.Header); var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 1), new(0, 3)))!; var bus = new DocumentCommandBus(new Context(doc)); var command = PresentationSplice.ForOrderedTextPlan(0, true, HeaderFooterSlotKind.Header, plan); bus.Execute(command);
        if (!beforeUndo) bus.Undo().Should().BeTrue(); var roots = story.OrderedBlocks!.ToArray(); var replacement = Mixed(); doc.Header = replacement;
        Action move = beforeUndo ? () => bus.Undo() : () => bus.Redo(); move.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StaleAddress"); story.EnsureValidStructure(); replacement.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); doc.Header.Should().BeSameAs(replacement); command.ResultCaret.Should().BeNull();
    }

    [Fact]
    public void PreparedParagraphRequestRemainsGenerationStaleAfterSameOwnerSiblingInsertion()
    {
        var story = Mixed(); var request = story.CreateParagraphSpliceRequest(story.ResolveParagraph(0), 1, new[] { new Paragraph("replacement") }); story.PrepareSplice(story.RootRange(story.OrderedBlocks!.Count, 0), new Block[] { new Paragraph("sibling") }).Apply(); var before = story.Paragraphs.ToArray();
        Action prepare = () => story.PrepareBatch(new[] { request }); prepare.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("StalePlan"); story.Paragraphs.Should().Equal(before); story.EnsureValidStructure();
    }

    [Fact]
    public void LaterFinalCellParagraphFailureLeavesEarlierStructuralAndRunStateUntouched()
    {
        var story = Mixed(); var before = story.Paragraphs.ToArray(); var run = before[0].Runs[0]; var first = story.CreateParagraphSpliceRequest(story.ResolveParagraph(0), 1, new[] { new Paragraph("earlier") { BlockContentControl = before[0].BlockContentControl } });
        var lastCell = story.CreateParagraphSpliceRequest(story.ResolveParagraph(7), 1, Array.Empty<Paragraph>()); Action prepare = () => story.PrepareBatch(new[] { first, lastCell }).Apply(); prepare.Should().Throw<HeaderFooterIntegrityException>(); story.EnsureValidStructure(); story.Paragraphs.Should().Equal(before); before[0].Runs[0].Should().BeSameAs(run); before[0].PlainText.Should().Be("Alpha");
    }

    [Fact]
    public void ZeroRootSpliceDoesNotInvokeAFactoryOrMaterializeAnEditorParagraph()
    {
        var story = HeaderFooter.FromOrderedBlocks(Array.Empty<Block>()); var doc = Document(story, HeaderFooterSlotKind.Header); var calls = 0; var command = new PresentationSplice(0, true, 0, 0, 1, () => { calls++; return new[] { new Paragraph("unexpected") }; }); command.Apply(new Context(doc)); story.EnsureValidStructure(); story.OrderedBlocks.Should().BeEmpty(); calls.Should().Be(0); command.ResultCaret.Should().BeNull();
    }

    [Fact]
    public void SameOwnerSiblingReorderBeforeApplyUsesIdentityAndReceiptUndoRestoresThePreApplyGraph()
    {
        var story = Mixed(); var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 1), new(1, 1)))!; var first = story.OrderedBlocks![0]; var second = story.OrderedBlocks![1];
        story.PrepareBatch(new[] { HeaderFooterEditRequest.Splice(story.RootRange(0, 2), Array.Empty<Block>()), HeaderFooterEditRequest.Splice(story.RootRange(6, 0), new[] { first, second }) }).Apply(); var before = story.OrderedBlocks!.ToArray();
        var doc = Document(story, HeaderFooterSlotKind.Header); var bus = new DocumentCommandBus(new Context(doc)); var command = PresentationSplice.ForOrderedTextPlan(0, true, HeaderFooterSlotKind.Header, plan); bus.Execute(command); story.EnsureValidStructure(); story.Paragraphs.Last().PlainText.Should().Be("Aeta");
        command.ResultCaret.Should().Be(new HeaderFooterTextPosition(story.Paragraphs.Count - 1, 1)); story.Paragraphs[command.ResultCaret!.Value.ParagraphIndex].Should().BeSameAs(story.Paragraphs.Last());
        bus.Undo().Should().BeTrue(); command.ResultCaret.Should().BeNull(); story.OrderedBlocks.Should().Equal(before); bus.Redo().Should().BeTrue(); story.Paragraphs.Last().PlainText.Should().Be("Aeta"); command.ResultCaret.Should().Be(new HeaderFooterTextPosition(story.Paragraphs.Count - 1, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedSharedTableIsRejectedBeforeAnyPresentationAliasMutation(bool bodyOwner)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("original")); var story = HeaderFooter.FromOrderedBlocks(new Block[] { table });
        var doc = Document(story, HeaderFooterSlotKind.Header); HeaderFooter? other = null;
        if (bodyOwner) doc.Blocks.Add(table); else { other = HeaderFooter.FromOrderedBlocks(new Block[] { table }); doc.Footer = other; }
        var before = story.Paragraphs.ToArray(); var roots = story.OrderedBlocks!.ToArray(); var command = new PresentationSplice(0, true, 0, 0, 1, () => new[] { new Paragraph("wrong mutation") }); var bus = new DocumentCommandBus(new Context(doc));
        HeaderFooterIntegrityException? failure = null; try { bus.Execute(command); } catch (HeaderFooterIntegrityException error) { failure = error; }
        story.Paragraphs.Should().Equal(before); table.Rows[0].Cells[0].Paragraphs.Should().Equal(before); story.OrderedBlocks.Should().Equal(roots);
        failure.Should().NotBeNull(); failure!.Reason.Should().Be("CrossStoryOwnership"); story.EnsureValidStructure(); other?.EnsureValidStructure(); command.ResultCaret.Should().BeNull(); bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DetachedRewrappedReplacementRejectsUndoAndClearsItsResultCaret(bool custom)
    {
        var story = Mixed(); var doc = Document(story, HeaderFooterSlotKind.Header); var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 1), new(0, 3)))!; var command = PresentationSplice.ForOrderedTextPlan(0, true, HeaderFooterSlotKind.Header, plan); var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(command);
        command.ResultCaret.Should().NotBeNull(); var replacement = story.OrderedBlocks![0]; story.PrepareSplice(story.RootRange(0, 1), Array.Empty<Block>()).Apply();
        replacement.BlockContentControl = custom ? null : new BlockContentControl(BlockContentControlKind.RichText, Tag: "flow"); replacement.BlockCustomXml = custom ? new("new", "urn:test") : null; story.PrepareSplice(story.RootRange(0, 0), new[] { replacement }).Apply();
        var roots = story.OrderedBlocks!.ToArray(); var text = story.Paragraphs.Select(p => p.PlainText).ToArray(); Action undo = () => bus.Undo(); undo.Should().Throw<HeaderFooterIntegrityException>();
        command.ResultCaret.Should().BeNull(); story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(roots); story.Paragraphs.Select(p => p.PlainText).Should().Equal(text);
    }

    [Fact]
    public void RemovingTheLastDirectParagraphDoesNotFabricateACaretInTheFollowingTable()
    {
        var table = Table.Create(1, 1); var story = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("remove"), table }); var doc = Document(story, HeaderFooterSlotKind.Header); var command = new PresentationSplice(0, true, 0, 0, 1, () => Array.Empty<Paragraph>()); var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(command);
        story.EnsureValidStructure(); story.OrderedBlocks.Should().Equal(table); command.ResultCaret.Should().BeNull(); bus.Undo().Should().BeTrue(); story.OrderedBlocks.Should().HaveCount(2); command.ResultCaret.Should().BeNull(); bus.Redo().Should().BeTrue(); story.OrderedBlocks.Should().Equal(table); command.ResultCaret.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsupportedOwnerAttachedAfterApplyOrUndoCannotBeMutatedByTheReceipt(bool redo)
    {
        var table = Table.Create(1, 1); var original = table.Rows[0].Cells[0].Paragraphs[0]; original.Runs.Add(new Run("original"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table }); var doc = Document(story, HeaderFooterSlotKind.Header);
        var command = new PresentationSplice(0, true, 0, 0, 1, () => new[] { new Paragraph("replacement") });
        var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(command);
        if (redo) bus.Undo().Should().BeTrue();
        var before = story.Paragraphs.ToArray(); var other = HeaderFooter.FromOrderedBlocks(new Block[] { table }); doc.FinalSectionHeadersFooters.Footer = other;
        Action publish = () => { if (redo) bus.Redo(); else bus.Undo(); };
        publish.Should().Throw<HeaderFooterIntegrityException>().Which.Reason.Should().Be("CrossStoryOwnership");
        story.Paragraphs.Should().Equal(before); table.Rows[0].Cells[0].Paragraphs.Should().Equal(before); other.Paragraphs.Should().Equal(before);
        story.EnsureValidStructure(); other.EnsureValidStructure(); command.ResultCaret.Should().BeNull();
    }

    [Fact]
    public void FirstApplyRebuildsUnchangedSourceIdentityWithItsCurrentOpaquePayload()
    {
        var image = new InlineImage(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+kX0sAAAAASUVORK5CYII="), 12, 8); var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromImage(image)); paragraph.Runs.Add(new Run("Alpha"));
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { paragraph }); var doc = Document(story, HeaderFooterSlotKind.Header); var plan = HeaderFooterTextEditPlanner.PlanDelete(story, new(new(0, 1), new(0, 3)))!;
        plan.ReplacementParagraphs[0].Runs[0].Image!.WidthPt.Should().Be(12); image.WidthPt = 42; var command = PresentationSplice.ForOrderedTextPlan(0, true, HeaderFooterSlotKind.Header, plan); var bus = new DocumentCommandBus(new Context(doc)); bus.Execute(command);
        var result = story.Paragraphs[0]; result.PlainText.Should().Be("Aha"); result.Runs[0].Image!.WidthPt.Should().Be(42); result.Runs[0].Image.Should().BeSameAs(image); story.EnsureValidStructure(); bus.Undo().Should().BeTrue(); story.Paragraphs[0].Should().BeSameAs(paragraph); image.WidthPt.Should().Be(42); bus.Redo().Should().BeTrue(); story.Paragraphs[0].Should().BeSameAs(result);
    }

    private static HeaderFooter Mixed()
    {
        var wrapper = new BlockContentControl(BlockContentControlKind.RichText, Tag: "flow");
        var first = new Paragraph("Alpha") { BlockContentControl = wrapper }; var second = new Paragraph("Beta") { BlockContentControl = wrapper };
        var table = Table.Create(1, 2); var cell = table.Rows[0].Cells[0]; cell.Paragraphs[0].Runs.Add(new Run("before")); cell.Paragraphs.Add(new Paragraph("after"));
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested")); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1); table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("other"));
        var blank = new Paragraph { StyleId = "AuthoredBlank", MarkFormatting = RunFormatting.Default with { Bold = true }, BlockCustomXml = new("blank", "urn:test") };
        var other = Table.Create(1, 1); other.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("Second"));
        return HeaderFooter.FromOrderedBlocks(new Block[] { first, second, table, blank, other, new Paragraph("tail") });
    }
    private static TextDocument Document(HeaderFooter story, HeaderFooterSlotKind slot) { var document = TextDocument.CreateEmpty(); HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, story); return document; }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
