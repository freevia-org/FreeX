using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentReviewEditingSessionTests
{
    [Fact]
    public void AddCommentAcrossParagraphs_AnchorsExactTextAndUndoesAsOneAction()
    {
        var document = DocumentWith("first", "middle", "last");
        var session = DeterministicSession();
        session.LoadDocument(document);
        var range = new DocumentTextRange(new(2, 2), new(0, 2));
        var id = session.Review.TryAddComment(range, "review", "A", "A")!.Value;
        var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
        string Marked(Paragraph p) => string.Concat(p.Runs.Where(r => r.CommentId == id && !r.IsCommentReference).Select(r => r.Text));
        paragraphs.Select(Marked).Should().Equal("rst", "middle", "la");
        paragraphs.SelectMany(p => p.Runs).Count(r => r.IsCommentReference && r.CommentId == id).Should().Be(1);
        session.Commands.Undo().Should().BeTrue();
        document.Comments.Should().BeEmpty();
        paragraphs.Select(Marked).Should().OnlyContain(text => text.Length == 0);
        session.Commands.Redo().Should().BeTrue();
        paragraphs.Select(Marked).Should().Equal("rst", "middle", "la");
    }

    [Fact]
    public void AddCommentAcrossParagraphs_RejectsProtectedOrNonParagraphScopesWithoutMutation()
    {
        var document = DocumentWith("first", "second", "third");
        var session = DeterministicSession();
        session.LoadDocument(document);
        var range = new DocumentTextRange(new(0, 1), new(2, 2));
        document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        session.Review.TryAddComment(range, "no", "A", "A").Should().BeNull();
        document.Protection = ProtectionSettings.Unprotected;
        document.Blocks[1] = new Table();
        session.Review.TryAddComment(range, "no", "A", "A").Should().BeNull();
        var protectedParagraph = new Paragraph("second");
        protectedParagraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.Start, 0, []));
        document.Blocks[1] = protectedParagraph;
        session.Review.TryAddComment(range, "no", "A", "A").Should().BeNull();
        document.Comments.Should().BeEmpty();
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void AddComment_OwnsIdentityMetadataMutationAndUndo()
    {
        var document = DocumentWith("abcdef");
        var session = DeterministicSession();
        session.LoadDocument(document);

        var commentId = session.Review.TryAddComment(
            0,
            1,
            4,
            "Please revise",
            "Ann Reviewer",
            "AR");

        commentId.Should().NotBeNull();
        var comment = document.Comments[commentId!.Value];
        comment.PlainText.Should().Be("Please revise");
        comment.Author.Should().Be("Ann Reviewer");
        comment.Initials.Should().Be("AR");
        comment.DateXml.Should().Be("2026-08-05T10:20:30Z");
        ((Paragraph)document.Blocks[0]).Runs.Should().Contain(run =>
            run.CommentId == commentId && run.IsCommentReference);
        session.Commands.CanUndo.Should().BeTrue();

        session.Commands.Undo().Should().BeTrue();
        document.Comments.Should().BeEmpty();
        ((Paragraph)document.Blocks[0]).Runs.Should().NotContain(run => run.CommentId == commentId);

        session.Commands.Redo().Should().BeTrue();
        document.Comments.Should().ContainKey(commentId.Value);
    }

    [Fact]
    public void CommentLifecycle_ResolvesRepliesAndPreservesRendererTextPolicy()
    {
        var document = DocumentWith("body");
        document.Protection = new ProtectionSettings(ProtectionMode.CommentsOnly);
        var session = DeterministicSession();
        session.LoadDocument(document);
        var commentId = session.Review.TryAddComment(0, 0, int.MaxValue, "note", "A", "A")!.Value;

        session.Review.TryReplyToComment(
                commentId,
                "  preserved  ",
                "B",
                "B",
                CommentTextNormalization.Preserve)
            .Should().BeTrue();
        var preservedReply = document.Comments[commentId].Replies.Single();
        preservedReply.PlainText.Should().Be("  preserved  ");
        session.Review.ResolveTopLevelCommentId(preservedReply.Id).Should().Be(commentId);

        session.Commands.Undo().Should().BeTrue();
        session.Review.TryReplyToComment(
                commentId,
                "  trimmed  ",
                "B",
                "B",
                CommentTextNormalization.Trim)
            .Should().BeTrue();
        document.Comments[commentId].Replies.Single().PlainText.Should().Be("trimmed");

        session.Review.TryToggleCommentResolved(commentId).Should().BeTrue();
        document.Comments[commentId].Resolved.Should().BeTrue();
        session.Review.TryDeleteComment(commentId).Should().BeTrue();
        document.Comments.Should().BeEmpty();

        session.Commands.Undo().Should().BeTrue();
        document.Comments[commentId].Resolved.Should().BeTrue();
        session.Commands.Undo().Should().BeTrue();
        document.Comments[commentId].Resolved.Should().BeFalse();
    }

    [Fact]
    public void ProtectionPolicy_BlocksCommentsOutsideCommentsOnlyMode()
    {
        var document = DocumentWith("body");
        document.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        var session = DeterministicSession();
        session.LoadDocument(document);

        session.Review.DecisionFor(RestrictEditingOperationKind.CommentInsert).IsAllowed.Should().BeFalse();
        session.Review.TryAddComment(0, 0, int.MaxValue, "blocked", "A", "A").Should().BeNull();
        session.Commands.CanUndo.Should().BeFalse();

        document.Protection = new ProtectionSettings(ProtectionMode.CommentsOnly);
        session.Review.DecisionFor(RestrictEditingOperationKind.CommentInsert).IsAllowed.Should().BeTrue();
        session.Review.TryAddComment(0, 0, int.MaxValue, "allowed", "A", "A").Should().NotBeNull();
    }

    [Fact]
    public void CommentListAndAdjacentSelection_UseDocumentOrderAndWrap()
    {
        var document = DocumentWith("first", "second");
        var session = DeterministicSession();
        session.LoadDocument(document);
        var secondId = session.Review.TryAddComment(1, 0, int.MaxValue, "second", "B", "B")!.Value;
        var firstId = session.Review.TryAddComment(0, 0, int.MaxValue, "first", "A", "A")!.Value;

        session.Review.BuildCommentList().Select(item => item.Id).Should().Equal(firstId, secondId);
        session.Review.SelectAdjacentComment(firstId, direction: 1)!.Id.Should().Be(secondId);
        session.Review.SelectAdjacentComment(secondId, direction: 1)!.Id.Should().Be(firstId);
        session.Review.SelectAdjacentComment(firstId, direction: -1)!.Id.Should().Be(secondId);
    }

    public static IEnumerable<object[]> InspectorCategoryCombinations()
    {
        for (var mask = 0; mask < 16; mask++)
        {
            yield return
            [
                (mask & 1) != 0,
                (mask & 2) != 0,
                (mask & 4) != 0,
                (mask & 8) != 0,
            ];
        }
    }

    [Theory]
    [MemberData(nameof(InspectorCategoryCombinations))]
    public void InspectorRemovalDecision_AppliesExactlyTheSelectedCategories(
        bool comments,
        bool revisions,
        bool properties,
        bool bookmarks)
    {
        var document = DocumentWithInspectableMetadata();
        var session = DeterministicSession();
        session.LoadDocument(document);

        var decision = session.Review.PlanInspectorRemovals(
            new InspectorRemovalChoice(comments, revisions, properties, bookmarks));
        decision.Any.Should().Be(comments || revisions || properties || bookmarks);

        decision.Apply(document);

        var result = DocumentInspector.Inspect(document);
        result.HasComments.Should().Be(!comments);
        result.HasRevisions.Should().Be(!revisions);
        result.HasProperties.Should().Be(!properties);
        result.HasBookmarks.Should().Be(!bookmarks);
    }

    [Fact]
    public void RevisionTargets_ResolveTopLevelAndTableCellOwners()
    {
        var document = new TextDocument();
        var topLevel = RevisionParagraph("top");
        var table = Table.Create(1, 1);
        var tableParagraph = table.Rows[0].Cells[0].Paragraphs[0];
        tableParagraph.Runs.Clear();
        tableParagraph.Runs.Add(new Run("cell") { Revision = RevisionKind.Inserted });
        var afterTable = RevisionParagraph("after");
        document.Blocks.Add(topLevel);
        document.Blocks.Add(table);
        document.Blocks.Add(afterTable);
        var session = DeterministicSession();
        session.LoadDocument(document);

        var revisions = session.Review.ListRevisions();
        session.Review.ResolveRevisionTarget(revisions[0])!.TopLevelBlockIndex.Should().Be(0);
        session.Review.ResolveRevisionTarget(revisions[1])!.TopLevelBlockIndex.Should().Be(1);
        session.Review.ResolveRevisionTarget(revisions[2])!.TopLevelBlockIndex.Should().Be(2);

        var tableTarget = session.Review.ResolveRevisionTargetAtOrAfterTopLevelBlock(1);
        tableTarget.Should().NotBeNull();
        tableTarget!.RevisionIndex.Should().Be(1);
        tableTarget.TopLevelBlockIndex.Should().Be(1);

        session.Review.ResolveRevisionTargetAtOrAfterTopLevelBlock(3)!.RevisionIndex.Should().Be(0,
            "navigation wraps to the first revision after the final top-level block");
    }

    [Fact]
    public void RevisionTarget_RejectsStaleIdentityInsteadOfResolvingTheReplacementAtItsIndex()
    {
        var document = DocumentWith("first", "second");
        var first = (Paragraph)document.Blocks[0];
        first.Runs[0].Revision = RevisionKind.Inserted;
        var second = (Paragraph)document.Blocks[1];
        second.Runs[0].Revision = RevisionKind.Inserted;
        var session = DeterministicSession();
        session.LoadDocument(document);
        var target = session.Review.ResolveRevisionTarget(session.Review.ListRevisions()[0])!;

        RevisionList.Accept(document, target.Entry).Should().BeTrue();

        session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept).Should().BeFalse();
        session.Commands.CanUndo.Should().BeFalse();
        second.Runs[0].Revision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void MarkRevisionRange_IsPortableAndUndoable()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("abcdef")
        {
            Formatting = RunFormatting.Default with { Bold = true },
        });
        var document = new TextDocument();
        document.Blocks.Add(paragraph);
        var session = DeterministicSession();
        session.LoadDocument(document);

        session.Review.TryMarkRevisionRange(
                0,
                2,
                4,
                RevisionKind.Inserted,
                "Ann Reviewer",
                "2026-08-05T10:20:30Z")
            .Should().BeTrue();

        paragraph.Runs.Select(run => run.Text).Should().Equal("ab", "cd", "ef");
        paragraph.Runs[1].Revision.Should().Be(RevisionKind.Inserted);
        paragraph.Runs[1].RevisionAuthor.Should().Be("Ann Reviewer");
        paragraph.Runs.Should().OnlyContain(run => run.Formatting.Bold);

        session.Commands.Undo().Should().BeTrue();
        paragraph.Runs.Should().ContainSingle().Which.Text.Should().Be("abcdef");
        paragraph.Runs.Single().Revision.Should().Be(RevisionKind.None);

        session.Commands.Redo().Should().BeTrue();
        paragraph.Runs[1].Revision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void MarkRevisionRange_CanApplyAuthorityStateWithoutAddingUndoHistory()
    {
        var document = DocumentWith("Hello world");
        var session = DeterministicSession();
        session.LoadDocument(document);
        var changed = 0;
        session.Changed += () => changed++;

        session.Review.TryMarkRevisionRange(
                0,
                6,
                11,
                RevisionKind.Inserted,
                "Ann Reviewer",
                "2026-08-05T10:20:30Z",
                recordUndo: false)
            .Should().BeTrue();

        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Runs.Should().ContainSingle(run =>
            run.Text == "world"
            && run.Revision == RevisionKind.Inserted
            && run.RevisionAuthor == "Ann Reviewer");
        changed.Should().Be(1);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void MarkRevisionRange_CoversCrossParagraphTextAndBoundariesExactly()
    {
        var document = DocumentWith("First", "Second");
        var session = DeterministicSession();
        session.LoadDocument(document);

        session.Review.TryMarkRevisionRange(
                new DocumentTextRange(
                    new DocumentTextPosition(0, 2),
                    new DocumentTextPosition(1, 3)),
                RevisionKind.Inserted,
                "Ann Reviewer",
                "2026-08-05T10:20:30Z",
                recordUndo: false)
            .Should().BeTrue();

        var first = (Paragraph)document.Blocks[0];
        var second = (Paragraph)document.Blocks[1];
        first.Runs.Should().Contain(run => run.Text == "Fi" && run.Revision == RevisionKind.None);
        first.Runs.Should().Contain(run => run.Text == "rst" && run.Revision == RevisionKind.Inserted);
        first.MarkRevision.Should().Be(RevisionKind.Inserted);
        second.Runs.Should().Contain(run => run.Text == "Sec" && run.Revision == RevisionKind.Inserted);
        second.Runs.Should().Contain(run => run.Text == "ond" && run.Revision == RevisionKind.None);
        second.MarkRevision.Should().Be(RevisionKind.None);
        session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void SingleAndAllRevisionResolution_UsePortableUndoHistory()
    {
        var document = new TextDocument();
        var body = new Paragraph();
        body.Runs.Add(new Run("kept "));
        body.Runs.Add(new Run("inserted") { Revision = RevisionKind.Inserted });
        document.Blocks.Add(body);
        var table = Table.Create(1, 1);
        var cellParagraph = table.Rows[0].Cells[0].Paragraphs[0];
        cellParagraph.Runs.Clear();
        cellParagraph.Runs.Add(new Run("deleted") { Revision = RevisionKind.Deleted });
        document.Blocks.Add(table);
        var session = DeterministicSession();
        session.LoadDocument(document);

        var single = session.Review.ResolveRevisionTarget(session.Review.ListRevisions()[0])!;
        session.Review.TryResolveRevision(single, RevisionResolutionAction.Accept).Should().BeTrue();
        body.PlainText.Should().Be("kept inserted");
        body.Runs.Should().OnlyContain(run => run.Revision == RevisionKind.None);

        session.Commands.Undo().Should().BeTrue();
        body.Runs.Should().Contain(run => run.Revision == RevisionKind.Inserted);

        session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject).Should().BeTrue();
        body.PlainText.Should().Be("kept ");
        cellParagraph.PlainText.Should().Be("deleted");
        TrackChanges.HasRevisions(document).Should().BeFalse();

        session.Commands.Undo().Should().BeTrue();
        body.Runs.Should().Contain(run => run.Revision == RevisionKind.Inserted);
        cellParagraph.Runs.Should().Contain(run => run.Revision == RevisionKind.Deleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RevisionResolution_RestoresNestedShapeStoryThroughReviewWorkflow(bool bulk)
    {
        var document = new TextDocument();
        var shape = new Shape(ShapeKind.TextBox, 100, 50);
        var first = new Paragraph("first") { MarkRevision = RevisionKind.Deleted };
        var second = new Paragraph();
        var inserted = new Run("inserted") { Revision = RevisionKind.Inserted };
        second.Runs.Add(inserted);
        shape.TextParagraphs.Add(first);
        shape.TextParagraphs.Add(second);
        var host = new Paragraph();
        host.Runs.Add(Run.FromShape(shape));
        var note = new Footnote(1);
        note.Content.Add(host);
        document.Footnotes[1] = note;
        var session = DeterministicSession();
        session.LoadDocument(document);

        if (bulk)
            session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeTrue();
        else
        {
            var entry = session.Review.ListRevisions().Single(e => ReferenceEquals(e.Run, inserted));
            var target = session.Review.ResolveRevisionTarget(entry)!;
            session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept).Should().BeTrue();
            session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept).Should().BeFalse();
        }

        session.Commands.Undo().Should().BeTrue();
        shape.TextParagraphs.Should().Equal(first, second);
        first.MarkRevision.Should().Be(RevisionKind.Deleted);
        second.Runs.Should().Contain(inserted);
        inserted.Revision.Should().Be(RevisionKind.Inserted);
        session.Commands.Redo().Should().BeTrue();
        inserted.Revision.Should().Be(RevisionKind.None);
    }

    [Theory]
    [InlineData(RevisionResolutionAction.Accept)]
    [InlineData(RevisionResolutionAction.Reject)]
    public void RevisionResolution_MoveBetweenHeaderAndEndnote_RestoresBothHalves(RevisionResolutionAction action)
    {
        var document = new TextDocument { Header = new HeaderFooter() };
        var source = new Paragraph();
        var destination = new Paragraph();
        var from = new Run("move") { Revision = RevisionKind.Deleted, MoveRevisionId = 7 };
        var to = new Run("move") { Revision = RevisionKind.Inserted, MoveRevisionId = 7 };
        source.Runs.Add(from);
        destination.Runs.Add(to);
        document.Header.Paragraphs.Add(source);
        var note = new Endnote(1);
        note.Content.Add(destination);
        document.Endnotes[1] = note;
        var session = DeterministicSession();
        session.LoadDocument(document);
        var entry = session.Review.ListRevisions().Single(e => ReferenceEquals(e.Run, from));
        var target = session.Review.ResolveRevisionTarget(entry)!;

        session.Review.TryResolveRevision(target, action).Should().BeTrue();
        TrackChanges.HasRevisions(document).Should().BeFalse();
        session.Commands.Undo().Should().BeTrue();
        source.Runs.Should().Contain(from);
        destination.Runs.Should().Contain(to);
        from.Revision.Should().Be(RevisionKind.Deleted);
        to.Revision.Should().Be(RevisionKind.Inserted);
        session.Commands.Redo().Should().BeTrue();
        TrackChanges.HasRevisions(document).Should().BeFalse();
        session.Review.TryResolveRevision(target, action).Should().BeFalse();
    }

    [Fact]
    public void AcceptAll_UndoRestoresParagraphMergedAwayByTrackedParagraphMark_ByteIdenticalToBeforeAccept()
    {
        // Regression for: Accept All merging a tracked-deleted paragraph mark into the next paragraph
        // (TrackChanges.cs: nextParagraph.Runs.InsertRange + blocks.RemoveAt) permanently lost the merged
        // paragraph on Undo — the base command only restored field values on paragraphs still present in
        // document.Blocks, never re-inserted the one that vanished.
        var document = new TextDocument();
        var first = new Paragraph();
        first.Runs.Add(new Run("Draft note"));
        first.MarkRevision = RevisionKind.Deleted;
        first.MarkRevisionAuthor = "Alice";
        first.MarkRevisionDateXml = "2026-08-05T09:00:00Z";
        var second = new Paragraph();
        second.Runs.Add(new Run("Final text"));
        document.Blocks.Add(first);
        document.Blocks.Add(second);

        var session = DeterministicSession();
        session.LoadDocument(document);
        var before = Dump(document);

        session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeTrue();

        // The merge really happened — this is what Accept All is supposed to do.
        document.Blocks.OfType<Paragraph>().Should().ContainSingle();
        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("Draft noteFinal text");

        session.Commands.Undo().Should().BeTrue();

        Dump(document).Should().Be(before, "undoing Accept All must restore the document exactly");
        document.Blocks.Should().HaveCount(2);
        document.Blocks[0].Should().BeSameAs(first);
        document.Blocks[1].Should().BeSameAs(second);
        first.PlainText.Should().Be("Draft note");
        first.MarkRevision.Should().Be(RevisionKind.Deleted);
        first.MarkRevisionAuthor.Should().Be("Alice");
        second.PlainText.Should().Be("Final text");
        second.MarkRevision.Should().Be(RevisionKind.None);
    }

    [Fact]
    public void AcceptAll_UndoRestoresTableRowDroppedByTrackedRowRevision_ByteIdenticalToBeforeAccept()
    {
        // Sibling of the paragraph-merge fix: a table row dropped by Accept All (RowRevision resolves to
        // "removed") is a second, distinct way the base command's original snapshot lost structure on
        // Undo — the row was never captured at all (only cell paragraphs' own field values were).
        var document = new TextDocument();
        var table = Table.Create(2, 1);
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("Row0");
        table.Rows[1].Cells[0].Paragraphs[0] = new Paragraph("Row1");
        table.Rows[1].RowRevision = RevisionKind.Deleted;
        table.Rows[1].RowRevisionAuthor = "Bob";
        document.Blocks.Add(table);

        var session = DeterministicSession();
        session.LoadDocument(document);
        var before = Dump(document);

        session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeTrue();
        table.Rows.Should().ContainSingle();

        session.Commands.Undo().Should().BeTrue();

        Dump(document).Should().Be(before, "undoing Accept All must restore the dropped row exactly");
        table.Rows.Should().HaveCount(2);
        table.Rows[1].RowRevision.Should().Be(RevisionKind.Deleted);
        table.Rows[1].RowRevisionAuthor.Should().Be("Bob");
        table.Rows[1].Cells[0].Paragraphs[0].PlainText.Should().Be("Row1");
    }

    // Canonical textual dump of everything TrackChanges.AcceptAll/RejectAll can touch: paragraph text,
    // paragraph-mark revision, run revisions, table row membership/revision, headers/footers, footnotes
    // and endnotes. Used to assert a document is restored exactly (not merely "looks the same" on the
    // few fields the caller happened to check).
    private static string Dump(TextDocument document)
    {
        var sb = new System.Text.StringBuilder();
        DumpBlocks(sb, document.Blocks, 0);
        foreach (var section in document.Sections)
        {
            var hf = section.HeadersFooters;
            DumpHeaderFooter(sb, "Header", hf.Header);
            DumpHeaderFooter(sb, "Footer", hf.Footer);
            DumpHeaderFooter(sb, "EvenHeader", hf.EvenHeader);
            DumpHeaderFooter(sb, "EvenFooter", hf.EvenFooter);
            DumpHeaderFooter(sb, "FirstHeader", hf.FirstHeader);
            DumpHeaderFooter(sb, "FirstFooter", hf.FirstFooter);
        }
        foreach (var footnote in document.Footnotes.OrderBy(kv => kv.Key))
        {
            sb.Append("FOOTNOTE ").Append(footnote.Key).Append(':').AppendLine();
            DumpParagraphs(sb, footnote.Value.Content, 1);
        }
        foreach (var endnote in document.Endnotes.OrderBy(kv => kv.Key))
        {
            sb.Append("ENDNOTE ").Append(endnote.Key).Append(':').AppendLine();
            DumpParagraphs(sb, endnote.Value.Content, 1);
        }
        return sb.ToString();
    }

    private static void DumpHeaderFooter(System.Text.StringBuilder sb, string label, HeaderFooter? headerFooter)
    {
        if (headerFooter is null)
            return;
        sb.Append(label).Append(':').AppendLine();
        DumpParagraphs(sb, headerFooter.Paragraphs, 1);
    }

    private static void DumpBlocks(System.Text.StringBuilder sb, IEnumerable<Block> blocks, int depth)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph)
                DumpParagraph(sb, paragraph, depth);
            else if (block is Table table)
                DumpTable(sb, table, depth);
        }
    }

    private static void DumpParagraphs(System.Text.StringBuilder sb, IEnumerable<Paragraph> paragraphs, int depth)
    {
        foreach (var paragraph in paragraphs)
            DumpParagraph(sb, paragraph, depth);
    }

    private static void DumpParagraph(System.Text.StringBuilder sb, Paragraph paragraph, int depth)
    {
        sb.Append(' ', depth * 2).Append("P[mark=").Append(paragraph.MarkRevision)
            .Append(",author=").Append(paragraph.MarkRevisionAuthor ?? "<null>").Append("]: ");
        foreach (var run in paragraph.Runs)
            sb.Append('<').Append(run.Revision).Append('>').Append(run.Text);
        sb.AppendLine();
    }

    private static void DumpTable(System.Text.StringBuilder sb, Table table, int depth)
    {
        sb.Append(' ', depth * 2).Append("TABLE").AppendLine();
        foreach (var row in table.Rows)
        {
            sb.Append(' ', depth * 2 + 1).Append("ROW[rev=").Append(row.RowRevision)
                .Append(",author=").Append(row.RowRevisionAuthor ?? "<null>").Append(']').AppendLine();
            foreach (var cell in row.Cells)
            {
                DumpParagraphs(sb, cell.Paragraphs, depth + 2);
                foreach (var nested in cell.NestedTables)
                    DumpTable(sb, nested, depth + 2);
            }
        }
    }

    private static DocumentEditingSession DeterministicSession() =>
        new(revisionAuthor: null, revisionDateXml: () => "2026-08-05T10:20:30Z");

    private static TextDocument DocumentWith(params string[] paragraphs)
    {
        var document = new TextDocument();
        foreach (var text in paragraphs)
            document.Blocks.Add(new Paragraph(text));
        return document;
    }

    private static Paragraph RevisionParagraph(string text)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(text) { Revision = RevisionKind.Inserted });
        return paragraph;
    }

    private static TextDocument DocumentWithInspectableMetadata()
    {
        var document = new TextDocument();
        var paragraph = new Paragraph { BookmarkName = "target" };
        paragraph.Runs.Add(new Run("commented") { CommentId = 1 });
        paragraph.Runs.Add(Run.CommentReference(1));
        paragraph.Runs.Add(new Run(" revised") { Revision = RevisionKind.Inserted });
        document.Blocks.Add(paragraph);
        document.Comments[1] = new Comment(1, "note", "Reviewer", "R");
        document.Properties.Title = "Inspectable";
        return document;
    }
}

