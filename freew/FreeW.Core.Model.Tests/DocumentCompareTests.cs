using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.Model.Tests;

public class DocumentCompareTests
{
    private const string Author = "Reviewer";
    private const string DateXml = "2026-06-17T12:00:00Z";

    private static TextDocument DocWith(params string[] paragraphs)
    {
        var doc = new TextDocument();
        foreach (var text in paragraphs)
            doc.Blocks.Add(new Paragraph(text));
        return doc;
    }

    private static void AddPreservedSafetyShell(TextDocument doc, string marker)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace cp = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
        XNamespace vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

        doc.Preserved.OriginalSettings = new XElement(w + "settings", new XElement(w + "proofState"));
        doc.Preserved.OriginalCustomProperties = new XElement(
            cp + "Properties",
            new XElement(cp + "property", new XAttribute("name", marker), new XElement(vt + "lpwstr", marker)));
        doc.Preserved.Parts.Add(new PreservedPart(
            "/customXml/review-safety.xml",
            Encoding.UTF8.GetBytes(marker),
            "application/xml",
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml"));
        doc.Preserved.ContentTypeDefaults["xml"] = "application/xml";
    }

    [Fact]
    public void IdenticalDocuments_ProduceNoRevisions()
    {
        var original = DocWith("Hello world", "Second paragraph");
        var revised = DocWith("Hello world", "Second paragraph");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        TrackChanges.HasRevisions(result).Should().BeFalse();
        result.Paragraphs.Select(p => p.PlainText)
            .Should().Equal("Hello world", "Second paragraph");
    }

    [Fact]
    public void IdenticalDocuments_PreserveSpanningFieldOwnership()
    {
        var original = DocWith("A", "Alpha, 1");
        var revised = DocWith("A", "Alpha, 1");
        var revisedParagraphs = revised.Paragraphs.ToArray();
        var field = new ComplexField(" INDEX \\h \"A\" ");
        revisedParagraphs[0].SpanningFieldStart = field;
        revisedParagraphs[0].SpanningFieldOwner = field;
        revisedParagraphs[1].SpanningFieldOwner = field;
        revisedParagraphs[1].EndsSpanningField = true;

        var result = DocumentCompare.Compare(original, revised, Author, DateXml).Paragraphs.ToArray();

        result[0].SpanningFieldStart.Should().Be(revisedParagraphs[0].SpanningFieldStart);
        result.Should().OnlyContain(paragraph => paragraph.SpanningFieldOwner == field);
        result[1].EndsSpanningField.Should().BeTrue();
    }

    [Fact]
    public void InsertedFloatingTable_PreservesCompleteTableShell()
    {
        var original = new TextDocument();
        var revised = new TextDocument();
        var table = Table.Create(1, 1);
        table.TableStyleId = "TableGrid";
        table.PreferredWidthPt = 240;
        table.Alignment = TableAlignment.Right;
        table.IndentFromLeftPt = 12;
        table.FloatingPosition = new TableFloatingPosition(
            HorizontalAnchor: TableHorizontalAnchor.Page,
            VerticalAnchor: TableVerticalAnchor.Margin,
            HorizontalAlignment: TableHorizontalPositionAlignment.Outside,
            VerticalOffsetPt: 18);
        table.FloatingTableAllowsOverlap = false;
        table.CellSpacingPt = 2;
        revised.Blocks.Add(table);

        var cloned = DocumentCompare.Compare(original, revised, Author, DateXml)
            .Blocks.OfType<Table>().Single();

        cloned.TableStyleId.Should().Be("TableGrid");
        cloned.PreferredWidthPt.Should().Be(240);
        cloned.Alignment.Should().Be(TableAlignment.Right);
        cloned.IndentFromLeftPt.Should().Be(12);
        cloned.FloatingPosition.Should().Be(table.FloatingPosition);
        cloned.FloatingTableAllowsOverlap.Should().BeFalse();
        cloned.CellSpacingPt.Should().Be(2);
    }

    [Fact]
    public void InsertedNestedTable_PreservesFieldsAndStripsIncomingRevisions()
    {
        var revised = new TextDocument();
        var table = Table.Create(1, 1);
        table.Rows[0].RowRevision = RevisionKind.Inserted;
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
        paragraph.MarkRevision = RevisionKind.Deleted;
        paragraph.ParagraphFormatRevision = new ParagraphFormatRevision(
            ParagraphFormatting.Default,
            "Prior reviewer",
            DateXml);
        var fieldRun = Run.ComplexFieldRun(" REF Total ", "42");
        fieldRun.Revision = RevisionKind.Inserted;
        fieldRun.MoveRevisionId = 8;
        fieldRun.FormatRevision = new FormatRevision(RunFormatting.Default, "Prior reviewer", DateXml);
        paragraph.Runs.Add(fieldRun);

        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs.Single().Runs.Add(
            Run.TableFormulaFieldRun(new TableFormulaField("=SUM(ABOVE)"), "42"));
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        revised.Blocks.Add(table);

        var cloned = DocumentCompare.Compare(new TextDocument(), revised, Author, DateXml)
            .Blocks.OfType<Table>().Single();

        cloned.Should().NotBeSameAs(table);
        cloned.Rows[0].RowRevision.Should().Be(RevisionKind.None);
        var clonedParagraph = cloned.Rows[0].Cells[0].Paragraphs.Single();
        clonedParagraph.MarkRevision.Should().Be(RevisionKind.None);
        clonedParagraph.ParagraphFormatRevision.Should().BeNull();
        clonedParagraph.Runs.Single().ComplexField!.Instruction.Should().Be(" REF Total ");
        clonedParagraph.Runs.Single().Revision.Should().Be(RevisionKind.None);
        clonedParagraph.Runs.Single().MoveRevisionId.Should().BeNull();
        clonedParagraph.Runs.Single().FormatRevision.Should().BeNull();
        cloned.Rows[0].Cells[0].NestedTables.Single()
            .Rows[0].Cells[0].Paragraphs.Single().Runs.Single().TableFormula
            .Should().Be(new TableFormulaField("=SUM(ABOVE)"));
    }

    [Fact]
    public void InsertedTableWithNestedTable_PreservesNestedTable()
    {
        var original = new TextDocument();
        var revised = new TextDocument();

        var outerTable = Table.Create(1, 1);
        var nestedTable = Table.Create(1, 1);
        nestedTable.Rows[0].Cells[0] = new TableCell("nested cell text");
        outerTable.Rows[0].Cells[0].NestedTables.Add(nestedTable);
        // Word requires a cell that hosts a table to still carry a trailing paragraph.
        outerTable.Rows[0].Cells[0].Paragraphs.Add(new Paragraph(string.Empty));
        revised.Blocks.Add(outerTable);

        var cloned = DocumentCompare.Compare(original, revised, Author, DateXml)
            .Blocks.OfType<Table>().Single();

        var clonedCell = cloned.Rows[0].Cells[0];
        clonedCell.NestedTables.Should().ContainSingle();
        var clonedNestedTable = clonedCell.NestedTables[0];
        clonedNestedTable.Should().NotBeSameAs(nestedTable);
        clonedNestedTable.Rows[0].Cells[0].Paragraphs.Single().PlainText.Should().Be("nested cell text");
    }

    [Fact]
    public void IdenticalDocuments_PreserveSharedBlockContentControlRegion()
    {
        var control = BlockContentControl.BibliographyRegion();
        var original = DocWith("References", "Entry");
        var revised = DocWith("References", "Entry");
        foreach (var block in revised.Blocks)
            block.BlockContentControl = control;

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Blocks.Should().HaveCount(2);
        result.Blocks[0].BlockContentControl.Should().Be(control);
        ReferenceEquals(result.Blocks[1].BlockContentControl, result.Blocks[0].BlockContentControl).Should().BeTrue();
    }

    [Fact]
    public void InsertedParagraph_IsMarkedInserted()
    {
        var original = DocWith("Keep this", "Tail");
        var revised = DocWith("Keep this", "Brand new line", "Tail");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraphs = result.Paragraphs.ToList();
        paragraphs.Select(p => p.PlainText).Should().Equal("Keep this", "Brand new line", "Tail");

        // The unchanged paragraphs carry no marks.
        paragraphs[0].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.None);
        paragraphs[2].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.None);

