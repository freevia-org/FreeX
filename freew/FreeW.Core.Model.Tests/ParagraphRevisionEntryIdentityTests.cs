namespace FreeW.Core.Model.Tests;

public sealed class ParagraphRevisionEntryIdentityTests
{
    [Theory]
    [InlineData("manual-properties")]
    [InlineData("unknown-role")]
    [InlineData("generated-as-run")]
    [InlineData("generated-as-mark")]
    [InlineData("mismatched-paragraph")]
    [InlineData("mismatched-kind")]
    public void RoleOrPayloadForgeryDoesNotAcquireParagraphPropertiesAuthority(string mode)
    {
        var (document, paragraph, bus) = Create(); var original = Entry(document);
        var other = new Paragraph("Other") { ParagraphFormatRevision = paragraph.ParagraphFormatRevision, StyleId = "Heading1" };
        document.Blocks.Add(other); var revision = paragraph.ParagraphFormatRevision; var raw = paragraph.Formatting;
        var forged = mode switch
        {
            "manual-properties" => new RevisionEntry(0, original.Kind, original.Author, original.DateXml, original.Text, paragraph, null)
                { Target = RevisionEntryTarget.ParagraphProperties },
            "unknown-role" => original with { Target = (RevisionEntryTarget)999 },
            "generated-as-run" => original with { Target = RevisionEntryTarget.Run },
            "generated-as-mark" => original with { Target = RevisionEntryTarget.ParagraphMark },
            "mismatched-paragraph" => original with { Paragraph = other },
            _ => original with { Kind = RevisionEntryKind.Insertion },
        };
        RevisionList.IsCurrent(document, forged).Should().BeFalse();
        RevisionList.IsSameTarget(original, forged).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(bus, document, forged).Should().BeFalse();
        paragraph.StyleId.Should().Be("Heading1"); paragraph.Formatting.Should().BeSameAs(raw);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision); other.ParagraphFormatRevision.Should().BeSameAs(revision);
        other.StyleId.Should().Be("Heading1"); bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData("body")]
    [InlineData("cell")]
    [InlineData("header")]
    public void AliasIntroducedAfterCaptureInvalidatesTheOriginalBodyAuthority(string location)
    {
        var (document, paragraph, bus) = Create(); var entry = Entry(document); var revision = paragraph.ParagraphFormatRevision;
        AddAlias(document, paragraph, location); var notifications = 0; bus.Changed += () => notifications++;
        RevisionList.IsCurrent(document, entry).Should().BeFalse();
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeFalse();
        paragraph.StyleId.Should().Be("Heading1"); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.Runs.Single().Text.Should().Be("Properties"); notifications.Should().Be(0); bus.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData("body")]
    [InlineData("header")]
    public void InitiallyAmbiguousParagraphDoesNotSelectAFirstOwnerOrLoseLegacyRows(string location)
    {
        var (document, paragraph, bus) = Create(); var run = paragraph.Runs.Single();
        run.Revision = RevisionKind.Inserted; paragraph.MarkRevision = RevisionKind.Deleted;
        AddAlias(document, paragraph, location);
        var rows = RevisionList.Enumerate(document);
        rows.Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().BeEmpty();
        rows.Should().HaveCount(4); rows.Select(entry => entry.Run).Should().Equal(run, null, run, null);
        rows.Select(entry => entry.Kind).Should().Equal(RevisionEntryKind.Insertion, RevisionEntryKind.Deletion,
            RevisionEntryKind.Insertion, RevisionEntryKind.Deletion);
        paragraph.ParagraphFormatRevision.Should().NotBeNull(); bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void EqualRawFormattingReplacementRemainsTheSamePendingChange()
    {
        var (document, paragraph, bus) = Create(); var entry = Entry(document); var revision = paragraph.ParagraphFormatRevision;
        var equal = paragraph.Formatting with { TabStops = paragraph.Formatting.TabStops.ToArray() }; paragraph.Formatting = equal;
        RevisionList.IsCurrent(document, entry).Should().BeTrue();
        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        bus.Undo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.Formatting.Should().BeSameAs(equal); RevisionList.IsCurrent(document, entry).Should().BeTrue();
        bus.Redo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeNull();
    }

    [Fact]
    public void FreshEnumerationMatchesTheSameSourceWithoutSharingOpaqueWitnessObjects()
    {
        var (document, _, _) = Create(); var first = Entry(document); var second = Entry(document);
        first.Should().NotBeSameAs(second); RevisionList.IsSameTarget(first, second).Should().BeTrue();
        RevisionList.IsCurrent(document, first).Should().BeTrue(); RevisionList.IsCurrent(document, second).Should().BeTrue();
    }

    [Fact]
    public void LegacyRecordWithRunChangesRecomputeTheDefaultRunOrMarkRole()
    {
        var document = new TextDocument(); var paragraph = new Paragraph("Legacy") { MarkRevision = RevisionKind.Inserted };
        var run = paragraph.Runs.Single(); run.Revision = RevisionKind.Inserted; document.Blocks.Add(paragraph);
        var original = new RevisionEntry(0, RevisionEntryKind.Insertion, null, null, run.Text, paragraph, run);
        var mark = original with { Run = null, Text = FormattingMarks.Pilcrow.ToString() };
        var backToRun = mark with { Run = run, Text = run.Text };
        original.Target.Should().Be(RevisionEntryTarget.Run); mark.Target.Should().Be(RevisionEntryTarget.ParagraphMark);
        backToRun.Target.Should().Be(RevisionEntryTarget.Run);
        RevisionList.Accept(document, mark).Should().BeTrue(); paragraph.MarkRevision.Should().Be(RevisionKind.None);
        run.Revision.Should().Be(RevisionKind.Inserted); RevisionList.Accept(document, backToRun).Should().BeTrue();
        run.Revision.Should().Be(RevisionKind.None);
    }

    [Fact]
    public void LongMultiRunPropertiesPreviewIsABoundedLiteralPrefixWithoutChangingSource()
    {
        var (document, paragraph, _) = Create(); paragraph.Runs.Clear();
        var parts = Enumerable.Range(0, 12).Select(index => new string((char)('A' + index), index < 4 ? 17 : 4000)).ToArray();
        foreach (var part in parts) paragraph.Runs.Add(new Run(part));
        var runs = paragraph.Runs.ToArray(); var revision = paragraph.ParagraphFormatRevision;
        var style = paragraph.StyleId; var formatting = paragraph.Formatting;
        var entry = Entry(document);
        entry.Text.Length.Should().BeInRange(80, 128);
        entry.Text.Should().NotBeEmpty();
        entry.Text.Should().Be(string.Concat(parts)[..entry.Text.Length]);
        paragraph.Runs.Should().Equal(runs); paragraph.Runs.Select(run => run.Text).Should().Equal(parts);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision); paragraph.StyleId.Should().Be(style);
        paragraph.Formatting.Should().BeSameAs(formatting);
    }

    [Fact]
    public void EmptyPropertiesPreviewUsesPilcrowWithoutAuthoringText()
    {
        var (document, paragraph, _) = Create(); paragraph.Runs.Clear();
        var revision = paragraph.ParagraphFormatRevision; var formatting = paragraph.Formatting;
        Entry(document).Text.Should().Be(FormattingMarks.Pilcrow.ToString());
        paragraph.Runs.Should().BeEmpty(); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.Formatting.Should().BeSameAs(formatting);
    }

    private static void AddAlias(TextDocument document, Paragraph paragraph, string location)
    {
        if (location == "body") document.Blocks.Add(paragraph);
        else if (location == "header")
        { var header = new HeaderFooter(); header.Paragraphs.Add(paragraph); document.FinalSectionHeadersFooters.Header = header; }
        else
        {
            var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(table);
        }
    }
    private static RevisionEntry Entry(TextDocument document) => RevisionList.Enumerate(document)
        .Single(entry => entry.Target == RevisionEntryTarget.ParagraphProperties);
    private static (TextDocument, Paragraph, DocumentCommandBus) Create()
    {
        var document = new TextDocument(); var previous = ParagraphFormatting.Default with { TabStops = new List<TabStop> { new(18) } };
        var paragraph = new Paragraph("Properties") { StyleId = "Heading1",
            Formatting = previous with { SpaceAfterPt = 24, SpaceAfterIsSet = true, TabStops = new List<TabStop> { new(36) } },
            ParagraphFormatRevision = new ParagraphFormatRevision(previous, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        document.Blocks.Add(paragraph); return (document, paragraph, new DocumentCommandBus(new Context(document)));
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
