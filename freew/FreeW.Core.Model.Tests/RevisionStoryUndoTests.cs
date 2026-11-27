using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Xunit.Abstractions;

namespace FreeW.Core.Model.Tests;

public sealed class RevisionStoryUndoTests(ITestOutputHelper output)
{
    private const string Author = "Revision Author";
    private const string Date = "2026-10-01T12:00:00Z";

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void BulkUndoRestoresLegacyStoryParagraphMergeAndRunMetadata(bool accept, bool footer)
    {
        var document = Body();
        var dropped = Revised("removed", Drop(accept));
        var kept = Revised("kept", Keep(accept));
        var formatting = RunFormatting.Default with { Bold = true };
        var revision = new FormatRevision(RunFormatting.Default with { Italic = true }, Author, Date);
        kept.Formatting = formatting;
        kept.FormatRevision = revision;
        var first = Marked(accept, dropped, kept);
        var second = new Paragraph("tail");
        var tail = second.Runs.Single();
        var story = new HeaderFooter();
        story.Paragraphs.AddRange([first, second]);
        if (footer) document.Footer = story; else document.Header = story;

        Cycle(document, accept, () =>
        {
            story.Paragraphs.Should().Equal(second);
            second.Runs.Should().Equal(kept, tail);
            kept.Revision.Should().Be(RevisionKind.None);
            kept.FormatRevision.Should().BeNull();
        }, () =>
        {
            (footer ? document.Footer : document.Header).Should().BeSameAs(story);
            story.Paragraphs.Should().Equal(first, second);
            first.Runs.Should().Equal(dropped, kept);
            second.Runs.Should().Equal(tail);
            AssertMark(first, Drop(accept));
            AssertRevision(dropped, Drop(accept));
            AssertRevision(kept, Keep(accept));
            kept.Formatting.Should().BeSameAs(formatting);
            kept.FormatRevision.Should().BeSameAs(revision);
        });
    }

    public static IEnumerable<object[]> Slots() =>
        from accept in new[] { true, false }
        from nonfinal in new[] { true, false }
        from slot in Enumerable.Range(0, 6)
        select new object[] { accept, nonfinal, slot };

