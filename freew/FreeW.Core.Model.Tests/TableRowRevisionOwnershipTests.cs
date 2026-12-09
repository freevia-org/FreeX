namespace FreeW.Core.Model.Tests;

public sealed class TableRowRevisionOwnershipTests
{
    [Theory]
    [InlineData("legacy-header")]
    [InlineData("ordered-footer")]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("nested-body")]
    public void PhysicalStoryPathsResolveOnlyTheRowAndReplayOriginalOwners(string location)
    {
        var (document, table, row) = Create(location); var anchor = row.Cells[0].Paragraphs[0];
        var bus = new DocumentCommandBus(new Context(document)); var before = bus.GetCommittedState();
        var entry = Entry(document); entry.Target.Should().Be(RevisionEntryTarget.TableRow);
        entry.Paragraph.Should().BeSameAs(anchor); entry.Run.Should().BeNull();
        var navigation = RevisionList.ResolveNavigationTarget(document, entry); navigation.Should().NotBeNull();
        navigation!.TablePath.Last().Table.Should().BeSameAs(table); navigation.TablePath.Last().Row.Should().BeSameAs(row);
        if (location.Contains("header") || location.Contains("footer")) navigation.HeaderFooter.Should().NotBeNull();
        if (location is "footnote" or "endnote") navigation.Note!.IsFootnote.Should().Be(location == "footnote");
        if (location == "nested-body") navigation.TablePath.Should().HaveCount(2);
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeTrue();
        table.Rows[1].Should().BeSameAs(row); row.RowRevision.Should().Be(RevisionKind.None);
        bus.Undo().Should().BeTrue(); row.RowRevision.Should().Be(RevisionKind.Inserted);
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        RevisionResolutionCoordinator.Reject(bus, document, Entry(document)).Should().BeTrue();
        table.Rows.Should().HaveCount(1); table.Rows.Should().NotContain(row);
        bus.Undo().Should().BeTrue(); table.Rows[1].Should().BeSameAs(row);
        row.Cells[0].Paragraphs[0].Should().BeSameAs(anchor); row.RowRevisionAuthor.Should().Be("Review");
        bus.Redo().Should().BeTrue(); table.Rows.Should().HaveCount(1);
        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY_TRAP");
    }

    [Theory]
    [InlineData("row")]
    [InlineData("paragraph")]
    [InlineData("table")]
    public void EqualReplacementCannotAdoptTheCapturedRow(string replacement)
    {
        var (document, table, row) = Create("body"); var entry = Entry(document);
        if (replacement == "row") table.Rows[1] = CloneRow(row);
        if (replacement == "paragraph") row.Cells[0].Paragraphs[0] = DocumentModelCloner.CloneParagraph(entry.Paragraph, RevisionClonePolicy.Preserve);
        if (replacement == "table") document.Blocks[1] = DocumentModelCloner.CloneBlock(table, RevisionClonePolicy.Preserve);
        var graph = document.Blocks.ToArray(); var rows = table.Rows.ToArray();
        var bus = new DocumentCommandBus(new Context(document)); var state = bus.GetCommittedState();
        RevisionList.IsCurrent(document, entry).Should().BeFalse();
        RevisionList.ResolveNavigationTarget(document, entry).Should().BeNull();
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeFalse();
        document.Blocks.Should().Equal(graph); table.Rows.Should().Equal(rows); row.RowRevision.Should().Be(RevisionKind.Inserted);
        bus.GetCommittedState().Should().Be(state); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ForgedRecordCopiesAndManualRowTargetsHaveNoWitnessAuthority()
    {
        var (document, table, row) = Create("body"); var entry = Entry(document);
        var bus = new DocumentCommandBus(new Context(document)); var state = bus.GetCommittedState();
        var forged = new[] { entry with { Author = "Other" }, entry with { DateXml = null }, entry with { Text = "Other" },
            entry with { BlockIndex = entry.BlockIndex + 1 }, entry with { Kind = RevisionEntryKind.Deletion },
            entry with { Target = RevisionEntryTarget.ParagraphMark }, entry with { Paragraph = table.Rows[0].Cells[0].Paragraphs[0] },
            new RevisionEntry(entry.BlockIndex, entry.Kind, entry.Author, entry.DateXml, entry.Text, entry.Paragraph, null)
                { Target = RevisionEntryTarget.TableRow } };
        foreach (var value in forged)
        {
            RevisionList.IsCurrent(document, value).Should().BeFalse();
            RevisionList.ResolveNavigationTarget(document, value).Should().BeNull();
            RevisionResolutionCoordinator.Accept(bus, document, value).Should().BeFalse();
        }
        bus.GetCommittedState().Should().Be(state); row.RowRevision.Should().Be(RevisionKind.Inserted);
        RevisionList.IsSameTarget(entry, Entry(document)).Should().BeTrue();
    }

    [Fact]
    public void AnAliasedPhysicalRowSuppliesNoSingleRowAuthority()
    {
        var (document, table, row) = Create("body"); var entry = Entry(document); table.Rows.Add(row);
        var bus = new DocumentCommandBus(new Context(document)); var state = bus.GetCommittedState();
        RevisionList.Enumerate(document).Should().BeEmpty(); RevisionList.IsCurrent(document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeFalse();
        table.Rows.Should().HaveCount(3); bus.GetCommittedState().Should().Be(state);
    }

    [Fact]
    public void RedoRefusesLateRequiredTrackingWithoutChangingTheAcceptedCheckpoint()
    {
        var (document, table, row) = Create("body"); var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Accept(bus, document, Entry(document)).Should().BeTrue(); bus.Undo().Should().BeTrue();
        document.Protection = new(ProtectionMode.TrackChangesOnly); bus.RecordExternalMutation();
        var state = bus.GetCommittedState(); var rows = table.Rows.ToArray();
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        table.Rows.Should().Equal(rows); row.RowRevision.Should().Be(RevisionKind.Inserted);
        row.RowRevisionAuthor.Should().Be("Review"); bus.GetCommittedState().Should().Be(state); bus.CanRedo.Should().BeTrue();
        document.Protection = ProtectionSettings.Unprotected;
        bus.Redo().Should().BeTrue(); row.RowRevision.Should().Be(RevisionKind.None);
    }

    [Fact]
    public void UndoRefusesEqualAppliedRowReplacementWithoutRestoringEitherGraph()
    {
        var (document, table, row) = Create("body"); var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Accept(bus, document, Entry(document)).Should().BeTrue();
        var replacement = CloneRow(row); table.Rows[1] = replacement; bus.RecordExternalMutation(); var state = bus.GetCommittedState();
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        table.Rows[1].Should().BeSameAs(replacement); replacement.RowRevision.Should().Be(RevisionKind.None);
        row.RowRevision.Should().Be(RevisionKind.None); bus.GetCommittedState().Should().Be(state); bus.CanUndo.Should().BeTrue();
    }

    [Fact]
    public void LateProtectionAndContentLockDenyResolutionButKeepTheRowDiscoverable()
    {
        var (document, table, row) = Create("ordered-footer"); var entry = Entry(document);
        var bus = new DocumentCommandBus(new Context(document));
        document.Protection = new(ProtectionMode.ReadOnly); bus.RecordExternalMutation(); var protectedState = bus.GetCommittedState();
        RevisionList.Enumerate(document).Should().HaveCount(1);
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeFalse();
        bus.GetCommittedState().Should().Be(protectedState);
        document.Protection = ProtectionSettings.Unprotected;
        row.Cells[0].Paragraphs[0].Runs[0].Control = new ContentControl(ContentControlKind.RichText,
            LockMode: ContentControlLockMode.ContentLocked);
        bus.RecordExternalMutation(); var lockedState = bus.GetCommittedState();
        var locked = Entry(document);
        RevisionResolutionCoordinator.Reject(bus, document, locked).Should().BeFalse();
        table.Rows[1].Should().BeSameAs(row); row.RowRevision.Should().Be(RevisionKind.Inserted);
        bus.GetCommittedState().Should().Be(lockedState);
    }

    [Fact]
    public void KeepingTheRowDoesNotSettleIndependentRunRevisions()
    {
        var (document, table, row) = Create("body"); var run = row.Cells[0].Paragraphs[0].Runs[0];
        run.Revision = RevisionKind.Deleted; run.RevisionAuthor = "Other";
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(2);
        var rowEntry = entries.Single(entry => entry.Target == RevisionEntryTarget.TableRow);
        var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Accept(bus, document, rowEntry).Should().BeTrue();
        row.RowRevision.Should().Be(RevisionKind.None); run.Revision.Should().Be(RevisionKind.Deleted);
        RevisionList.Enumerate(document).Should().ContainSingle().Which.Run.Should().BeSameAs(run);
        bus.Undo().Should().BeTrue(); table.Rows[1].Should().BeSameAs(row); run.Revision.Should().Be(RevisionKind.Deleted);
    }

    private static RevisionEntry Entry(TextDocument document)
    { var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(1); return entries[0]; }
    private static (TextDocument Document, Table Table, TableRow Row) Create(string location)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY_TRAP"));
        var table = Table.Create(2, 1); table.Rows[0].Cells[0] = new TableCell("KEEP"); table.Rows[1].Cells[0] = new TableCell("CHANGE");
        var row = table.Rows[1]; row.RowRevision = RevisionKind.Inserted; row.RowRevisionAuthor = "Review";
        row.RowRevisionDateXml = "2026-01-01T00:00:00Z";
        switch (location)
        {
            case "legacy-header":
                var legacy = new HeaderFooter { Table = table };
                legacy.Paragraphs.AddRange(table.Rows.SelectMany(item => item.Cells).SelectMany(cell => cell.Paragraphs));
                document.Header = legacy; break;
            case "ordered-footer": document.Footer = HeaderFooter.FromOrderedBlocks([table]); break;
            case "footnote": document.Footnotes[7] = Footnote.FromOrderedBlocks(7, [table]); break;
            case "endnote": document.Endnotes[7] = Endnote.FromOrderedBlocks(7, [table]); break;
            case "nested-body":
                var outer = Table.Create(1, 1); outer.Rows[0].Cells[0].NestedTables.Add(table);
                outer.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0); document.Blocks.Add(outer); break;
            default: document.Blocks.Add(table); break;
        }
        return (document, table, row);
    }
    private static TableRow CloneRow(TableRow row)
    {
        var shell = new Table(); shell.Rows.Add(row);
        return ((Table)DocumentModelCloner.CloneBlock(shell, RevisionClonePolicy.Preserve)).Rows.Single();
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
