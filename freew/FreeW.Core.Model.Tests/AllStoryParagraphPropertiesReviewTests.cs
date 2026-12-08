namespace FreeW.Core.Model.Tests;

public sealed class AllStoryParagraphPropertiesReviewTests
{
    public static IEnumerable<object[]> Surfaces() => new[]
    {
        "body-cell", "body-nested", "body-merged-cell",
        "header-legacy", "footer-legacy", "header-ordered-root", "header-ordered-cell", "header-ordered-nested",
        "footnote-legacy", "endnote-legacy", "footnote-root", "endnote-root",
        "footnote-cell", "endnote-cell", "footnote-nested", "endnote-nested",
        "shape-body", "shape-cell", "shape-body-nested", "shape-header", "shape-header-nonfinal", "shape-header-ordered-cell",
        "group-body", "group-cell", "group-body-nested", "group-header-ordered-cell",
    }.Select((surface, index) => new object[] { surface, index % 2 == 0 });

    [Theory]
    [MemberData(nameof(Surfaces))]
    public void ImportedPropertiesResolveOnlyTheirCanonicalParagraphWithStandaloneUndoRedo(string surface, bool accept)
    {
        var f = Fixture.Create(surface); f.ValidateGraph();
        var entry = PropertiesEntry(f.Document, f.Source);
        var bus = new DocumentCommandBus(new Context(f.Document));
        ResolveAndReplay(f, bus, entry, accept);
    }