        // The inserted paragraph is entirely tracked as an insertion, stamped with author + date.
        paragraphs[1].Runs.Should().NotBeEmpty();
        paragraphs[1].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.Inserted);
        paragraphs[1].Runs.Should().OnlyContain(r => r.RevisionAuthor == Author && r.RevisionDateXml == DateXml);
    }

    [Fact]
    public void DeletedParagraph_IsKeptAndMarkedDeleted()
    {
        var original = DocWith("Keep this", "Doomed paragraph", "Tail");
        var revised = DocWith("Keep this", "Tail");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraphs = result.Paragraphs.ToList();
        // The deleted paragraph is kept in the result (struck-through), in its original position.
        paragraphs.Select(p => p.PlainText).Should().Equal("Keep this", "Doomed paragraph", "Tail");

        paragraphs[1].Runs.Should().NotBeEmpty();
        paragraphs[1].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.Deleted);
        paragraphs[1].Runs.Should().OnlyContain(r => r.RevisionAuthor == Author && r.RevisionDateXml == DateXml);

        // Accepting the comparison drops the deletion's text (an empty paragraph stays behind, since
        // run-level accept does not remove the paragraph container) and leaves the surviving text.
        TrackChanges.AcceptAll(result);
        result.Paragraphs.Select(p => p.PlainText).Where(t => t.Length > 0)
            .Should().Equal("Keep this", "Tail");
    }

    [Fact]
    public void WordLevelChange_MarksOnlyChangedWords()
    {
        var original = DocWith("the quick brown fox");
        var revised = DocWith("the quick red fox");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();

        // Unchanged words stay ordinary; "brown" is deleted, "red" is inserted.
        var deleted = paragraph.Runs.Where(r => r.Revision == RevisionKind.Deleted).Select(r => r.Text.Trim());
        var inserted = paragraph.Runs.Where(r => r.Revision == RevisionKind.Inserted).Select(r => r.Text.Trim());
        var normal = paragraph.Runs.Where(r => r.Revision == RevisionKind.None).Select(r => r.Text.Trim());

        deleted.Should().Equal("brown");
        inserted.Should().Equal("red");
        normal.Should().Contain(new[] { "the", "quick", "fox" });

        // Every revision run is attributed; accepting yields exactly the revised text.
        paragraph.Runs.Where(r => r.Revision != RevisionKind.None)
            .Should().OnlyContain(r => r.RevisionAuthor == Author && r.RevisionDateXml == DateXml);

        TrackChanges.AcceptAll(result);
        result.Paragraphs.Single().PlainText.Should().Be("the quick red fox");
    }

    [Fact]
    public void WordLevelChange_MapsRevisedBookmarkAroundSurvivingText()
    {
        var original = DocWith("A old C");
        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("A "));
        revisedParagraph.Runs.Add(new Run("new "));
        revisedParagraph.Runs.Add(new Run("C"));
        revisedParagraph.BookmarkNames.Add("Target");
        revisedParagraph.BookmarkBoundaries.Add(new BookmarkBoundary("8", BookmarkBoundaryKind.Start, 2, "Target"));
        revisedParagraph.BookmarkBoundaries.Add(new BookmarkBoundary("8", BookmarkBoundaryKind.End, 3));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();
        paragraph.BookmarkBoundaries.Should().HaveCount(2);
        var start = paragraph.BookmarkBoundaries[0];
        var end = paragraph.BookmarkBoundaries[1];
        paragraph.Runs[start.RunIndex].Text.Should().Be("C");
        end.RunIndex.Should().Be(start.RunIndex + 1);
    }

    [Fact]
    public void Compare_DoesNotMutateInputs()
    {
        var original = DocWith("alpha beta");
        var revised = DocWith("alpha gamma");

        DocumentCompare.Compare(original, revised, Author, DateXml);

        TrackChanges.HasRevisions(original).Should().BeFalse();
        TrackChanges.HasRevisions(revised).Should().BeFalse();
        original.Paragraphs.Single().PlainText.Should().Be("alpha beta");
        revised.Paragraphs.Single().PlainText.Should().Be("alpha gamma");
    }

    [Fact]
    public void RejectingComparison_RestoresOriginalText()
    {
        var original = DocWith("one two three");
        var revised = DocWith("one four three");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        TrackChanges.RejectAll(result);
        result.Paragraphs.Single().PlainText.Should().Be("one two three");
    }

    // --- CompareSettings depth ---------------------------------------------------

    [Fact]
    public void CompareSettings_Default_AllChangeTypesEnabled()
    {
        // All flags must default to true so passing no settings preserves existing behaviour.
        var settings = CompareSettings.Default;
        settings.Insertions.Should().BeTrue();
        settings.Deletions.Should().BeTrue();
        settings.Moves.Should().BeTrue();
        settings.Comments.Should().BeTrue();
        settings.Formatting.Should().BeTrue();
        settings.CaseChanges.Should().BeTrue();
        settings.Whitespace.Should().BeTrue();
        settings.ShowChangesIn.Should().Be(CompareShowChangesIn.NewDocument);
    }

    [Fact]
    public void Compare_WithDefaultSettings_MatchesNoSettingsOverload()
    {
        // The two-argument and five-argument Compare calls must produce identical results.
        var original = DocWith("alpha beta");
        var revised = DocWith("alpha gamma");

        var withDefaults  = DocumentCompare.Compare(original, revised, Author, DateXml, CompareSettings.Default);
        var withoutSettings = DocumentCompare.Compare(original, revised, Author, DateXml);

        // Same paragraph count; same revision kinds on matching tokens.
        withDefaults.Paragraphs.Count().Should().Be(withoutSettings.Paragraphs.Count());
        withDefaults.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Revision != RevisionKind.None).Count()
            .Should().Be(withoutSettings.Paragraphs.SelectMany(p => p.Runs).Where(r => r.Revision != RevisionKind.None).Count());
    }

    [Fact]
    public void Compare_InsertionsSuppressed_InsertedTokensAreOrdinaryRuns()
    {
        var original = DocWith("the brown fox");
        var revised  = DocWith("the quick red fox");

        var settings = new CompareSettings { Insertions = false };
        var result = DocumentCompare.Compare(original, revised, Author, DateXml, settings);

        var paragraph = result.Paragraphs.Single();
        // No inserted revision marks; deleted tokens are still marked.
        paragraph.Runs.Should().NotContain(r => r.Revision == RevisionKind.Inserted,
            "insertions flag is false — no inserted marks must appear");
        paragraph.Runs.Should().Contain(r => r.Revision == RevisionKind.Deleted,
            "deletions flag is true — deleted marks must still appear");
    }

    [Fact]
    public void Compare_DeletionsSuppressed_DeletedTokensAreDropped()
    {
        var original = DocWith("the brown fox");
        var revised  = DocWith("the red fox");

        var settings = new CompareSettings { Deletions = false };
        var result = DocumentCompare.Compare(original, revised, Author, DateXml, settings);

        var paragraph = result.Paragraphs.Single();
        // Deleted tokens are dropped entirely; inserted tokens are still marked.
        paragraph.Runs.Should().NotContain(r => r.Revision == RevisionKind.Deleted,
            "deletions flag is false — no deleted marks must appear");
        paragraph.Runs.Should().Contain(r => r.Revision == RevisionKind.Inserted,
            "insertions flag is true — inserted marks must still appear");
    }

    [Fact]
    public void Compare_BothSuppressed_ProducesNoRevisionMarks()
    {
        var original = DocWith("hello world");
        var revised  = DocWith("goodbye universe");

        var settings = new CompareSettings { Insertions = false, Deletions = false };
        var result = DocumentCompare.Compare(original, revised, Author, DateXml, settings);

        result.Paragraphs.SelectMany(p => p.Runs)
            .Should().NotContain(r => r.Revision != RevisionKind.None,
                "both insertion and deletion tracking suppressed — result must contain no revision marks");
    }

    [Fact]
    public void Compare_CaseChangesSuppressed_PreservesRevisedCasingWithoutRevisionMarks()
    {
        var original = DocWith("Status: Draft");
        var revised = DocWith("status: draft");

        var result = DocumentCompare.Compare(
            original,
            revised,
            Author,
            DateXml,
            new CompareSettings { CaseChanges = false });

        result.Paragraphs.Single().PlainText.Should().Be("status: draft");
        TrackChanges.HasRevisions(result).Should().BeFalse();
    }

    [Fact]
    public void Compare_WhitespaceSuppressed_PreservesRevisedWhitespaceWithoutRevisionMarks()
    {
        var original = DocWith("alpha beta\tgamma");
        var revised = DocWith("alpha   beta gamma");

        var result = DocumentCompare.Compare(
            original,
            revised,
            Author,
            DateXml,
            new CompareSettings { Whitespace = false });

        result.Paragraphs.Single().PlainText.Should().Be("alpha   beta gamma");
        TrackChanges.HasRevisions(result).Should().BeFalse();
    }

    [Fact]
    public void Compare_CaseAndWhitespaceSuppressed_StillTracksSubstantiveWordChanges()
    {
        var original = DocWith("Alpha beta");
        var revised = DocWith("alpha   delta");

        var result = DocumentCompare.Compare(
            original,
            revised,
            Author,
            DateXml,
            new CompareSettings { CaseChanges = false, Whitespace = false });

        var paragraph = result.Paragraphs.Single();
        paragraph.Runs.Where(run => run.Revision == RevisionKind.Deleted)
            .Select(run => run.Text.Trim()).Should().Equal("beta");
        paragraph.Runs.Where(run => run.Revision == RevisionKind.Inserted)
            .Select(run => run.Text.Trim()).Should().Equal("delta");
    }

    [Fact]
    public void Compare_DefaultSettings_TracksCaseAndWhitespaceChanges()
    {
        var original = DocWith("Alpha beta");
        var revised = DocWith("alpha  beta");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        TrackChanges.HasRevisions(result).Should().BeTrue();
    }

    [Fact]
    public void Compare_ShowChangesIn_StoredOnSettings()
    {
        // The ShowChangesIn flag is a dialog/presentation concept; the engine doesn't act on it, but
        // it must round-trip through the CompareSettings so the calling command can use it.
        var settings = new CompareSettings { ShowChangesIn = CompareShowChangesIn.Original };
        settings.ShowChangesIn.Should().Be(CompareShowChangesIn.Original);
    }

    [Fact]
    public void Compare_FormatOnlyRunChange_TracksPreviousFormatting()
    {
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("plain"));
        originalParagraph.Runs.Add(new Run(" keeps its format", new RunFormatting { Italic = true }));
        original.Blocks.Add(originalParagraph);

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("plain", new RunFormatting { Bold = true }));
        revisedParagraph.Runs.Add(new Run(" keeps its format", new RunFormatting { Italic = true }));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);
        var runs = result.Paragraphs.Single().Runs;

        runs[0].Formatting.Bold.Should().BeTrue();
        runs[0].FormatRevision.Should().Be(new FormatRevision(RunFormatting.Default, Author, DateXml));
        runs[1].FormatRevision.Should().BeNull();
        TrackChanges.HasRevisions(result).Should().BeTrue();

        TrackChanges.RejectAll(result);
        result.Paragraphs.Single().Runs[0].Formatting.Bold.Should().BeFalse();
        TrackChanges.HasRevisions(result).Should().BeFalse();
    }

    [Fact]
    public void Compare_FormatOnlyRunChange_CanBeSuppressed()
    {
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("format me"));
        original.Blocks.Add(originalParagraph);

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("format me", new RunFormatting { Underline = true }));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(
            original,
            revised,
            Author,
            DateXml,
            new CompareSettings { Formatting = false });

        result.Paragraphs.Single().Runs.Single().Formatting.Underline.Should().BeTrue();
        result.Paragraphs.Single().Runs.Single().FormatRevision.Should().BeNull();
        TrackChanges.HasRevisions(result).Should().BeFalse();
    }

    [Fact]
    public void Compare_RevisedDocumentDoNotTrackFormatting_KeepsFormattingWithoutRevisionAndPreservesPolicy()
    {
        var original = DocWith("same text");
        var revised = DocWith("same text");
        revised.Paragraphs.Single().Runs.Single().Formatting = RunFormatting.Default with { Underline = true };
        revised.DoNotTrackFormatting = true;

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);
        var run = result.Paragraphs.Single().Runs.Single();

        result.DoNotTrackFormatting.Should().BeTrue();
        run.Formatting.Underline.Should().BeTrue();
        run.FormatRevision.Should().BeNull();
        TrackChanges.HasRevisions(result).Should().BeFalse();
    }

    [Fact]
    public void Compare_UniqueUnchangedParagraphMove_UsesPairedMoveRevisionId()
    {
        var original = DocWith("Alpha", "Bravo", "Charlie");
        var revised = DocWith("Bravo", "Alpha", "Charlie");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);
        var moved = result.Paragraphs
            .SelectMany(paragraph => paragraph.Runs)
            .Where(run => run.MoveRevisionId != null)
            .ToList();

        moved.Should().HaveCount(2);
        moved.Should().ContainSingle(run => run.Text == "Alpha" && run.Revision == RevisionKind.Deleted);
        moved.Should().ContainSingle(run => run.Text == "Alpha" && run.Revision == RevisionKind.Inserted);
        moved.Select(run => run.MoveRevisionId).Distinct().Should().ContainSingle().Which.Should().Be(1);
        moved.Should().OnlyContain(run => run.RevisionAuthor == Author && run.RevisionDateXml == DateXml);

        TrackChanges.AcceptAll(result);
        result.Paragraphs.Where(paragraph => paragraph.PlainText.Length > 0)
            .Select(paragraph => paragraph.PlainText).Should().Equal("Bravo", "Alpha", "Charlie");
    }

    [Fact]
    public void Compare_UniqueUnchangedParagraphMove_CanBeRejectedToOriginalOrder()
    {
        var original = DocWith("Alpha", "Bravo", "Charlie");
        var revised = DocWith("Bravo", "Alpha", "Charlie");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        TrackChanges.RejectAll(result);
        result.Paragraphs.Where(paragraph => paragraph.PlainText.Length > 0)
            .Select(paragraph => paragraph.PlainText).Should().Equal("Alpha", "Bravo", "Charlie");
    }

    [Fact]
    public void Compare_MovesSuppressed_UsesOrdinaryInsertionAndDeletion()
    {
        var original = DocWith("Alpha", "Bravo", "Charlie");
        var revised = DocWith("Bravo", "Alpha", "Charlie");

        var result = DocumentCompare.Compare(
            original,
            revised,
            Author,
            DateXml,
            new CompareSettings { Moves = false });

        result.Paragraphs.SelectMany(paragraph => paragraph.Runs)
            .Should().NotContain(run => run.MoveRevisionId != null);
        result.Paragraphs.SelectMany(paragraph => paragraph.Runs)
            .Should().Contain(run => run.Revision == RevisionKind.Deleted)
            .And.Contain(run => run.Revision == RevisionKind.Inserted);
    }

    [Fact]
    public void Compare_RevisedDocumentDoNotTrackMoves_UsesOrdinaryRevisionPairsAndPreservesPolicy()
    {
        var original = DocWith("Alpha", "Bravo", "Charlie");
        var revised = DocWith("Bravo", "Alpha", "Charlie");
        revised.DoNotTrackMoves = true;

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.DoNotTrackMoves.Should().BeTrue();
        result.Paragraphs.SelectMany(paragraph => paragraph.Runs)
            .Should().NotContain(run => run.MoveRevisionId != null);
        result.Paragraphs.SelectMany(paragraph => paragraph.Runs)
            .Should().Contain(run => run.Revision == RevisionKind.Deleted)
            .And.Contain(run => run.Revision == RevisionKind.Inserted);
    }

    [Fact]
    public void Compare_DuplicateParagraphMove_FallsBackToOrdinaryRevisionPairs()
    {
        var original = DocWith("Repeat", "Repeat", "Tail");
        var revised = DocWith("Repeat", "Tail", "Repeat");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Paragraphs.SelectMany(paragraph => paragraph.Runs)
            .Should().NotContain(run => run.MoveRevisionId != null);
    }

    [Fact]
    public void Compare_CopiesRevisedPreservedPackageSafetyShell()
    {
        var original = DocWith("baseline review text");
        var revised = DocWith("updated review text");
        AddPreservedSafetyShell(revised, "compare-retained");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Preserved.OriginalSettings.Should().NotBeNull();
        result.Preserved.OriginalSettings.Should().NotBeSameAs(revised.Preserved.OriginalSettings);
        result.Preserved.OriginalCustomProperties.Should().NotBeNull();
        result.Preserved.Parts.Should().ContainSingle(part =>
            part.PartName == "/customXml/review-safety.xml" &&
            Encoding.UTF8.GetString(part.Bytes) == "compare-retained");
        result.Preserved.Parts.Single().Bytes.Should().NotBeSameAs(revised.Preserved.Parts.Single().Bytes);
        result.Preserved.ContentTypeDefaults.Should().ContainKey("xml");
    }

    [Fact]
    public void Compare_CopiesRevisedCommentThreadForRetainedAnchors()
    {
        var original = DocWith("Annotated text");
        var revised = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Annotated text") { CommentId = 5 });
        paragraph.Runs.Add(Run.CommentReference(5));
        revised.Blocks.Add(paragraph);

        var comment = new Comment(5, "Please verify", "Alice", "A")
        {
            DateXml = "2026-07-24T12:00:00Z",
            Resolved = true,
        };
        comment.AddReply(6, "Verified", "Bob", "B").DateXml = "2026-07-24T13:00:00Z";
        revised.Comments[5] = comment;

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Paragraphs.Single().Runs.Should().Contain(run => run.CommentId == 5 && !run.IsCommentReference)
            .And.Contain(run => run.CommentId == 5 && run.IsCommentReference);
        result.Comments.Should().ContainKey(5);
        result.Comments[5].Should().NotBeSameAs(comment);
        result.Comments[5].PlainText.Should().Be("Please verify");
        result.Comments[5].Resolved.Should().BeTrue();
        result.Comments[5].Replies.Should().ContainSingle();
        result.Comments[5].Replies[0].PlainText.Should().Be("Verified");

        comment.Content[0].Runs[0].Text = "Mutated source";
        result.Comments[5].PlainText.Should().Be("Please verify");
    }

    [Fact]
    public void Compare_DeletedCommentedParagraph_CarriesOriginalCommentThread()
    {
        var original = DocWith("Keep this", "Doomed paragraph", "Tail");
        var doomed = original.Paragraphs.ElementAt(1);
        doomed.Runs[0].CommentId = 5;
        doomed.Runs.Add(Run.CommentReference(5));
        var comment = new Comment(5, "Remove this note", "Alice", "A") { Resolved = true };
        comment.AddReply(6, "Acknowledged", "Bob", "B");
        original.Comments[5] = comment;

        var result = DocumentCompare.Compare(original, DocWith("Keep this", "Tail"), Author, DateXml);
        var deletedRuns = result.Paragraphs.ElementAt(1).Runs;

        deletedRuns.Should().Contain(run => run.CommentId == 5 && !run.IsCommentReference);
        deletedRuns.Should().Contain(run => run.CommentId == 5 && run.IsCommentReference);
        result.Comments.Should().ContainKey(5);
        result.Comments[5].PlainText.Should().Be("Remove this note");
        result.Comments[5].Resolved.Should().BeTrue();
        result.Comments[5].Replies.Should().ContainSingle(reply => reply.Id == 6 && reply.PlainText == "Acknowledged");
    }

    [Fact]
    public void Compare_DeletedCommentCollision_RemapsOnlyDeletedAnchorThread()
    {
        var original = DocWith("Keep this", "Doomed paragraph", "Tail");
        var doomed = original.Paragraphs.ElementAt(1);
        doomed.Runs[0].CommentId = 5;
        doomed.Runs.Add(Run.CommentReference(5));
        original.Comments[5] = new Comment(5, "Original note", "Alice", "A");

        var revised = DocWith("Keep this", "Tail", "Current note");
        var current = revised.Paragraphs.ElementAt(2);
        current.Runs[0].CommentId = 5;
        current.Runs.Add(Run.CommentReference(5));
        revised.Comments[5] = new Comment(5, "Revised note", "Bob", "B");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);
        var deletedId = result.Paragraphs.ElementAt(1).Runs.First(run => !run.IsCommentReference).CommentId;

        deletedId.Should().NotBe(5);
        result.Comments[5].PlainText.Should().Be("Revised note");
        result.Comments[deletedId!.Value].PlainText.Should().Be("Original note");
        result.Paragraphs.Last().Runs.Should().Contain(run => run.CommentId == 5 && run.IsCommentReference);
    }

    [Fact]
    public void Compare_CommentsDisabled_RemovesDeletedSideAnchors()
    {
        var original = DocWith("Keep this", "Doomed paragraph", "Tail");
        var doomed = original.Paragraphs.ElementAt(1);
        doomed.Runs[0].CommentId = 5;
        doomed.Runs.Add(Run.CommentReference(5));
        original.Comments[5] = new Comment(5, "Remove this note", "Alice", "A");

        var result = DocumentCompare.Compare(
            original,
            DocWith("Keep this", "Tail"),
            Author,
            DateXml,
            new CompareSettings { Comments = false });

        result.Paragraphs.ElementAt(1).Runs.Should().NotContain(run => run.CommentId != null);
        result.Comments.Should().BeEmpty();
    }

    [Fact]
    public void Compare_WordDiffedParagraph_PreservesCommentAnchorOnUnchangedRun()
    {
        // Same shape as the r162 F1 finding's repro: "The [quick]{comment} fox jumps" -> "The [quick]
        // {comment} fox leaps" -- only "jumps"->"leaps" changes, so the paragraph's plain text differs and
        // DiffParagraph word-diffs it instead of carrying it through as a whole-paragraph anchor. The
        // "quick" run (which carries CommentId, not IsCommentReference) must not lose its comment anchor
        // just because it sits in a paragraph that also has an unrelated edit.
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("The "));
        originalParagraph.Runs.Add(new Run("quick") { CommentId = 5 });
        originalParagraph.Runs.Add(Run.CommentReference(5));
        originalParagraph.Runs.Add(new Run(" fox jumps"));
        original.Blocks.Add(originalParagraph);

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("The "));
        revisedParagraph.Runs.Add(new Run("quick") { CommentId = 5 });
        revisedParagraph.Runs.Add(Run.CommentReference(5));
        revisedParagraph.Runs.Add(new Run(" fox leaps"));
        revised.Blocks.Add(revisedParagraph);
        revised.Comments[5] = new Comment(5, "Nice adjective", "Alice", "A");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();
        // The comment's highlighted range must still cover "quick" as an ordinary (non-reference) run...
        paragraph.Runs.Should().Contain(run =>
            run.CommentId == 5 && !run.IsCommentReference && run.Text.Trim() == "quick" && run.Revision == RevisionKind.None);
        // ...alongside its trailing reference marker...
        paragraph.Runs.Should().Contain(run => run.CommentId == 5 && run.IsCommentReference);
        // ...and the unrelated word-level edit elsewhere in the same paragraph still tracks normally.
        paragraph.Runs.Should().Contain(run => run.Revision == RevisionKind.Deleted && run.Text.Trim() == "jumps");
        paragraph.Runs.Should().Contain(run => run.Revision == RevisionKind.Inserted && run.Text.Trim() == "leaps");
        result.Comments.Should().ContainKey(5);
    }

    [Fact]
    public void Compare_WordDiffedParagraph_CommentAnchoredOnDeletedWord_StillReconciles()
    {
        // Adjacent case to the above: the comment is anchored directly on the word that gets replaced (not
        // on an untouched neighboring word). The deleted run must still carry CommentId=5 so the existing
        // ReconcileDeletedCommentAnchors machinery (which scans for Deleted runs with CommentId, see
        // DocumentCompare.cs) picks the original comment thread up into the result, exactly as it already
        // does for whole-paragraph deletions.
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("The fox "));
        originalParagraph.Runs.Add(new Run("jumps") { CommentId = 5 });
        originalParagraph.Runs.Add(Run.CommentReference(5));
        original.Blocks.Add(originalParagraph);
        original.Comments[5] = new Comment(5, "Verb choice", "Alice", "A");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("The fox "));
        revisedParagraph.Runs.Add(new Run("leaps"));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();
        paragraph.Runs.Should().Contain(run =>
            run.Revision == RevisionKind.Deleted && run.CommentId == 5 && run.Text.Trim() == "jumps");
        result.Comments.Should().ContainKey(5);
        result.Comments[5].PlainText.Should().Be("Verb choice");
    }

    [Fact]
    public void Compare_WordDiffedDenseCommentedRuns_PreservesEveryAnchor()
    {
        const int runCount = 512;
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        for (var index = 0; index < runCount; index++)
        {
            var commentId = index + 1;
            originalParagraph.Runs.Add(new Run("token" + index + " ") { CommentId = commentId });
            revisedParagraph.Runs.Add(new Run(index == runCount - 1 ? "changed " : "token" + index + " ")
            {
                CommentId = commentId
            });
        }
        original.Blocks.Add(originalParagraph);
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Paragraphs.Single().Runs
            .Where(run => run.CommentId is not null)
            .Select(run => run.CommentId!.Value)
            .Distinct()
            .Order()
            .Should().Equal(Enumerable.Range(1, runCount));
    }

    [Fact]
    public void Compare_WordDiffCommentSourceGuard_UsesMonotonicSpanCursor()
    {
        var source = TestWorkspaceFileLocator.ReadAllText("freew", "FreeW.Core.Model", "DocumentCompare.cs");

        source.Should().Contain("var commentSpanIndex = 0;")
            .And.Contain("while (commentSpanIndex < commentSpans.Count")
            .And.NotContain("FindCoveringCommentId(");
    }

    // -----------------------------------------------------------------------
    // Style catalog for whole-paragraph deletions (r134 MED: dangling StyleId reference)
    // -----------------------------------------------------------------------

    [Fact]
    public void Compare_WholeParagraphDeletion_CarriesOriginalOnlyStyleIntoResultCatalog()
    {
        // "Quote" exists only in the original document — revised dropped the style entirely (e.g. the
        // author removed it while cleaning up the style catalog). The deleted paragraph still references
        // it, so the result's style catalog must define it or the saved document has a dangling style id.
        var original = DocWith("Doomed paragraph", "Tail");
        original.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Quote" };
        original.Paragraphs.First().StyleId = "Quote";

        var revised = DocWith("Tail"); // revised never had "Quote" in its catalog at all

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var deletedParagraph = result.Paragraphs.Single(paragraph =>
            paragraph.Runs.Any(run => run.Revision == RevisionKind.Deleted));

        deletedParagraph.StyleId.Should().Be("Quote");
        result.Styles.Should().ContainKey("Quote");
    }

    [Fact]
    public void Compare_RevisedRedefinesSameStyleId_KeepsRevisedDefinitionNotOriginals()
    {
        // Sibling no-regression: when both documents define the same style id, revised's own definition
        // must win in the result catalog — the original-style backfill must never overwrite it.
        var original = DocWith("Doomed paragraph", "Tail");
        original.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Original Quote Name" };
        original.Paragraphs.First().StyleId = "Quote";

        var revised = DocWith("Tail");
        revised.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Revised Quote Name" };

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Styles["Quote"].Name.Should().Be("Revised Quote Name");
    }

    [Fact]
    public void Compare_BackfilledOriginalStyle_DisambiguatesNameCollidingWithDifferentRevisedStyleId()
    {
        // Round 167: original and revised each independently defined a custom style called "Emphasis"
        // under DIFFERENT ids -- exactly what happens when two documents both created a same-named custom
        // style. Before the fix, the plain `original.Styles.TryAdd(id, style)` backfill added original's
        // copy verbatim under its own id, giving the result two DocumentStyle entries sharing the Name
        // "Emphasis" -- the same invalid-OOXML condition DocumentMerge's TransferStyles already guarded
        // for its own (Insert Text from File) merge.
        var original = DocWith("Doomed paragraph", "Tail");
        original.Styles["OrigStyleId"] = new DocumentStyle
        {
            Id = "OrigStyleId", Name = "Emphasis", Run = new RunFormatting { Bold = true }
        };
        original.Paragraphs.First().StyleId = "OrigStyleId";

        var revised = DocWith("Tail");
        revised.Styles["RevStyleId"] = new DocumentStyle
        {
            Id = "RevStyleId", Name = "Emphasis", Run = new RunFormatting { Italic = true }
        };

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Styles.Values.Select(style => style.Name)
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Should().OnlyContain(group => group.Count() == 1, "no two styles may share a display name");

        // Revised's own "Emphasis" is untouched.
        result.Styles["RevStyleId"].Name.Should().Be("Emphasis");
        result.Styles["RevStyleId"].Run.Italic.Should().BeTrue();

        // The backfilled original style keeps resolving under its own id -- so the deleted paragraph that
        // still references it isn't left pointing at nothing -- but under a disambiguated name.
        var deletedParagraph = result.Paragraphs.Single(paragraph =>
            paragraph.Runs.Any(run => run.Revision == RevisionKind.Deleted));
        deletedParagraph.StyleId.Should().Be("OrigStyleId");
        result.Styles.Should().ContainKey("OrigStyleId");
        result.Styles["OrigStyleId"].Name.Should().NotBe("Emphasis");
        result.Styles["OrigStyleId"].Run.Bold.Should().BeTrue();
    }

    [Fact]
    public void Compare_BackfilledOriginalStyle_NoNameCollision_KeepsOriginalNameUnchanged()
    {
        // Sibling no-regression: when original's only-in-original style's Name does NOT collide with
        // anything already in revised's catalog, the new disambiguation must not fire -- this is the
        // existing Compare_WholeParagraphDeletion_CarriesOriginalOnlyStyleIntoResultCatalog scenario and
        // its backfilled style's Name must stay exactly as authored.
        var original = DocWith("Doomed paragraph", "Tail");
        original.Styles["Quote"] = new DocumentStyle { Id = "Quote", Name = "Quote" };
        original.Paragraphs.First().StyleId = "Quote";

        var revised = DocWith("Tail");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Styles["Quote"].Name.Should().Be("Quote");
    }

    [Fact]
    public void Compare_BackfilledDenseNameCollisions_UseSequentialWordNames()
    {
        const int styleCount = 512;
        var original = DocWith("Shared paragraph");
        var revised = DocWith("Shared paragraph");
        for (var index = 0; index < styleCount; index++)
        {
            var name = "Dense style " + index;
            original.Styles["Original" + index] = new DocumentStyle
            {
                Id = "Original" + index,
                Name = name,
            };
            revised.Styles["Revised" + index] = new DocumentStyle
            {
                Id = "Revised" + index,
                Name = name,
            };
        }

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Styles.Count.Should().BeGreaterThanOrEqualTo(styleCount * 2);
        result.Styles.Values.Select(style => style.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Should().HaveCount(result.Styles.Count);
        for (var index = 0; index < styleCount; index++)
        {
            result.Styles["Revised" + index].Name.Should().Be("Dense style " + index);
            result.Styles["Original" + index].Name.Should().Be("Dense style " + index + " 2");
        }
    }

    [Fact]
    public void Compare_StyleBackfill_SourceGuardKeepsOneNameIndex()
    {
        var source = TestWorkspaceFileLocator.ReadAllText("freew", "FreeW.Core.Model", "DocumentCompare.cs");

        source.Should().Contain("var usedStyleNames = new HashSet<string>(")
            .And.Contain("StyleManager.MakeNameUnique(style.Name, usedStyleNames);")
            .And.NotContain("StyleManager.FindStyleIdByName(result, style.Name)");
    }

    // -----------------------------------------------------------------------
    // Word-level diff must not drop inline objects sharing an edited paragraph (r141 HIGH:
    // freew-compare-word-diff-drops-inline-objects)
    // -----------------------------------------------------------------------

    [Fact]
    public void WordLevelChange_PreservesInlineImageSharingTheEditedParagraph()
    {
        // The image contributes the empty string to PlainText (Run.FromImage), so the paragraph's text
        // still differs ("Hello world" vs "Hello there") and the word-level diff path is taken.
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("Hello "));
        originalParagraph.Runs.Add(Run.FromImage(new InlineImage([9, 9, 9], 100, 50)));
        originalParagraph.Runs.Add(new Run("world"));
        original.Blocks.Add(originalParagraph);

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("Hello "));
        var revisedImage = new InlineImage([1, 2, 3], 100, 50);
        revisedParagraph.Runs.Add(Run.FromImage(revisedImage));
        revisedParagraph.Runs.Add(new Run("there"));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        // The revised image must survive the diff instead of being silently dropped by the token rebuild.
        var paragraph = result.Paragraphs.Single();
        paragraph.Runs.Should().Contain(run => run.Image != null && run.Image.Bytes.SequenceEqual(revisedImage.Bytes));

        var deletedWords = paragraph.Runs.Where(r => r.Revision == RevisionKind.Deleted).Select(r => r.Text.Trim());
        var insertedWords = paragraph.Runs.Where(r => r.Revision == RevisionKind.Inserted).Select(r => r.Text.Trim());
        deletedWords.Should().Contain("world");
        insertedWords.Should().Contain("there");

        // Accepting the comparison keeps exactly the revised image and the revised text.
        TrackChanges.AcceptAll(result);
        var accepted = result.Paragraphs.Single();
        accepted.Runs.Where(r => r.Image != null).Should().ContainSingle()
            .Which.Image!.Bytes.Should().Equal(revisedImage.Bytes);
        accepted.PlainText.Should().Be("Hello there");
    }

    [Fact]
    public void WordLevelChange_PreservesFootnoteReferenceSharingTheEditedParagraph()
    {
        // A footnote reference's Text mirrors its numeric id (Run.FootnoteReference), so naively rebuilding
        // the paragraph from plain-text tokens would flatten it into an ordinary literal digit and drop the
        // FootnoteId link entirely.
        var original = DocWith("See note here");
        original.Footnotes[1] = new Footnote(1, "Original note");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("See note"));
        revisedParagraph.Runs.Add(Run.FootnoteReference(1));
        revisedParagraph.Runs.Add(new Run(" there"));
        revised.Blocks.Add(revisedParagraph);
        revised.Footnotes[1] = new Footnote(1, "Revised note");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();
        paragraph.Runs.Should().Contain(run => run.FootnoteId == 1);
        result.Footnotes[1].PlainText.Should().Be("Revised note");
    }

    // Sibling: word-level diffing across a mid-word formatting boundary (two adjacent plain-text runs, no
    // object between them) must still treat the split word as one token, exactly as before this change.
    [Fact]
    public void WordLevelChange_StillTokenizesAWordSplitAcrossTwoPlainRunsAsOneWord()
    {
        var original = DocWith("the quick brown fox");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("the quick "));
        // "brown" survives unedited but is split across two runs by a formatting boundary (e.g. bold),
        // and "fox" is edited to "foxes" so the paragraph still routes through the word-level diff path.
        revisedParagraph.Runs.Add(new Run("bro") { Formatting = new RunFormatting { Bold = true } });
        revisedParagraph.Runs.Add(new Run("wn "));
        revisedParagraph.Runs.Add(new Run("foxes"));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var paragraph = result.Paragraphs.Single();
        // "brown" round-trips as the same word (just split across a formatting boundary), so it must still
        // be recognized as unchanged text, not as a spurious delete/insert of "bro"/"wn" fragments; only the
        // actual edit ("fox" -> "foxes") should carry revision marks.
        var deletedWords = paragraph.Runs.Where(r => r.Revision == RevisionKind.Deleted).Select(r => r.Text.Trim());
        var insertedWords = paragraph.Runs.Where(r => r.Revision == RevisionKind.Inserted).Select(r => r.Text.Trim());
        deletedWords.Should().Equal("fox");
        insertedWords.Should().Equal("foxes");
        paragraph.Runs.Should().NotContain(r => r.Revision != RevisionKind.None && (r.Text.Trim() == "bro" || r.Text.Trim() == "wn"));

        TrackChanges.AcceptAll(result);
        result.Paragraphs.Single().PlainText.Should().Be("the quick brown foxes");
    }

    // -----------------------------------------------------------------------
    // Compare must copy footnotes/endnotes and the final section's header/footer into the result (r141
    // HIGH: freew-compare-drops-footnotes-headers-footers)
    // -----------------------------------------------------------------------

    [Fact]
    public void Compare_CopiesRevisedFootnotesEndnotesAndHeaderFooterIntoResult()
    {
        var original = DocWith("Base text");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("Base text "));
        revisedParagraph.Runs.Add(Run.FootnoteReference(1));
        revised.Blocks.Add(revisedParagraph);
        revised.Footnotes[1] = new Footnote(1, "See appendix.");
        revised.Endnotes[7] = new Endnote(7, "End note text");
        revised.Header = new HeaderFooter { Paragraphs = { new Paragraph("Page header") } };
        revised.Footer = new HeaderFooter { Paragraphs = { new Paragraph("Page footer") } };

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Footnotes.Should().ContainKey(1);
        result.Footnotes[1].PlainText.Should().Be("See appendix.");
        result.Endnotes.Should().ContainKey(7);
        result.Endnotes[7].PlainText.Should().Be("End note text");
        result.Header.Should().NotBeNull();
        result.Header!.Paragraphs.Single().PlainText.Should().Be("Page header");
        result.Footer.Should().NotBeNull();
        result.Footer!.Paragraphs.Single().PlainText.Should().Be("Page footer");

        // The footnote reference surviving in the compared body must resolve against a footnote that
        // actually exists in the result, not a dangling id.
        result.Paragraphs.Single().Runs.Should().Contain(run => run.FootnoteId == 1);
    }

    // Sibling: a document with no footnotes/endnotes/header/footer at all must not regress — the result
    // stays empty rather than throwing or fabricating content.
    [Fact]
    public void Compare_NoFootnotesEndnotesOrHeaderFooter_ResultStaysEmpty()
    {
        var original = DocWith("Same text");
        var revised = DocWith("Same text");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Footnotes.Should().BeEmpty();
        result.Endnotes.Should().BeEmpty();
        result.Header.Should().BeNull();
        result.Footer.Should().BeNull();
    }

    // -----------------------------------------------------------------------
    // A paragraph that exists only in the ORIGINAL document keeps its footnote/endnote reference run in
    // the diff output (whole-paragraph deletion retains the original runs verbatim), but CopyDocumentShell
    // only ever seeded the result's Footnotes/Endnotes from `revised` -- so the surviving reference pointed
    // at nothing (r142 MED: compare-combine-dangling-footnote-on-deleted-paragraph).
    // -----------------------------------------------------------------------

    [Fact]
    public void DeletedParagraph_CopiesOriginalOnlyFootnoteIntoResultInsteadOfLeavingADanglingReference()
    {
        var original = new TextDocument();
        original.Blocks.Add(new Paragraph("Keep this paragraph"));

        var deletedParagraph = new Paragraph();
        deletedParagraph.Runs.Add(new Run("See removed note"));
        deletedParagraph.Runs.Add(Run.FootnoteReference(1));
        original.Blocks.Add(deletedParagraph);
        original.Footnotes[1] = new Footnote(1, "Original explanation.");

        var revised = DocWith("Keep this paragraph");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var deletedRun = result.Paragraphs
            .SelectMany(p => p.Runs)
            .Where(run => run.Revision == RevisionKind.Deleted && run.FootnoteId != null)
            .Should().ContainSingle()
            .Which;

        // Before the fix, result.Footnotes never contained this original-only note at all: the reference
        // pointed at nothing.
        result.Footnotes.Should().ContainKey(deletedRun.FootnoteId!.Value);
        result.Footnotes[deletedRun.FootnoteId!.Value].PlainText.Should().Be("Original explanation.");
    }

    // Sibling: when original's and revised's independent footnote numbering collide on the same raw id,
    // the deleted-side reference must be remapped to a fresh id rather than silently resolving to
    // revised's unrelated footnote of the same number -- and the surviving revised-side reference (already
    // handled correctly before this fix) must keep working exactly as before.
    [Fact]
    public void DeletedParagraph_RemapsOriginalFootnoteIdThatCollidesWithARevisedFootnoteId()
    {
        var original = new TextDocument();
        original.Blocks.Add(new Paragraph("Keep this paragraph"));

        var deletedParagraph = new Paragraph();
        deletedParagraph.Runs.Add(new Run("See removed note"));
        deletedParagraph.Runs.Add(Run.FootnoteReference(1));
        original.Blocks.Add(deletedParagraph);
        original.Footnotes[1] = new Footnote(1, "Original explanation.");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("Keep this paragraph"));
        revisedParagraph.Runs.Add(Run.FootnoteReference(1));
        revised.Blocks.Add(revisedParagraph);
        revised.Footnotes[1] = new Footnote(1, "Revised explanation.");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        // The non-deleted (revised-side) reference must still resolve to revised's own footnote content,
        // unaffected by the fix.
        var survivingRun = result.Paragraphs
            .SelectMany(p => p.Runs)
            .Single(run => run.Revision != RevisionKind.Deleted && run.FootnoteId != null);
        result.Footnotes[survivingRun.FootnoteId!.Value].PlainText.Should().Be("Revised explanation.");

        // The deleted-side reference must have been remapped to a DIFFERENT id and resolve to original's
        // footnote content, never revised's.
        var deletedRun = result.Paragraphs
            .SelectMany(p => p.Runs)
            .Single(run => run.Revision == RevisionKind.Deleted && run.FootnoteId != null);
        deletedRun.FootnoteId.Should().NotBe(survivingRun.FootnoteId);
        result.Footnotes[deletedRun.FootnoteId!.Value].PlainText.Should().Be("Original explanation.");
    }

    // -----------------------------------------------------------------------
    // r153 HIGH freew-compare-combine F1: a run that already carries a revision mark from BEFORE this
    // compare ran (an unaccepted tracked change left over from a prior review pass) must keep that mark --
    // not be silently accepted (dropped) or misattributed to this compare's own author/kind.
    // -----------------------------------------------------------------------

    [Fact]
    public void WordLevelChange_PreservesPreExistingPendingDeletionInsteadOfFabricatingAnInsertion()
    {
        var original = DocWith("The quick fox jumps.");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("The quick "));
        revisedParagraph.Runs.Add(new Run("brown ")
        {
            Revision = RevisionKind.Deleted,
            RevisionAuthor = "PriorReviewer",
            RevisionDateXml = "2020-01-01T00:00:00Z"
        });
        revisedParagraph.Runs.Add(new Run("fox jumps."));
        revised.Blocks.Add(revisedParagraph);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var brownRun = result.Paragraphs.Single().Runs.Single(r => r.Text.Trim() == "brown");
        brownRun.Revision.Should().Be(RevisionKind.Deleted);
        brownRun.RevisionAuthor.Should().Be("PriorReviewer");
        brownRun.RevisionDateXml.Should().Be("2020-01-01T00:00:00Z");
    }

    [Fact]
    public void IdenticalDocumentsWithSharedPendingDeletion_KeepsTheDeletionInsteadOfSilentlyAcceptingIt()
    {
        static TextDocument BuildWithPendingDeletion()
        {
            var doc = new TextDocument();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("The quick "));
            paragraph.Runs.Add(new Run("brown ")
            {
                Revision = RevisionKind.Deleted,
                RevisionAuthor = "PriorReviewer",
                RevisionDateXml = "2020-01-01T00:00:00Z"
            });
            paragraph.Runs.Add(new Run("fox jumps."));
            doc.Blocks.Add(paragraph);
            return doc;
        }

        var result = DocumentCompare.Compare(BuildWithPendingDeletion(), BuildWithPendingDeletion(), Author, DateXml);

        var brownRun = result.Paragraphs.Single().Runs.Single(r => r.Text.Trim() == "brown");
        brownRun.Revision.Should().Be(RevisionKind.Deleted);
        brownRun.RevisionAuthor.Should().Be("PriorReviewer");
    }

    // Sibling: ordinary text with NO pre-existing revision must still be attributed to THIS compare's own
    // author/kind exactly as before -- the preservation above must not leak onto genuinely new edits.
    [Fact]
    public void WordLevelChange_OrdinaryInsertionWithNoPriorRevision_StillAttributedToCurrentCompareAuthor()
    {
        var original = DocWith("The quick fox jumps.");
        var revised = DocWith("The quick brown fox jumps.");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var brownRun = result.Paragraphs.Single().Runs.Single(r => r.Text.Trim() == "brown");
        brownRun.Revision.Should().Be(RevisionKind.Inserted);
        brownRun.RevisionAuthor.Should().Be(Author);
        brownRun.RevisionDateXml.Should().Be(DateXml);
    }

    // -----------------------------------------------------------------------
    // r153 HIGH freew-compare-combine F2: a table cell whose text changed must produce word-level revision
    // marks, not silently show revised's text with no markup at all.
    // -----------------------------------------------------------------------

    [Fact]
    public void Compare_TableCellTextChanged_ProducesWordLevelRevisionMarksInsteadOfSilentlyShowingRevisedText()
    {
        var original = new TextDocument();
        var originalTable = Table.Create(1, 1);
        originalTable.Rows[0].Cells[0] = new TableCell("Old amount: $100");
        original.Blocks.Add(originalTable);

        var revised = new TextDocument();
        var revisedTable = Table.Create(1, 1);
        revisedTable.Rows[0].Cells[0] = new TableCell("New amount: $999");
        revised.Blocks.Add(revisedTable);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var cellRuns = result.Blocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs
            .SelectMany(p => p.Runs).ToList();
        cellRuns.Should().Contain(r => r.Revision == RevisionKind.Deleted);
        cellRuns.Should().Contain(r => r.Revision == RevisionKind.Inserted);
        cellRuns.Should().Contain(r => r.Revision == RevisionKind.None); // "amount: $" is common to both
    }

    // Sibling: when the two tables' shapes don't match (here, an extra revised row), diffing cell-by-cell
    // would require guessing which row was added -- must fall back to cloning revised through unmarked
    // exactly as when there is no original counterpart at all, not fabricate a wrong alignment.
    [Fact]
    public void Compare_TableDimensionMismatch_FallsBackToUnmarkedCloneInsteadOfGuessingAlignment()
    {
        var original = new TextDocument();
        var originalTable = Table.Create(1, 1);
        originalTable.Rows[0].Cells[0] = new TableCell("Row one");
        original.Blocks.Add(originalTable);

        var revised = new TextDocument();
        var revisedTable = Table.Create(2, 1);
        revisedTable.Rows[0].Cells[0] = new TableCell("Row one");
        revisedTable.Rows[1].Cells[0] = new TableCell("Row two (new)");
        revised.Blocks.Add(revisedTable);

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var cellRuns = result.Blocks.OfType<Table>().Single().Rows.SelectMany(r => r.Cells)
            .SelectMany(c => c.Paragraphs).SelectMany(p => p.Runs).ToList();
        cellRuns.Should().OnlyContain(r => r.Revision == RevisionKind.None);
    }

    private static TextDocument NestedTableDocument(string text, int innerRows = 1)
    {
        var doc = new TextDocument();
        var outer = Table.Create(1, 1);
        var outerCell = outer.Rows[0].Cells[0];
        outerCell.Paragraphs.Clear();
        outerCell.Paragraphs.Add(new Paragraph("Before nested table"));
        outerCell.Paragraphs.Add(new Paragraph("After nested table"));
        var middle = Table.Create(1, 1);
        var middleCell = middle.Rows[0].Cells[0];
        middleCell.Paragraphs.Clear();
        middleCell.Paragraphs.Add(new Paragraph("Middle cell"));
        var inner = Table.Create(innerRows, 1);
        inner.Rows[0].Cells[0] = new TableCell(text);
        middleCell.NestedTables.Add(inner);
        middleCell.NestedTableParagraphOffsets.Add(0);
        outerCell.NestedTables.Add(middle);
        outerCell.NestedTableParagraphOffsets.Add(1);
        doc.Blocks.Add(outer);
        return doc;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Compare_NestedTableCellChanges_RespectRevisionSettingsAndPreserveBoundaries(
        bool insertions, bool deletions)
    {
        var original = NestedTableDocument("Old amount");
        var revised = NestedTableDocument("New amount");
        var result = DocumentCompare.Compare(original, revised, Author, DateXml,
            new CompareSettings { Insertions = insertions, Deletions = deletions });

        var outerCell = result.Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        outerCell.NestedTableParagraphOffsets.Should().Equal(1);
        var middleCell = outerCell.NestedTables.Single().Rows[0].Cells[0];
        middleCell.NestedTableParagraphOffsets.Should().Equal(0);
        var innerCell = middleCell.NestedTables.Single().Rows[0].Cells[0];
        var runs = innerCell.Paragraphs.Single().Runs;
        runs.Any(r => r.Revision == RevisionKind.Inserted).Should().Be(insertions);
        runs.Any(r => r.Revision == RevisionKind.Deleted).Should().Be(deletions);
        foreach (var run in runs.Where(r => r.Revision != RevisionKind.None))
        {
            run.RevisionAuthor.Should().Be(Author);
            run.RevisionDateXml.Should().Be(DateXml);
        }

        runs[0].Text = "Changed result";
        original.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables[0]
            .Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs.Single().PlainText
            .Should().Be("Old amount");
        revised.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables[0]
            .Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs.Single().PlainText
            .Should().Be("New amount");
    }

    [Fact]
    public void Compare_NestedTableShapeMismatch_ClonesWithoutGuessingAlignment()
    {
        var original = NestedTableDocument("Old amount");
        var revised = NestedTableDocument("New amount", 2);
        var result = DocumentCompare.Compare(original, revised, Author, DateXml);
        var inner = result.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables.Single()
            .Rows[0].Cells[0].NestedTables.Single();

        inner.Rows.Should().HaveCount(2);
        var runs = inner.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
            .SelectMany(paragraph => paragraph.Runs).ToList();
        runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);
        inner.Rows[0].Cells[0].Paragraphs.Single().PlainText.Should().Be("New amount");
        inner.Rows[0].Cells[0].Paragraphs.Single().Runs[0].Text = "Changed result";
        revised.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables[0]
            .Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs.Single().PlainText
            .Should().Be("New amount");
    }

    // -----------------------------------------------------------------------
    // r153 HIGH freew-compare-combine F3: an edit confined to a header/footer or footnote/endnote must
    // produce word-level revision marks, not silently show revised's content with no markup at all.
    // -----------------------------------------------------------------------

    [Fact]
    public void Compare_HeaderTextChanged_ProducesWordLevelRevisionMarksInsteadOfSilentlyShowingRevisedText()
    {
        var original = DocWith("Body text unchanged");
        original.Header = new HeaderFooter();
        original.Header.Paragraphs.Add(new Paragraph("Old Header Text"));

        var revised = DocWith("Body text unchanged");
        revised.Header = new HeaderFooter();
        revised.Header.Paragraphs.Add(new Paragraph("New Header Text — totally different"));

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var headerRuns = result.Header!.Paragraphs.SelectMany(p => p.Runs).ToList();
        headerRuns.Should().Contain(r => r.Revision == RevisionKind.Deleted);
        headerRuns.Should().Contain(r => r.Revision == RevisionKind.Inserted);
    }

    [Fact]
    public void Compare_FootnoteTextChanged_ProducesWordLevelRevisionMarksInsteadOfSilentlyShowingRevisedText()
    {
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("See note"));
        originalParagraph.Runs.Add(Run.FootnoteReference(1));
        original.Blocks.Add(originalParagraph);
        original.Footnotes[1] = new Footnote(1, "Old footnote text.");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("See note"));
        revisedParagraph.Runs.Add(Run.FootnoteReference(1));
        revised.Blocks.Add(revisedParagraph);
        revised.Footnotes[1] = new Footnote(1, "New footnote text — completely rewritten.");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        var footnoteRuns = result.Footnotes[1].Content.SelectMany(p => p.Runs).ToList();
        footnoteRuns.Should().Contain(r => r.Revision == RevisionKind.Deleted);
        footnoteRuns.Should().Contain(r => r.Revision == RevisionKind.Inserted);
    }

    // Sibling: the footnote reference here sits in a paragraph that ALSO carries an unrelated word-level
    // edit, so the paragraph is word-diffed rather than matched as a full anchor. The correlation the fix
    // above relies on (see DocumentCompare.ReconcileMatchedNoteContent) only fires for a full anchor match,
    // so footnote content here must stay exactly as CopyDocumentShell seeded it from revised, unmarked --
    // confirming the fix doesn't over-reach into a paragraph where the correspondence isn't confirmed.
    [Fact]
    public void Compare_FootnoteReferenceInAWordDiffedParagraph_DoesNotTriggerFootnoteContentDiffing()
    {
        var original = new TextDocument();
        var originalParagraph = new Paragraph();
        originalParagraph.Runs.Add(new Run("See old note"));
        originalParagraph.Runs.Add(Run.FootnoteReference(1));
        original.Blocks.Add(originalParagraph);
        original.Footnotes[1] = new Footnote(1, "Old footnote text.");

        var revised = new TextDocument();
        var revisedParagraph = new Paragraph();
        revisedParagraph.Runs.Add(new Run("See new note"));
        revisedParagraph.Runs.Add(Run.FootnoteReference(1));
        revised.Blocks.Add(revisedParagraph);
        revised.Footnotes[1] = new Footnote(1, "New footnote text.");

        var result = DocumentCompare.Compare(original, revised, Author, DateXml);

        result.Footnotes[1].PlainText.Should().Be("New footnote text.");
    }
}