    [Theory]
    [MemberData(nameof(Slots))]
    public void BulkUndoRestoresEverySectionStorySlot(bool accept, bool nonfinal, int slot)
    {
        var document = Body();
        var section = new Section(new PageSettings());
        var marker = (Paragraph)document.Blocks[0];
        marker.SectionBreak = section;
        var owners = nonfinal ? section.HeadersFooters : document.FinalSectionHeadersFooters;
        var run = Revised("removed", Drop(accept));
        var paragraph = new Paragraph();
        paragraph.Runs.Add(run);
        var story = new HeaderFooter();
        story.Paragraphs.Add(paragraph);
        SetSlot(owners, slot, story);
        Cycle(document, accept, () => paragraph.Runs.Should().BeEmpty(), () =>
        {
            document.Blocks[0].Should().BeSameAs(marker);
            marker.SectionBreak.Should().BeSameAs(section);
            GetSlot(owners, slot).Should().BeSameAs(story);
            story.Paragraphs.Should().Equal(paragraph);
            paragraph.Runs.Should().Equal(run);
            AssertRevision(run, Drop(accept));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BulkUndoRestoresSharedStoryIdentityAcrossSectionsAndSlots(bool accept)
    {
        var document = Body();
        var section = new Section(new PageSettings());
        ((Paragraph)document.Blocks[0]).SectionBreak = section;
        var first = Marked(accept, Revised("first", Keep(accept)));
        var second = new Paragraph("second");
        var firstRun = first.Runs.Single();
        var secondRun = second.Runs.Single();
        var story = new HeaderFooter();
        story.Paragraphs.AddRange([first, second]);
        for (var i = 0; i < 6; i++)
        {
            SetSlot(section.HeadersFooters, i, story);
            SetSlot(document.FinalSectionHeadersFooters, i, story);
        }
        Cycle(document, accept, () => story.Paragraphs.Should().Equal(second), () =>
        {
            story.Paragraphs.Should().Equal(first, second);
            first.Runs.Should().Equal(firstRun);
            second.Runs.Should().Equal(secondRun);
            for (var i = 0; i < 6; i++)
            {
                GetSlot(section.HeadersFooters, i).Should().BeSameAs(story);
                GetSlot(document.FinalSectionHeadersFooters, i).Should().BeSameAs(story);
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BulkUndoRestoresHeaderTableNestedRowsCellMergesAndExactFlatAliases(bool accept)
    {
        var document = Body();
        var table = Table.Create(2, 1);
        var keptRow = table.Rows[0];
        keptRow.RowRevision = Keep(accept);
        keptRow.RowRevisionAuthor = Author;
        keptRow.RowRevisionDateXml = Date;
        var removedRow = table.Rows[1];
        removedRow.RowRevision = Drop(accept);
        removedRow.RowRevisionAuthor = Author;
        removedRow.RowRevisionDateXml = Date;
        var cell = keptRow.Cells[0];
        var first = Marked(accept, new Run("first"));
        var second = new Paragraph("second");
        var firstRun = first.Runs.Single();
        var secondRun = second.Runs.Single();
        cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange([first, second]);
        var nested = Table.Create(2, 1);
        var nestedRemoved = nested.Rows[1];
        nestedRemoved.RowRevision = Drop(accept);
        nestedRemoved.RowRevisionAuthor = Author;
        nestedRemoved.RowRevisionDateXml = Date;
        var nestedParagraph = nested.Rows[0].Cells[0].Paragraphs[0];
        var nestedRun = Revised("nested", Drop(accept));
        nestedParagraph.Runs.Add(nestedRun);
        cell.NestedTables.Add(nested);
        var removedParagraph = removedRow.Cells[0].Paragraphs[0];
        var story = new HeaderFooter { Table = table };
        Paragraph[] aliases = [nestedParagraph, second, removedParagraph, first, first];
        story.Paragraphs.AddRange(aliases);
        document.Header = story;
        Cycle(document, accept, () =>
        {
            table.Rows.Should().Equal(keptRow);
            nested.Rows.Should().ContainSingle();
            cell.Paragraphs.Should().Equal(second);
            nestedParagraph.Runs.Should().BeEmpty();
            story.Paragraphs.Should().Equal(second);
        }, () =>
        {
            document.Header.Should().BeSameAs(story);
            story.Table.Should().BeSameAs(table);
            story.Paragraphs.Should().Equal(aliases);
            table.Rows.Should().Equal(keptRow, removedRow);
            keptRow.Cells.Should().Equal(cell);
            keptRow.RowRevision.Should().Be(Keep(accept));
            keptRow.RowRevisionAuthor.Should().Be(Author);
            keptRow.RowRevisionDateXml.Should().Be(Date);
            removedRow.RowRevision.Should().Be(Drop(accept));
            cell.Paragraphs.Should().Equal(first, second);
            first.Runs.Should().Equal(firstRun);
            second.Runs.Should().Equal(secondRun);
            AssertMark(first, Drop(accept));
            cell.NestedTables.Should().Equal(nested);
            nested.Rows[1].Should().BeSameAs(nestedRemoved);
            nestedRemoved.RowRevision.Should().Be(Drop(accept));
            nestedRemoved.RowRevisionAuthor.Should().Be(Author);
            nestedRemoved.RowRevisionDateXml.Should().Be(Date);
            nestedParagraph.Runs.Should().Equal(nestedRun);
            AssertRevision(nestedRun, Drop(accept));
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void BulkUndoRestoresNotesAndTheirParagraphMembership(bool accept, bool endnote)
    {
        var document = Body();
        var first = Marked(accept, Revised("first", Keep(accept)));
        var second = new Paragraph("second");
        var firstRun = first.Runs.Single();
        var secondRun = second.Runs.Single();
        var authored = ParagraphFormatting.Default with { SpaceAfterPt = 24 };
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6 };
        var formatRevision = new ParagraphFormatRevision(previous, Author, Date);
        second.Formatting = authored;
        second.ParagraphFormatRevision = formatRevision;
        var foot = new Footnote(7) { HasAutomaticReferenceMark = false };
        var end = new Endnote(9) { HasAutomaticReferenceMark = false };
        var content = endnote ? end.Content : foot.Content;
        content.AddRange([first, second]);
        if (endnote) document.Endnotes.Add(end.Id, end); else document.Footnotes.Add(foot.Id, foot);
        Cycle(document, accept, () =>
        {
            content.Should().Equal(second);
            second.Formatting.Should().BeSameAs(accept ? authored : previous);
            second.ParagraphFormatRevision.Should().BeNull();
        }, () =>
        {
            second.Formatting.Should().BeSameAs(authored);
            second.ParagraphFormatRevision.Should().BeSameAs(formatRevision);
            content.Should().Equal(first, second);
            first.Runs.Should().Equal(firstRun);
            second.Runs.Should().Equal(secondRun);
            AssertMark(first, Drop(accept));
            AssertRevision(firstRun, Keep(accept));
            if (endnote)
            {
                document.Endnotes.Single().Value.Should().BeSameAs(end);
                end.HasAutomaticReferenceMark.Should().BeFalse();
            }
            else
            {
                document.Footnotes.Single().Value.Should().BeSameAs(foot);
                foot.HasAutomaticReferenceMark.Should().BeFalse();
            }
        });
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public void BulkUndoRestoresRecursivelyNestedShapeText(bool accept, int owner)
    {
        var document = Body();
        var first = Marked(accept, Revised("shape", Keep(accept)));
        var second = new Paragraph("tail");
        var firstRun = first.Runs.Single();
        var tail = second.Runs.Single();
        var inner = new Shape();
        inner.TextParagraphs.AddRange([first, second]);
        var middle = new Paragraph();
        var innerRun = new Run("") { Shape = inner };
        middle.Runs.Add(innerRun);
        var outer = new Shape();
        outer.TextParagraphs.Add(middle);
        var carrier = new Paragraph();
        var outerRun = new Run("") { Shape = outer };
        carrier.Runs.Add(outerRun);
        switch (owner)
        {
            case 0: document.Blocks.Add(carrier); break;
            case 1: document.Header = new HeaderFooter(); document.Header.Paragraphs.Add(carrier); break;
            case 2:
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0].Paragraphs.Add(carrier);
                document.Blocks.Add(table);
                break;
            case 3:
                var note = new Footnote(1);
                note.Content.Add(carrier);
                document.Footnotes.Add(note.Id, note);
                break;
        }
        Cycle(document, accept, () => inner.TextParagraphs.Should().Equal(second), () =>
        {
            carrier.Runs.Should().Equal(outerRun);
            outerRun.Shape.Should().BeSameAs(outer);
            outer.TextParagraphs.Should().Equal(middle);
            middle.Runs.Should().Equal(innerRun);
            innerRun.Shape.Should().BeSameAs(inner);
            inner.TextParagraphs.Should().Equal(first, second);
            first.Runs.Should().Equal(firstRun);
            second.Runs.Should().Equal(tail);
            AssertMark(first, Drop(accept));
            AssertRevision(firstRun, Keep(accept));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BulkUndoRestoresKeptBodyMoveId(bool accept)
    {
        var document = Body();
        var run = Revised("move", Keep(accept));
        run.MoveRevisionId = 42;
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Runs.Add(run);
        Cycle(document, accept, () => run.MoveRevisionId.Should().BeNull(), () =>
        {
            paragraph.Runs.Last().Should().BeSameAs(run);
            run.MoveRevisionId.Should().Be(42);
            AssertRevision(run, Keep(accept));
        });
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public void SingleMoveUndoRestoresBothParagraphsIncludingNonbodyPartner(bool accept, bool targetSource, bool nonbody)
    {
        var document = Body();
        var targetParagraph = (Paragraph)document.Blocks[0];
        var partnerParagraph = new Paragraph();
        if (nonbody)
        {
            document.Header = new HeaderFooter();
            document.Header.Paragraphs.Add(partnerParagraph);
        }
        else document.Blocks.Add(partnerParagraph);
        var source = Revised("move", RevisionKind.Deleted);
        var destination = Revised("move", RevisionKind.Inserted);
        source.MoveRevisionId = destination.MoveRevisionId = 17;
        var target = targetSource ? source : destination;
        var partner = targetSource ? destination : source;
        targetParagraph.Runs.Add(target);
        partnerParagraph.Runs.Add(partner);
        var originalTargetRuns = targetParagraph.Runs.ToArray();
        var entry = RevisionList.Enumerate(document).Single(e => ReferenceEquals(e.Run, target));
        var bus = Bus(document);
        void Resolved()
        {
            var kept = accept ? destination : source;
            var dropped = accept ? source : destination;
            kept.Revision.Should().Be(RevisionKind.None);
            targetParagraph.Runs.Concat(partnerParagraph.Runs).Should().NotContain(dropped);
        }
        void Restored()
        {
            targetParagraph.Runs.Should().Equal(originalTargetRuns);
            partnerParagraph.Runs.Should().Equal(partner);
            AssertRevision(source, RevisionKind.Deleted);
            AssertRevision(destination, RevisionKind.Inserted);
            source.MoveRevisionId.Should().Be(17);
            destination.MoveRevisionId.Should().Be(17);
        }
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry) : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        Resolved(); bus.Undo().Should().BeTrue(); Restored();
        bus.Redo().Should().BeTrue(); Resolved(); bus.Undo().Should().BeTrue(); Restored();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SameParagraphMoveKeepsItsFocusedSnapshot(bool accept)
    {
        var document = Body();
        var paragraph = (Paragraph)document.Blocks[0];
        var source = Revised("move", RevisionKind.Deleted);
        var destination = Revised("move", RevisionKind.Inserted);
        source.MoveRevisionId = destination.MoveRevisionId = 23;
        paragraph.Runs.AddRange([source, destination]);
        var original = paragraph.Runs.ToArray();
        document.Header = new HeaderFooter("header");
        var entry = RevisionList.Enumerate(document).Single(item => ReferenceEquals(item.Run, source));
        var bus = Bus(document);
        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry) : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        paragraph.Runs.Should().NotContain(accept ? source : destination);
        var unrelated = new Paragraph("unrelated membership");
        document.Header.Paragraphs.Add(unrelated);
        bus.Undo().Should().BeTrue();
        paragraph.Runs.Should().Equal(original);
        AssertRevision(source, RevisionKind.Deleted);
        AssertRevision(destination, RevisionKind.Inserted);
        document.Header.Paragraphs.Last().Should().BeSameAs(unrelated);
    }

    [Fact]
    public void FormattingOnlyMoveEntryKeepsItsFocusedSnapshotWithoutResolvingThePair()
    {
        var document = Body();
        var run = Revised("move", RevisionKind.Inserted);
        run.MoveRevisionId = 31;
        var authored = RunFormatting.Default with { Bold = true };
        var previous = RunFormatting.Default with { Italic = true };
        run.Formatting = authored;
        var format = new FormatRevision(previous, Author, Date);
        run.FormatRevision = format;
        ((Paragraph)document.Blocks[0]).Runs.Add(run);
        var partner = Revised("move", RevisionKind.Deleted);
        partner.MoveRevisionId = 31;
        document.Header = new HeaderFooter();
        var partnerParagraph = new Paragraph();
        partnerParagraph.Runs.Add(partner);
        document.Header.Paragraphs.Add(partnerParagraph);
        var entry = RevisionList.Enumerate(document).Single(item => ReferenceEquals(item.Run, run) && item.Kind == RevisionEntryKind.Formatting);
        var bus = Bus(document);
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue();
        run.Formatting.Should().BeSameAs(previous);
        AssertRevision(run, RevisionKind.Inserted);
        AssertRevision(partner, RevisionKind.Deleted);
        var unrelated = new Paragraph("unrelated membership");
        document.Header.Paragraphs.Add(unrelated);
        bus.Undo().Should().BeTrue();
        run.Formatting.Should().BeSameAs(authored);
        run.FormatRevision.Should().BeSameAs(format);
        partnerParagraph.Runs.Should().Equal(partner);
        document.Header.Paragraphs.Last().Should().BeSameAs(unrelated);
    }

    [Fact]
    public void OrdinarySingleEntryKeepsItsFocusedSnapshot()
    {
        var assembly = typeof(TextDocument).Assembly;
        output.WriteLine($"Culture={CultureInfo.CurrentCulture.Name}; UI={CultureInfo.CurrentUICulture.Name}; decimal={CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator}");
        output.WriteLine($"Loaded {assembly.Location}; version={assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}; SHA256={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location)))}");
        var document = Body();
        var paragraph = (Paragraph)document.Blocks[0];
        var run = Revised("new", RevisionKind.Inserted);
        paragraph.Runs.Add(run);
        document.Header = new HeaderFooter("header");
        var bus = Bus(document);
        var entry = RevisionList.Enumerate(document).Single();
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeTrue();
        var unrelated = new Paragraph("later membership outside this command");
        document.Header.Paragraphs.Add(unrelated);
        bus.Undo().Should().BeTrue();
        document.Header.Paragraphs.Last().Should().BeSameAs(unrelated);
        AssertRevision(run, RevisionKind.Inserted);
    }

    private static void Cycle(TextDocument document, bool accept, Action resolved, Action restored)
    {
        var bus = Bus(document);
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document) : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        resolved(); bus.Undo().Should().BeTrue(); restored();
        bus.Redo().Should().BeTrue(); resolved(); bus.Undo().Should().BeTrue(); restored();
    }

    private static TextDocument Body()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("body"));
        return document;
    }

    private static RevisionKind Drop(bool accept) => accept ? RevisionKind.Deleted : RevisionKind.Inserted;
    private static RevisionKind Keep(bool accept) => accept ? RevisionKind.Inserted : RevisionKind.Deleted;
    private static Run Revised(string text, RevisionKind kind) => new(text) { Revision = kind, RevisionAuthor = Author, RevisionDateXml = Date };
    private static Paragraph Marked(bool accept, params Run[] runs)
    {
        var paragraph = new Paragraph { MarkRevision = Drop(accept), MarkRevisionAuthor = Author, MarkRevisionDateXml = Date };
        paragraph.Runs.AddRange(runs);
        return paragraph;
    }
    private static void AssertRevision(Run run, RevisionKind kind)
    {
        run.Revision.Should().Be(kind); run.RevisionAuthor.Should().Be(Author); run.RevisionDateXml.Should().Be(Date);
    }
    private static void AssertMark(Paragraph paragraph, RevisionKind kind)
    {
        paragraph.MarkRevision.Should().Be(kind); paragraph.MarkRevisionAuthor.Should().Be(Author); paragraph.MarkRevisionDateXml.Should().Be(Date);
    }
    private static HeaderFooter? GetSlot(SectionHeadersFooters slots, int slot) => slot switch
    {
        0 => slots.Header, 1 => slots.Footer, 2 => slots.EvenHeader, 3 => slots.EvenFooter, 4 => slots.FirstHeader, _ => slots.FirstFooter
    };
    private static void SetSlot(SectionHeadersFooters slots, int slot, HeaderFooter story)
    {
        switch (slot)
        {
            case 0: slots.Header = story; break; case 1: slots.Footer = story; break;
            case 2: slots.EvenHeader = story; break; case 3: slots.EvenFooter = story; break;
            case 4: slots.FirstHeader = story; break; case 5: slots.FirstFooter = story; break;
        }
    }
    private static DocumentCommandBus Bus(TextDocument document) => new(new Context(document));
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