    [Theory]
    [InlineData("shape-footnote-legacy")]
    [InlineData("shape-endnote-legacy")]
    [InlineData("shape-footnote-cell")]
    [InlineData("shape-endnote-cell")]
    [InlineData("group-footnote-cell")]
    [InlineData("group-endnote-cell")]
    public void WordUnsupportedNoteTextboxesPreserveStoredDataWithoutNewPropertiesAuthority(string surface)
    {
        // MS-OE376 2.1.556: the standard permits txbxContent in notes, but Word does not.
        // https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oe376/c559f6ca-467d-4940-bb68-cfa7ca96ea42
        // Keep generic stored data and all established run/mark behavior; this is not a new
        // editable pPr row or a Word UI authoring/resolution requirement for note textboxes.
        var f = Fixture.Create(surface); f.ValidateGraph(); var state = new SourceState(f);
        var footnote = surface.Contains("footnote", StringComparison.Ordinal);
        var aliases = footnote ? f.Document.Footnotes[7].Content : f.Document.Endnotes[7].Content;
        var originalAliases = aliases.ToArray();
        var roots = footnote ? f.Document.Footnotes[7].OrderedBlocks : f.Document.Endnotes[7].OrderedBlocks;
        var textBox = f.TextBox!; var anchor = f.Anchor!;
        var originalRoots = roots?.ToArray(); var shapeParagraphs = textBox.TextParagraphs.ToArray();
        var originalShape = anchor.Shape; var originalGroup = anchor.DrawingGroup;
        var groupChildren = originalGroup?.Children.Cast<object>().ToArray();
        var inner = originalGroup?.Children.OfType<DrawingGroup>().Single();
        var innerChildren = inner?.Children.Cast<object>().ToArray();
        var bus = new DocumentCommandBus(new Context(f.Document)); var before = bus.GetCommittedState(); var changed = 0;
        bus.Changed += () => changed++;
        var entries = RevisionList.Enumerate(f.Document);
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties && ReferenceEquals(entry.Paragraph, f.Source))
            .Should().BeEmpty("excluded Word textbox containers cannot gain the new pPr authority");
        var legacy = entries.Where(entry => entry.Target != RevisionEntryTarget.ParagraphProperties && ReferenceEquals(entry.Paragraph, f.Source)).ToArray();
        AssertLegacyCopies(legacy, f.Source, surface.StartsWith("group-", StringComparison.Ordinal) ? 0 : 1);
        state.AssertUnchanged(f); aliases.Should().Equal(originalAliases, (a, b) => ReferenceEquals(a, b));
        if (roots is not null) roots.Should().Equal(originalRoots!, (a, b) => ReferenceEquals(a, b));
        textBox.TextParagraphs.Should().Equal(shapeParagraphs, (a, b) => ReferenceEquals(a, b));
        anchor.Shape.Should().BeSameAs(originalShape); anchor.DrawingGroup.Should().BeSameAs(originalGroup);
        if (originalGroup is not null) originalGroup.Children.Cast<object>().Should().Equal(groupChildren!, (a, b) => ReferenceEquals(a, b));
        if (inner is not null) inner.Children.Cast<object>().Should().Equal(innerChildren!, (a, b) => ReferenceEquals(a, b));
        changed.Should().Be(0); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
        bus.GetCommittedState().Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryAuthoredHeaderFooterSlotInBothSectionStoresHasItsOwnPropertiesRow(bool ordered)
    {
        var document = NewDocument(); var section = new Section(new PageSettings());
        document.Blocks.Add(new Paragraph("Section boundary") { SectionBreak = section });
        var fixtures = new List<Fixture>();
        foreach (var store in new[] { section.HeadersFooters, document.FinalSectionHeadersFooters })
        foreach (var slot in Slots)
        {
            var f = Fixture.Unattached(document); Block root = ordered ? CellRoot(f.Source, nested: true) : f.Source;
            var story = ordered ? HeaderFooter.FromOrderedBlocks([root]) : new HeaderFooter { Paragraphs = { f.Source } };
            SetSlot(store, slot, story);
            f.ValidateStructure = () => { HeaderFooter.ValidateOrderedDocumentOwnership(document); story.EnsureValidStructure(); };
            fixtures.Add(f);
        }
        foreach (var f in fixtures) f.ValidateGraph();
        var properties = RevisionList.Enumerate(document).Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).ToArray();
        properties.Should().HaveCount(12, "all six authored slots in both stable section stores are canonical sources");
        for (var index = 0; index < fixtures.Count; index++) properties[index].Paragraph.Should().BeSameAs(fixtures[index].Source);
        var bus = new DocumentCommandBus(new Context(document));
        for (var index = 0; index < fixtures.Count; index++)
            ResolveAndReplay(fixtures[index], bus, PropertiesEntry(document, fixtures[index].Source), accept: index % 2 == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedHeaderPartHasOnePropertiesRowButRetainsEveryLegacyOccurrenceAndInheritedNullSlot(bool ordered)
    {
        var f = SharedHeader(ordered); f.ValidateGraph();
        var entries = RevisionList.Enumerate(f.Document); var legacy = entries.Where(entry => entry.Target != RevisionEntryTarget.ParagraphProperties).ToArray();
        AssertLegacyCopies(legacy, f.Source, 3);
        f.Document.FinalSectionHeadersFooters.EvenHeader.Should().BeNull("inheritance is not another physical story attachment");
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().ContainSingle()
            .Which.Paragraph.Should().BeSameAs(f.Source);
        ResolveAndReplay(f, new DocumentCommandBus(new Context(f.Document)), PropertiesEntry(f.Document, f.Source), accept: false);
        f.Section!.HeadersFooters.Header.Should().BeSameAs(f.Story);
        f.Section!.HeadersFooters.EvenHeader.Should().BeSameAs(f.Story);
        f.Document.Header.Should().BeSameAs(f.Story);
    }

    [Theory]
    [InlineData("add-route")]
    [InlineData("remove-route")]
    [InlineData("replace-slot")]
    [InlineData("replace-store")]
    public void OriginalSharedPartEntryPinsItsCompleteAuthoredAttachmentRoutes(string change)
    {
        var f = SharedHeader(ordered: true); f.ValidateGraph(); var entry = PropertiesEntry(f.Document, f.Source);
        switch (change)
        {
            case "add-route": f.Document.FirstHeader = f.Story; break;
            case "remove-route": f.Section!.HeadersFooters.EvenHeader = null; break;
            case "replace-slot": f.Section!.HeadersFooters.EvenHeader = HeaderFooter.FromOrderedBlocks([new Paragraph("New part")]); break;
            case "replace-store": f.Section!.HeadersFooters = new SectionHeadersFooters { Header = f.Story, EvenHeader = f.Story }; break;
        }
        HeaderFooter.ValidateOrderedDocumentOwnership(f.Document);
        AssertStaleWithoutWrites(f, entry);
        PropertiesEntry(f.Document, f.Source).Should().NotBeNull("a fresh row can capture the changed complete attachment set without retargeting the old intent");
    }

    [Theory]
    [InlineData("body-cell")]
    [InlineData("two-header-parts")]
    [InlineData("two-notes")]
    [InlineData("two-note-keys")]
    [InlineData("two-shape-anchors")]
    [InlineData("body-group-shape")]
    [InlineData("body-group-note-shape")]
    public void MultipleCanonicalParentsGrantNoPropertiesAuthorityWhileLegacyMultiplicityStaysVisible(string alias)
    {
        var f = Fixture.Create("body-cell");
        if (alias == "body-cell") f.Document.Blocks.Add(f.Source);
        else if (alias == "two-header-parts")
        {
            f = Fixture.Create("header-legacy"); f.Document.Footer = new HeaderFooter { Paragraphs = { f.Source } };
        }
        else if (alias is "two-notes" or "two-note-keys")
        {
            f = Fixture.Create("footnote-legacy");
            if (alias == "two-notes") f.Document.Endnotes[9] = new Endnote(9) { Content = { f.Source } };
            else f.Document.Footnotes[9] = f.Document.Footnotes[7];
        }
        else if (alias == "two-shape-anchors")
        {
            f = Fixture.Create("shape-body");
            f.Document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(f.TextBox!) } });
        }
        else
        {
            f = Fixture.Create(alias == "body-group-shape" ? "group-body" : "group-footnote-cell");
            f.Document.Blocks.Add(f.Source);
        }
        // These are deliberate legacy alias graphs, not ordered-story constructor violations.
        var entries = RevisionList.Enumerate(f.Document);
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties && ReferenceEquals(entry.Paragraph, f.Source)).Should().BeEmpty();
        var legacy = entries.Where(entry => entry.Target != RevisionEntryTarget.ParagraphProperties && ReferenceEquals(entry.Paragraph, f.Source)).ToArray();
        AssertLegacyCopies(legacy, f.Source, alias is "body-group-shape" or "body-group-note-shape" ? 1 : 2);
    }

    [Theory]
    [InlineData("body-cell")]
    [InlineData("body-nested")]
    [InlineData("body-merged-cell")]
    [InlineData("header-legacy")]
    [InlineData("header-ordered-cell")]
    [InlineData("footnote-legacy")]
    [InlineData("endnote-cell")]
    [InlineData("shape-body")]
    [InlineData("shape-header-ordered-cell")]
    [InlineData("group-header-ordered-cell")]
    public void EqualDataForeignContainersCannotInheritACapturedEntry(string surface)
    {
        var f = Fixture.Create(surface); f.ValidateGraph(); var entry = PropertiesEntry(f.Document, f.Source);
        var restore = f.ReplaceOwner(); AssertStaleWithoutWrites(f, entry);
        restore(); RevisionList.IsCurrent(f.Document, entry).Should().BeTrue();
        ResolveAndReplay(f, new DocumentCommandBus(new Context(f.Document)), entry, accept: false);
    }

    [Theory]
    [InlineData("body-nested", false)]
    [InlineData("body-nested", true)]
    [InlineData("header-ordered-cell", false)]
    [InlineData("header-ordered-cell", true)]
    [InlineData("endnote-cell", false)]
    [InlineData("endnote-cell", true)]
    [InlineData("group-body", false)]
    [InlineData("group-body", true)]
    public void StandaloneHistoryRefusesAReplacedStoryOwnerThenRetriesAfterExactRestoration(string surface, bool redo)
    {
        var f = Fixture.Create(surface); f.ValidateGraph(); var entry = PropertiesEntry(f.Document, f.Source);
        var bus = new DocumentCommandBus(new Context(f.Document));
        RevisionResolutionCoordinator.Reject(bus, f.Document, entry).Should().BeTrue();
        if (redo) bus.Undo().Should().BeTrue();
        var restore = f.ReplaceOwner(); var state = new SourceState(f); var committed = bus.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>(); var changes = 0; bus.Changed += () => changes++;
        using var observation = bus.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Action replay = () => { if (redo) bus.Redo(); else bus.Undo(); };
        replay.Should().Throw<InvalidOperationException>(); state.AssertUnchanged(f);
        changes.Should().Be(0); receipts.Should().BeEmpty(); bus.GetCommittedState().Should().Be(committed);
        bus.CanUndo.Should().Be(!redo); bus.CanRedo.Should().Be(redo);
        restore(); (redo ? bus.Redo() : bus.Undo()).Should().BeTrue();
        AssertResolved(f, resolved: redo, accept: false);
    }

    [Fact]
    public void GroupedReviewRowsPreserveLegacyOrdinalsAndExactNestedChildOrder()
    {
        var document = NewDocument(); var host = Pending("host"); var direct = Pending("direct");
        var first = Pending("group first"); var nested = Pending("group nested"); var following = Pending("following");
        var directShape = TextShape(direct); var firstShape = TextShape(first); var nestedShape = TextShape(nested);
        var inner = new DrawingGroup(); inner.Children.Add(nestedShape);
        var group = new DrawingGroup(); group.Children.Add(firstShape); group.Children.Add(inner);
        host.Runs.Add(Run.FromShape(directShape)); host.Runs.Add(Run.FromDrawingGroup(group));
        document.Blocks.Add(host); document.Blocks.Add(following);
        var entries = RevisionList.Enumerate(document);
        var runAndMarks = entries.Where(entry => entry.Target != RevisionEntryTarget.ParagraphProperties).ToArray();
        runAndMarks.Should().HaveCount(15);
        runAndMarks.Select(entry => entry.Paragraph).Should().Equal(Enumerable.Repeat(host, 3).Concat(Enumerable.Repeat(direct, 3))
            .Concat(Enumerable.Repeat(first, 3)).Concat(Enumerable.Repeat(nested, 3)).Concat(Enumerable.Repeat(following, 3)));
        runAndMarks.Select(entry => entry.BlockIndex).Should().Equal(Enumerable.Repeat(1, 3).Concat(Enumerable.Repeat(2, 9)).Concat(Enumerable.Repeat(3, 3)));
        var legacy = runAndMarks.Where(entry => ReferenceEquals(entry.Paragraph, host)
            || ReferenceEquals(entry.Paragraph, direct) || ReferenceEquals(entry.Paragraph, following)).ToArray();
        legacy.Should().HaveCount(9);
        legacy.Select(entry => entry.Paragraph).Should().Equal(
            Enumerable.Repeat(host, 3).Concat(Enumerable.Repeat(direct, 3)).Concat(Enumerable.Repeat(following, 3)));
        // New rows use the existing anchor emission position without renumbering any legacy row.
        legacy.Select(entry => entry.BlockIndex).Should().Equal(Enumerable.Repeat(1, 3).Concat(Enumerable.Repeat(2, 3)).Concat(Enumerable.Repeat(3, 3)));
        AssertLegacyCopies(legacy[..3], host, 1); AssertLegacyCopies(legacy[3..6], direct, 1); AssertLegacyCopies(legacy[6..], following, 1);
        AssertGrouped(first, firstShape, [0]); AssertGrouped(nested, nestedShape, [1, 0]);
        entries.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Select(entry => entry.Paragraph)
            .Should().Equal(host, direct, first, nested, following);
        void AssertGrouped(Paragraph paragraph, Shape shape, int[] path)
        {
            var added = runAndMarks.Where(entry => ReferenceEquals(entry.Paragraph, paragraph)).ToArray();
            AssertLegacyCopies(added, paragraph, 1); added.Select(entry => entry.BlockIndex).Should().Equal(2, 2, 2);
            foreach (var row in added)
            {
                var target = RevisionList.ResolveNavigationTarget(document, row); target.Should().NotBeNull();
                target!.RootIndex.Should().Be(1); target.Paragraph.Should().BeSameAs(paragraph);
                target.Shape!.Shape.Should().BeSameAs(shape); target.Shape.AnchorParagraph.Should().BeSameAs(host);
                target.Shape.AnchorRunIndex.Should().Be(2); target.Shape.ChildPath.Should().Equal(path);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BulkResolutionSettlesGroupedRunMarkAndPropertiesWithOriginalGraphUndoRedo(bool accept)
    {
        var f = Fixture.Create("group-body"); f.ValidateGraph();
        PropertiesEntry(f.Document, f.Source);
        var bus = new DocumentCommandBus(new Context(f.Document)); var source = new SourceState(f);
        var before = bus.GetCommittedState(); var retainedRun = f.Source.Runs[0]; var changed = 0; bus.Changed += () => changed++;
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, f.Document)
            : RevisionResolutionCoordinator.RejectAll(bus, f.Document)).Should().BeTrue();
        AssertFullResolution(); var acceptedIdentity = bus.GetCommittedState().Identity; acceptedIdentity.Should().NotBe(before.Identity);
        changed.Should().Be(1); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        bus.Undo().Should().BeTrue(); source.AssertUnchanged(f); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue(); AssertFullResolution(); bus.GetCommittedState().Identity.Should().Be(acceptedIdentity);
        changed.Should().Be(3); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
        void AssertFullResolution()
        {
            f.Source.StyleId.Should().Be(accept ? "Current" : "Prior");
            f.Source.Formatting.Should().BeSameAs(accept ? f.Current : f.Previous); f.Source.ParagraphFormatRevision.Should().BeNull();
            f.Source.MarkRevision.Should().Be(RevisionKind.None); f.Source.MarkRevisionAuthor.Should().BeNull(); f.Source.MarkRevisionDateXml.Should().BeNull();
            f.TextBox!.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Source);
            if (accept) { f.Source.Runs.Should().BeEmpty(); f.Source.PlainText.Should().BeEmpty(); }
            else
            {
                f.Source.Runs.Should().ContainSingle().Which.Should().BeSameAs(retainedRun); f.Source.PlainText.Should().Be("same literal");
                retainedRun.Revision.Should().Be(RevisionKind.None); retainedRun.RevisionAuthor.Should().BeNull(); retainedRun.RevisionDateXml.Should().BeNull();
                retainedRun.FormatRevision.Should().BeNull(); retainedRun.Formatting.Should().BeSameAs(f.RunRevision.PreviousFormatting);
            }
            f.Anchor!.Text.Should().BeEmpty(); source.AssertOuterOwnershipUnchanged(f);
            RevisionList.Enumerate(f.Document).Should().BeEmpty(); TrackChanges.HasRevisions(f.Document).Should().BeFalse();
        }
    }

    [Theory]
    [InlineData("body-cell")]
    [InlineData("header-ordered-cell")]
    public void ListingImportedPropertiesDoesNotRequireFormattingPermission(string surface)
    {
        var f = Fixture.Create(surface); f.ValidateGraph();
        f.Carrier.Runs[0].Control = new ContentControl(ContentControlKind.RichText, LockMode: ContentControlLockMode.ContentLocked);
        f.Owner!.IsCurrent.Should().BeTrue(); f.Owner.CanFormat.Should().BeFalse();
        var entry = PropertiesEntry(f.Document, f.Source);
        RevisionList.IsCurrent(f.Document, entry).Should().BeTrue();
    }

    [Theory]
    [InlineData("footnote-legacy", "equal-revision")]
    [InlineData("shape-header-ordered-cell", "style")]
    [InlineData("group-body", "current-tabs")]
    [InlineData("endnote-cell", "previous-tabs")]
    public void NonbodySourceCurrencyPinsOriginalRevisionRawStyleAndMutableTabValues(string surface, string mutation)
    {
        var f = Fixture.Create(surface); f.ValidateGraph(); var entry = PropertiesEntry(f.Document, f.Source);
        switch (mutation)
        {
            case "equal-revision": f.Source.ParagraphFormatRevision = f.Revision with { }; break;
            case "style": f.Source.StyleId = "Prior"; break;
            case "current-tabs": ((List<TabStop>)f.Source.Formatting.TabStops)[0] = new(72); break;
            case "previous-tabs": ((List<TabStop>)f.Revision.PreviousParagraphFormatting.TabStops)[0] = new(72); break;
        }
        AssertStaleWithoutWrites(f, entry);
    }

    [Theory]
    [InlineData("header-ordered-cell")]
    [InlineData("endnote-cell")]
    public void EqualValueCurrentFormattingReplacementKeepsTheSamePendingSource(string surface)
    {
        var f = Fixture.Create(surface); f.ValidateGraph(); var entry = PropertiesEntry(f.Document, f.Source);
        f.Source.Formatting = f.Source.Formatting with { TabStops = f.Source.Formatting.TabStops.ToList() };
        f.Current = f.Source.Formatting;
        RevisionList.IsCurrent(f.Document, entry).Should().BeTrue();
        ResolveAndReplay(f, new DocumentCommandBus(new Context(f.Document)), entry, accept: false);
    }

    [Fact]
    public void PreservedSourceOnlyHeaderDoesNotExposeAFalseEditablePropertiesProjection()
    {
        var document = NewDocument();
        var bytes = System.Text.Encoding.UTF8.GetBytes("<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:p><w:pPr><w:pPrChange w:id=\"1\" w:author=\"Review source\"><w:pPr/></w:pPrChange></w:pPr><w:r><w:t>opaque source</w:t></w:r></w:p></w:hdr>");
        var expectedBytes = bytes.ToArray();
        var part = new PreservedPart("/word/header1.xml", bytes,
            "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml");
        document.Preserved.Parts.Add(part);
        var original = new HeaderFooterOriginalSource(part.PartName, "UnsupportedParagraphMetadata", [part]);
        var opaque = HeaderFooter.FromPreservedSource(original); document.Header = opaque;
        opaque.IsReadOnly.Should().BeTrue(); opaque.Paragraphs.Should().BeEmpty(); opaque.EnsurePreservedSourceProjectionUnchanged();
        var body = Pending("supported body"); document.Blocks.Add(body);
        var rows = RevisionList.Enumerate(document);
        rows.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().ContainSingle().Which.Paragraph.Should().BeSameAs(body);
        var entry = PropertiesEntry(document, body); var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue();
        body.ParagraphFormatRevision.Should().BeNull(); body.StyleId.Should().Be("Prior");
        opaque.OriginalSource.Should().BeSameAs(original); opaque.Paragraphs.Should().BeEmpty();
        original.MatchesParts(document.Preserved.Parts).Should().BeTrue(); part.Bytes.Should().Equal(expectedBytes);
        bus.Undo().Should().BeTrue(); bus.Redo().Should().BeTrue();
        opaque.EnsurePreservedSourceProjectionUnchanged(); original.MatchesParts(document.Preserved.Parts).Should().BeTrue();
    }

    private static void ResolveAndReplay(Fixture f, DocumentCommandBus bus, RevisionEntry entry, bool accept)
    {
        var before = new SourceState(f);
        (accept ? RevisionResolutionCoordinator.Accept(bus, f.Document, entry) : RevisionResolutionCoordinator.Reject(bus, f.Document, entry)).Should().BeTrue();
        AssertResolved(f, true, accept); before.AssertOtherSourceUnchanged(f);
        bus.Undo().Should().BeTrue(); AssertResolved(f, false, accept); before.AssertUnchanged(f);
        bus.Redo().Should().BeTrue(); AssertResolved(f, true, accept); before.AssertOtherSourceUnchanged(f);
    }
    private static void AssertResolved(Fixture f, bool resolved, bool accept)
    {
        f.Source.StyleId.Should().Be(resolved && !accept ? "Prior" : "Current");
        f.Source.Formatting.Should().BeSameAs(resolved && !accept ? f.Previous : f.Current);
        f.Source.ParagraphFormatRevision.Should().BeSameAs(resolved ? null : f.Revision);
        f.Source.Runs[0].Revision.Should().Be(RevisionKind.Deleted); f.Source.Runs[0].FormatRevision.Should().BeSameAs(f.RunRevision);
        f.Source.MarkRevision.Should().Be(RevisionKind.Inserted);
    }
    private static void AssertStaleWithoutWrites(Fixture f, RevisionEntry entry)
    {
        var state = new SourceState(f); var bus = new DocumentCommandBus(new Context(f.Document)); var changed = 0; bus.Changed += () => changed++;
        RevisionList.IsCurrent(f.Document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(bus, f.Document, entry).Should().BeFalse();
        state.AssertUnchanged(f); changed.Should().Be(0); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }
    private static RevisionEntry PropertiesEntry(TextDocument document, Paragraph source)
    {
        var entries = RevisionList.Enumerate(document).Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties
            && ReferenceEquals(entry.Paragraph, source)).ToArray();
        entries.Should().ContainSingle("an imported paragraph-properties revision must have an independently owned row before resolution/history is exercised");
        return entries[0];
    }
    private static void AssertLegacyCopies(IReadOnlyList<RevisionEntry> entries, Paragraph source, int copies)
    {
        entries.Should().HaveCount(3 * copies);
        for (var copy = 0; copy < copies; copy++)
        {
            entries[copy * 3].Paragraph.Should().BeSameAs(source); entries[copy * 3].Run.Should().BeSameAs(source.Runs[0]);
            entries[copy * 3].Kind.Should().Be(RevisionEntryKind.Deletion);
            entries[copy * 3 + 1].Run.Should().BeSameAs(source.Runs[0]); entries[copy * 3 + 1].Kind.Should().Be(RevisionEntryKind.Formatting);
            entries[copy * 3 + 2].Run.Should().BeNull(); entries[copy * 3 + 2].Kind.Should().Be(RevisionEntryKind.Insertion);
            entries[copy * 3].Should().Be(new RevisionEntry(entries[copy * 3].BlockIndex, RevisionEntryKind.Deletion,
                source.Runs[0].RevisionAuthor, source.Runs[0].RevisionDateXml, source.Runs[0].Text, source, source.Runs[0]));
            entries[copy * 3 + 1].Should().Be(new RevisionEntry(entries[copy * 3 + 1].BlockIndex, RevisionEntryKind.Formatting,
                source.Runs[0].FormatRevision!.Author, source.Runs[0].FormatRevision!.DateXml, source.Runs[0].Text, source, source.Runs[0]));
            entries[copy * 3 + 2].Should().Be(new RevisionEntry(entries[copy * 3 + 2].BlockIndex, RevisionEntryKind.Insertion,
                source.MarkRevisionAuthor, source.MarkRevisionDateXml, FormattingMarks.Pilcrow.ToString(), source, null));
        }
    }
    private static TextDocument NewDocument()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY TRAP"));
        document.Styles["Prior"] = new DocumentStyle { Id = "Prior", Name = "Prior" };
        document.Styles["Current"] = new DocumentStyle { Id = "Current", Name = "Current" }; return document;
    }
    private static Paragraph Pending(string text)
    {
        var paragraph = new Paragraph(text)
        {
            StyleId = "Current", Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 24, SpaceAfterIsSet = true, TabStops = new List<TabStop> { new(36) } },
            ParagraphFormatRevision = new(ParagraphFormatting.Default with { TabStops = new List<TabStop> { new(18) } }, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Prior") },
            MarkRevision = RevisionKind.Inserted, MarkRevisionAuthor = "Mark source",
        };
        paragraph.Runs[0].Revision = RevisionKind.Deleted;
        paragraph.Runs[0].FormatRevision = new(RunFormatting.Default, "Run source", "2026-01-02T00:00:00Z");
        return paragraph;
    }
    private static Shape TextShape(Paragraph source) { var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.Add(source); return shape; }
    private static Table CellRoot(Paragraph source, bool nested)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        if (!nested) cell.Paragraphs.Add(source);
        else
        {
            cell.Paragraphs.Add(new Paragraph("before")); cell.Paragraphs.Add(new Paragraph("after"));
            var child = CellRoot(source, false); cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        }
        return table;
    }
    private static readonly string[] Slots = ["Header", "Footer", "EvenHeader", "EvenFooter", "FirstHeader", "FirstFooter"];
    private static void SetSlot(SectionHeadersFooters store, string slot, HeaderFooter? story)
    {
        switch (slot)
        {
            case "Header": store.Header = story; break; case "Footer": store.Footer = story; break;
            case "EvenHeader": store.EvenHeader = story; break; case "EvenFooter": store.EvenFooter = story; break;
            case "FirstHeader": store.FirstHeader = story; break; case "FirstFooter": store.FirstFooter = story; break;
            default: throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }
    private static Fixture SharedHeader(bool ordered)
    {
        var f = Fixture.Unattached(NewDocument()); var section = new Section(new PageSettings()); f.Section = section;
        f.Document.Blocks.Add(new Paragraph("Section boundary") { SectionBreak = section });
        f.Story = ordered ? HeaderFooter.FromOrderedBlocks([CellRoot(f.Source, true)]) : new HeaderFooter { Paragraphs = { f.Source } };
        // Shared Word part attachments stay within the header role (never Header plus Footer).
        section.HeadersFooters.Header = f.Story; section.HeadersFooters.EvenHeader = f.Story; f.Document.Header = f.Story;
        f.ValidateStructure = () => { HeaderFooter.ValidateOrderedDocumentOwnership(f.Document); f.Story.EnsureValidStructure(); }; return f;
    }
    private sealed class Fixture
    {
        internal required TextDocument Document;
        internal required Paragraph Source;
        internal required Paragraph Carrier;
        internal ParagraphFormatting Previous => Revision.PreviousParagraphFormatting;
        internal ParagraphFormatting Current = null!;
        internal ParagraphFormatRevision Revision = null!;
        internal FormatRevision RunRevision = null!;
        internal ParagraphFormattingTarget? Owner;
        internal Shape? TextBox;
        internal HeaderFooter? Story;
        internal Section? Section;
        internal Run? Anchor;
        internal Action ValidateStructure = () => { };
        internal Func<Action> ReplaceOwner = () => throw new InvalidOperationException("No replacement defined for this fixture.");
        internal static Fixture Unattached(TextDocument document)
        {
            var p = Pending("same literal"); var run = p.Runs[0];
            return new() { Document = document, Source = p, Carrier = p, Current = p.Formatting,
                Revision = p.ParagraphFormatRevision!, RunRevision = run.FormatRevision! };
        }
        internal void ValidateGraph()
        {
            ValidateStructure(); Document.Blocks[0].Should().BeOfType<Paragraph>().Which.Runs[0].Text.Should().Be("BODY TRAP");
            Source.ParagraphFormatRevision.Should().BeSameAs(Revision); Source.StyleId.Should().Be("Current");
            if (Owner is not null) Owner.IsCurrent.Should().BeTrue();
        }
        internal static Fixture Create(string surface)
        {
            var f = Unattached(NewDocument()); var grouped = surface.StartsWith("group-", StringComparison.Ordinal);
            var shaped = grouped || surface.StartsWith("shape-", StringComparison.Ordinal);
            var host = shaped ? surface[(surface.IndexOf('-') + 1)..] : surface;
            if (shaped)
            {
                f.TextBox = TextShape(f.Source); f.Carrier = new Paragraph("Shape carrier");
                if (grouped)
                {
                    var inner = new DrawingGroup(); inner.Children.Add(Shape.Preset(ShapeKind.Rectangle, 10, 10)); inner.Children.Add(f.TextBox!);
                    var outer = new DrawingGroup(); outer.Children.Add(inner); f.Anchor = Run.FromDrawingGroup(outer);
                }
                else f.Anchor = Run.FromShape(f.TextBox!);
                f.Carrier.Runs.Add(f.Anchor!);
            }
            if (host is "body" or "body-cell" or "body-nested" or "body-merged-cell" or "cell")
            {
                if (host == "body") { f.Document.Blocks.Add(f.Carrier); f.Owner = ParagraphFormattingTarget.ForBody(f.Document, 1, f.Carrier); }
                else
                {
                    var nested = host == "body-nested"; var table = CellRoot(f.Carrier, nested);
                    var column = 0;
                    if (host == "body-merged-cell")
                    {
                        table = Table.Create(1, 2); table.Rows[0].Cells[0].GridSpan = 2;
                        table.Rows[0].Cells[1].Paragraphs.Clear(); table.Rows[0].Cells[1].Paragraphs.Add(f.Carrier); column = 2;
                    }
                    f.Document.Blocks.Add(table);
                    f.Owner = nested ? ParagraphFormattingTarget.ForCellPath(f.Document, 1, [(0, 0, 0)], 0, 0, 0, f.Carrier)
                        : ParagraphFormattingTarget.ForCell(f.Document, 1, 0, column, 0, f.Carrier);
                }
                var original = f.Document.Blocks[1];
                f.ReplaceOwner = () => { f.Document.Blocks[1] = DocumentModelCloner.CloneBlocks(f.Document, RevisionClonePolicy.Preserve)[1]; return () => f.Document.Blocks[1] = original; };
            }
            else if (host.StartsWith("header", StringComparison.Ordinal) || host == "footer-legacy")
            {
                var ordered = host.Contains("ordered", StringComparison.Ordinal); var inCell = host.Contains("cell", StringComparison.Ordinal) || host.Contains("nested", StringComparison.Ordinal);
                Block root = inCell ? CellRoot(f.Carrier, host.Contains("nested", StringComparison.Ordinal)) : f.Carrier;
                f.Story = ordered ? HeaderFooter.FromOrderedBlocks([root]) : new HeaderFooter { Paragraphs = { f.Carrier } };
                var slot = host == "footer-legacy" ? "Footer" : "Header";
                var final = !host.Contains("nonfinal", StringComparison.Ordinal);
                var store = f.Document.FinalSectionHeadersFooters;
                if (!final)
                {
                    f.Section = new Section(new PageSettings());
                    f.Document.Blocks.Add(new Paragraph("Section boundary") { SectionBreak = f.Section }); store = f.Section.HeadersFooters;
                }
                SetSlot(store, slot, f.Story); var original = f.Story;
                f.Owner = ParagraphFormattingTarget.ForHeaderFooter(f.Document, 0, final, slot == "Header" ? 0 : 1, host.Contains("nested", StringComparison.Ordinal) ? 1 : 0, f.Carrier);
                f.ValidateStructure = () => { HeaderFooter.ValidateOrderedDocumentOwnership(f.Document); original.EnsureValidStructure(); };
                f.ReplaceOwner = () => { SetSlot(store, slot, DocumentModelCloner.CloneHeaderFooter(original, RevisionClonePolicy.Preserve)); return () => SetSlot(store, slot, original); };
            }
            else
            {
                var footnote = host.StartsWith("footnote", StringComparison.Ordinal); var ordered = !host.EndsWith("legacy", StringComparison.Ordinal);
                var inCell = host.Contains("cell", StringComparison.Ordinal) || host.Contains("nested", StringComparison.Ordinal);
                Block root = inCell ? CellRoot(f.Carrier, host.Contains("nested", StringComparison.Ordinal)) : f.Carrier;
                if (footnote)
                {
                    var note = ordered ? Footnote.FromOrderedBlocks(7, [root]) : new Footnote(7) { Content = { f.Carrier } };
                    f.Document.Footnotes[7] = note; ((Paragraph)f.Document.Blocks[0]).Runs.Add(Run.FootnoteReference(7));
                    f.ValidateStructure = () => { note.EnsureValidStructure(); NoteStoryOwner.Capture(f.Document, 7, true).ParagraphAddress(f.Carrier).IsCurrent.Should().BeTrue(); };
                    f.ReplaceOwner = () => { f.Document.Footnotes[7] = DocumentModelCloner.CloneFootnote(note, RevisionClonePolicy.Preserve); return () => f.Document.Footnotes[7] = note; };
                }
                else
                {
                    var note = ordered ? Endnote.FromOrderedBlocks(7, [root]) : new Endnote(7) { Content = { f.Carrier } };
                    f.Document.Endnotes[7] = note; ((Paragraph)f.Document.Blocks[0]).Runs.Add(Run.EndnoteReference(7));
                    f.ValidateStructure = () => { note.EnsureValidStructure(); NoteStoryOwner.Capture(f.Document, 7, false).ParagraphAddress(f.Carrier).IsCurrent.Should().BeTrue(); };
                    f.ReplaceOwner = () => { f.Document.Endnotes[7] = DocumentModelCloner.CloneEndnote(note, RevisionClonePolicy.Preserve); return () => f.Document.Endnotes[7] = note; };
                }
            }
            if (shaped)
            {
                var anchor = f.Anchor!; var originalShape = anchor.Shape; var originalGroup = anchor.DrawingGroup;
                f.ReplaceOwner = () =>
                {
                    var clone = DocumentModelCloner.CloneRun(anchor, RevisionClonePolicy.Preserve);
                    anchor.Shape = clone.Shape; anchor.DrawingGroup = clone.DrawingGroup;
                    return () => { anchor.Shape = originalShape; anchor.DrawingGroup = originalGroup; };
                };
            }
            return f;
        }
    }
    private sealed class SourceState
    {
        private readonly string? _style;
        private readonly ParagraphFormatting _formatting;
        private readonly ParagraphFormatRevision? _revision;
        private readonly Run[] _runs;
        private readonly Block[] _blocks;
        private readonly KeyValuePair<int, Footnote>[] _footnotes;
        private readonly KeyValuePair<int, Endnote>[] _endnotes;
        private readonly object?[] _stories;
        private readonly TabStop[] _currentTabs;
        private readonly TabStop[] _previousTabs;
        internal SourceState(Fixture f)
        {
            _style = f.Source.StyleId; _formatting = f.Source.Formatting; _revision = f.Source.ParagraphFormatRevision;
            _currentTabs = f.Source.Formatting.TabStops.ToArray(); _previousTabs = f.Revision.PreviousParagraphFormatting.TabStops.ToArray();
            _runs = f.Source.Runs.ToArray(); _blocks = f.Document.Blocks.ToArray();
            _footnotes = f.Document.Footnotes.ToArray(); _endnotes = f.Document.Endnotes.ToArray();
            _stories = f.Document.Sections.SelectMany(section => new object?[] { section.HeadersFooters,
                section.HeadersFooters.Header, section.HeadersFooters.Footer, section.HeadersFooters.EvenHeader,
                section.HeadersFooters.EvenFooter, section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter }).ToArray();
        }
        internal void AssertOuterOwnershipUnchanged(Fixture f)
        {
            f.Document.Blocks.Should().Equal(_blocks, (a, b) => ReferenceEquals(a, b));
            f.Document.Footnotes.ToArray().Should().Equal(_footnotes, (a, b) => a.Key == b.Key && ReferenceEquals(a.Value, b.Value));
            f.Document.Endnotes.ToArray().Should().Equal(_endnotes, (a, b) => a.Key == b.Key && ReferenceEquals(a.Value, b.Value));
            var stories = f.Document.Sections.SelectMany(section => new object?[] { section.HeadersFooters,
                section.HeadersFooters.Header, section.HeadersFooters.Footer, section.HeadersFooters.EvenHeader,
                section.HeadersFooters.EvenFooter, section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter }).ToArray();
            stories.Should().Equal(_stories, (a, b) => ReferenceEquals(a, b));
        }
        internal void AssertOtherSourceUnchanged(Fixture f)
        {
            AssertOuterOwnershipUnchanged(f);
            f.Source.Runs.Should().Equal(_runs, (a, b) => ReferenceEquals(a, b));
            f.Source.Runs[0].Text.Should().Be("same literal"); f.Source.Runs[0].FormatRevision.Should().BeSameAs(f.RunRevision);
            f.Source.Runs[0].Revision.Should().Be(RevisionKind.Deleted); f.Source.MarkRevision.Should().Be(RevisionKind.Inserted);
        }
        internal void AssertUnchanged(Fixture f)
        {
            AssertOtherSourceUnchanged(f); f.Source.StyleId.Should().Be(_style); f.Source.Formatting.Should().BeSameAs(_formatting);
            f.Source.ParagraphFormatRevision.Should().BeSameAs(_revision);
            f.Source.Formatting.TabStops.Should().Equal(_currentTabs); f.Revision.PreviousParagraphFormatting.TabStops.Should().Equal(_previousTabs);
        }
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