public sealed class DocumentReviewEditingSessionSourceOwnershipTests
{
    [Fact]
    public void BothRenderersDelegateCommentDecisionsMutationsAndOrdering()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "Editing", "DocumentView.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs");

        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryAddComment(" : "_editingSession.Review.TryAddComment(");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryReplyToComment(" : "_editingSession.Review.TryReplyToComment(");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryToggleCommentResolved(" : "_editingSession.Review.TryToggleCommentResolved(");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryDeleteComment(" : "_editingSession.Review.TryDeleteComment(");
            source.Should().Contain("_editingSession.Review.SelectAdjacentComment(");
            source.Should().Contain("_editingSession.Review.ResolveTopLevelCommentId(");
            source.Should().Contain("_editingSession.Review.RestrictEditingPolicy");
            source.Should().NotContain("new AddCommentCommand(");
            source.Should().NotContain("new AddCommentReplyCommand(");
            source.Should().NotContain("new SetCommentResolvedCommand(");
            source.Should().NotContain("new DeleteCommentCommand(");
            source.Should().NotContain("DeleteCommentCommand.ResolveTopLevel(");
        }

        wpf.Should().Contain("CommentTextNormalization.Trim");
        avalonia.Should().Contain("CommentTextNormalization.Preserve");
        avalonia.Should().Contain("MutationSession.Review.TrySetCommentResolved(");
        avalonia.Should().Contain("_editingSession.Review.BuildCommentList(");
    }

    [Fact]
    public void PortableReviewCoordinatorHasNoRendererDependencies()
    {
        foreach (var file in new[] { "DocumentReviewEditingSession.cs", "RevisionCommands.cs" })
        {
            var source = ReadSource("freew", "FreeW.App.Presentation", "Editing", file);
            source.Should().NotContain("using Avalonia");
            source.Should().NotContain("using System.Windows");
            source.Should().NotContain("TextPointer");
            source.Should().NotContain("DocPosition");
            source.Should().NotContain("InvalidateVisual");
            source.Should().NotContain("Render()");
        }
    }

    [Fact]
    public void BothRenderersDelegateInspectorDispatchAndRevisionTargetResolution()
    {
        var wpf = ReadSource("freew", "FreeW.App.Host", "Editing", "DocumentView.cs");
        var avalonia = ReadSource("freew", "FreeW.App.Avalonia", "Editing", "DocumentView.cs");
        var revisionCommands = ReadSource(
            "freew", "FreeW.App.Presentation", "Editing", "RevisionCommands.cs");

        foreach (var source in new[] { wpf, avalonia })
        {
            source.Should().Contain("_editingSession.Review.PlanInspectorRemovals(choice).Apply(");
            source.Should().Contain("_editingSession.Review.ResolveRevisionTarget(entry)");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryMarkRevisionRange(" : "_editingSession.Review.TryMarkRevisionRange(");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryResolveRevision(" : "_editingSession.Review.TryResolveRevision(");
            source.Should().Contain(source == avalonia ? "MutationSession.Review.TryResolveAllRevisions(" : "_editingSession.Review.TryResolveAllRevisions(");
            source.Should().NotContain("DocumentInspector.RemoveComments(");
            source.Should().NotContain("DocumentInspector.RemoveRevisions(");
            source.Should().NotContain("DocumentInspector.RemoveProperties(");
            source.Should().NotContain("DocumentInspector.RemoveBookmarks(");
            source.Should().NotContain("new MarkRevisionRangeCommand(");
            source.Should().NotContain("new AcceptAllRevisionsCommand(");
            source.Should().NotContain("new RejectAllRevisionsCommand(");
            source.Should().NotContain("new ResolveOneRevisionCommand(");
            source.Should().NotContain("TrackChanges.AcceptAll(");
            source.Should().NotContain("TrackChanges.RejectAll(");
        }

        avalonia.Should().Contain("ResolveRevisionTargetAtOrAfterTopLevelBlock(_caret.Block)");
        revisionCommands.Should().Contain("RevisionTargetDecision target");
        revisionCommands.Should().Contain("target.TryApply(document, action)");
        revisionCommands.Should().NotContain("RevisionList.Enumerate(document)");

        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        File.Exists(Path.Combine(
                root,
                "freew", "FreeW.App.Avalonia", "Editing", "RevisionCommands.cs"))
            .Should().BeFalse("revision command policy belongs in Presentation");

        wpf.Should().NotContain("private int TopLevelBlockIndexOf(");
        wpf.Should().NotContain("private static void MarkRevisionRange(");
        wpf.Should().NotContain("private void InsertTocAt(");
        wpf.Should().NotContain("private static double EstimateWordArtWidth(");
        wpf.Should().NotContain("private static double EstimateWordArtHeight(");
        wpf.Should().NotContain("private static BitmapSource DecodePng(");
    }

    private static string ReadSource(params string[] parts)
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeW.slnx");
        return File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
    }
}
