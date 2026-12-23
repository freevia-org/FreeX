using Free.Shared.Shell;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentEditorInteractionSessionTests
{
    [Fact]
    public void SectionPositionCountsBreaksBeforeCaretAndHandlesUnknownCaret()
    {
        var session = SessionWith(
            new Paragraph("First") { SectionBreak = new Section(new PageSettings(), SectionBreakKind.NextPage) },
            new Paragraph("Second"),
            new Paragraph("Third"));

        session.Interaction.SectionPosition(0).Should().Be(new DocumentSectionPosition(1, 2));
        session.Interaction.SectionPosition(1).Should().Be(new DocumentSectionPosition(2, 2));
        session.Interaction.SectionPosition(-1).Should().Be(new DocumentSectionPosition(2, 2));
    }

    [Fact]
    public void RevisionDateUsesEditingSessionClock()
    {
        var session = new DocumentEditingSession(
            revisionDateXml: () => "2026-08-06T12:34:56Z");

        session.RevisionDateXmlForEdit().Should().Be("2026-08-06T12:34:56Z");
    }

    [Fact]
    public void SelectionProjectionClipsFirstAndLastParagraphs()
    {
        var session = SessionWith(
            new Paragraph("alpha"),
            new Paragraph("bravo"),
            new Paragraph("charlie"));

        var text = session.Interaction.ProjectSelectionText(new DocumentTextRange(
            new DocumentTextPosition(0, 2),
            new DocumentTextPosition(2, 4)));

        text.Should().Be("pha\nbravo\nchar");
    }

    [Theory]
    [InlineData("", "", false, "\n")]
    [InlineData("", "", true, "\n")]
    [InlineData("", "bravo", false, "\nbravo")]
    [InlineData("", "bravo", true, "\nbravo")]
    [InlineData("alpha", "bravo", false, "\nbravo")]
    [InlineData("alpha", "bravo", true, "\nbravo")]
    public void SelectionProjectionKeepsTheParagraphMarkWhenTheFirstSelectedSliceIsEmpty(
        string first,
        string second,
        bool reversed,
        string expected)
    {
        var session = SessionWith(new Paragraph(first), new Paragraph(second));
        var start = new DocumentTextPosition(0, first.Length);
        var end = new DocumentTextPosition(1, second.Length);
        var range = reversed
            ? new DocumentTextRange(end, start)
            : new DocumentTextRange(start, end);

        var text = session.Interaction.ProjectSelectionText(range);

        text.Should().Be(expected);
        session.Interaction.PlanPasteText(text, DocumentPasteTextKind.TextOnly)
            .Lines.Should().Equal("", second);
    }

    [Fact]
    public void SelectionProjectionKeepsMultipleLeadingBlankParagraphsAcrossSkippedBlocks()
    {
        var session = SessionWith(
            new Paragraph(),
            new Table(),
            new Paragraph(),
            new Paragraph("last"));

        var text = session.Interaction.ProjectSelectionText(new DocumentTextRange(
            new DocumentTextPosition(0, 0),
            new DocumentTextPosition(3, 4)));

        text.Should().Be("\n\nlast");
        session.Interaction.PlanPasteText(text, DocumentPasteTextKind.TextOnly)
            .Lines.Should().Equal("", "", "last");
    }

    [Fact]
    public void SelectionProjectionIncludesEnclosedTablesAndNestedContent()
    {
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0] = new TableCell("left");
        table.Rows[0].Cells[1] = new TableCell("right");
        table.Rows[1].Cells[0] = new TableCell("after");
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0] = new TableCell("nested");
        table.Rows[1].Cells[0].NestedTables.Add(nested);
        table.Rows[1].Cells[0].NestedTableParagraphOffsets.Add(0);
        table.Rows[1].Cells[1] = new TableCell("bottom");
        var session = SessionWith(new Paragraph("alpha"), table, new Paragraph("omega"));

        var text = session.Interaction.ProjectSelectionText(new DocumentTextRange(
            new DocumentTextPosition(2, 2), new DocumentTextPosition(0, 2)));

        text.Should().Be("pha\nleft\tright\nnested\nafter\tbottom\nome");
        TableContentProjection.Paragraphs(table).Select(p => p.PlainText)
            .Should().Equal("left", "right", "nested", "after", "bottom");
    }

    [Fact]
    public void SelectionRangeProjectionsClampAndSkipNonTextBlocks()
    {
        var first = new Paragraph { Runs = { new Run("one"), new Run("two") } };
        var session = SessionWith(first, new Table(), new Paragraph("last"));

        session.Interaction.SelectAllBodyText().Should().Be(new DocumentTextRange(
            new DocumentTextPosition(0, 0),
            new DocumentTextPosition(2, 4)));
        session.Interaction.HasBodyTextRange(0, -4, 2).Should().BeTrue();
        session.Interaction.HasBodyTextRange(0, 7, 9).Should().BeFalse();
        session.Interaction.HasBodyTextRange(1, 0, 1).Should().BeFalse();
        session.Interaction.BodyRunStartOffset(0, 1).Should().Be(3);
        session.Interaction.BodyRunStartOffset(0, 99).Should().Be(6);
    }

    [Theory]
    [InlineData(DocumentPasteTextKind.TextOnly, "Paste Text Only")]
    [InlineData(DocumentPasteTextKind.MergeFormatting, "Merge Formatting")]
    public void PastePlanNormalizesTextAndPreservesParagraphBoundaries(
        DocumentPasteTextKind kind,
        string expectedLabel)
    {
        var session = new DocumentEditingSession();

        var plan = session.Interaction.PlanPasteText("one\r\ntwo\0", kind);

        plan.Text.Should().Be("one\ntwo");
        plan.Lines.Should().Equal("one", "two");
        plan.UndoLabel.Should().Be(expectedLabel);
    }

    [Theory]
    [InlineData(DocumentEditorInputKey.Z, FreeKeyModifiers.Control, DocumentEditorInputIntent.Undo, false, true)]
    [InlineData(DocumentEditorInputKey.B, FreeKeyModifiers.Control, DocumentEditorInputIntent.ToggleBold, false, true)]
    [InlineData(DocumentEditorInputKey.Left, FreeKeyModifiers.Shift, DocumentEditorInputIntent.MovePrevious, true, false)]
    [InlineData(DocumentEditorInputKey.Tab, FreeKeyModifiers.Shift, DocumentEditorInputIntent.NavigateTab, true, true)]
    [InlineData(DocumentEditorInputKey.Enter, FreeKeyModifiers.None, DocumentEditorInputIntent.InsertParagraphBreak, false, true)]
    public void BodyKeyPlanProjectsPortableIntent(
        DocumentEditorInputKey key,
        FreeKeyModifiers modifiers,
        DocumentEditorInputIntent intent,
        bool extendsSelection,
        bool isMutation)
    {
        var plan = DocumentEditorInteractionSession.PlanBodyKey(key, modifiers);

        plan.Intent.Should().Be(intent);
        plan.ExtendSelection.Should().Be(extendsSelection);
        plan.IsEditingMutation.Should().Be(isMutation);
    }

    [Fact]
    public void FormatPainterAppliesRunAndParagraphFormattingAsOneUndoStep()
    {
        var targetRun = RunFormatting.Default with { Italic = true };
        var targetParagraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Right };
        var first = ParagraphWith("alpha", targetRun, targetParagraph);
        var second = ParagraphWith("bravo", targetRun, targetParagraph);
        var session = SessionWith(first, second);
        var sourceRun = RunFormatting.Default with { Bold = true, FontFamily = "Cambria" };
        var sourceParagraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Center };

        session.Interaction.ToggleFormatPainter(sourceRun, sourceParagraph).Should().BeTrue();
        session.Interaction.TryApplyFormatPainter(new DocumentTextRange(
            new DocumentTextPosition(0, 2),
            new DocumentTextPosition(1, 3))).Should().BeTrue();

        first.Runs.Should().Contain(run => run.Text == "pha" && run.Formatting == sourceRun);
        second.Runs.Should().Contain(run => run.Text == "bra" && run.Formatting == sourceRun);
        first.Formatting.Should().Be(sourceParagraph);
        second.Formatting.Should().Be(sourceParagraph);
        session.Interaction.IsFormatPainterArmed.Should().BeFalse();

        session.Commands.Undo();
        first.PlainText.Should().Be("alpha");
        second.PlainText.Should().Be("bravo");
        first.Runs.Should().OnlyContain(run => run.Formatting == targetRun);
        second.Runs.Should().OnlyContain(run => run.Formatting == targetRun);
        first.Formatting.Should().Be(targetParagraph);
        second.Formatting.Should().Be(targetParagraph);
    }

    [Fact]
    public void LockedFormatPainterSurvivesApplicationAndToggleCanDisarmIt()
    {
        var paragraph = ParagraphWith(
            "alpha",
            RunFormatting.Default,
            ParagraphFormatting.Default);
        var session = SessionWith(paragraph);

        session.Interaction.ToggleFormatPainter(
            RunFormatting.Default with { Bold = true },
            ParagraphFormatting.Default,
            locked: true).Should().BeTrue();
        session.Interaction.TryApplyFormatPainter(new DocumentTextRange(
            new DocumentTextPosition(0, 0),
            new DocumentTextPosition(0, 2))).Should().BeTrue();

        session.Interaction.IsFormatPainterArmed.Should().BeTrue();
        session.Interaction.ToggleFormatPainter(null, null).Should().BeFalse();
        session.Interaction.IsFormatPainterArmed.Should().BeFalse();
    }

    [Fact]
    public void CollapsedSelectionDoesNotConsumeFormatPainter()
    {
        var session = SessionWith(new Paragraph("alpha"));
        session.Interaction.ToggleFormatPainter(RunFormatting.Default, ParagraphFormatting.Default);
        var caret = new DocumentTextPosition(0, 2);

        session.Interaction.TryApplyFormatPainter(new DocumentTextRange(caret, caret)).Should().BeFalse();

        session.Interaction.IsFormatPainterArmed.Should().BeTrue();
    }

    [Fact]
    public void HorizontalNavigation_UsesTextElementsAcrossRunBoundaries()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("A\U0001F469\u200D"));
        paragraph.Runs.Add(new Run("\U0001F4BBe\u0301Z"));
        var table = NavigationTable();
        table.Rows[0].Cells[0].Paragraphs[0] = paragraph;
        var session = SessionWith(paragraph, table);

        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(0, 1), 1)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 6));
        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(0, 8), -1)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 6));
        session.Interaction.NavigateTableHorizontal(new DocumentTableCaretPosition(1, 0, 0, 0, 6), -1)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(1, 0, 0, 0, 1));
        session.Interaction.NavigateTableHorizontal(new DocumentTableCaretPosition(1, 0, 0, 0, 6), 1)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(1, 0, 0, 0, 8));
        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(0, 1), 2)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 8));
        session.Interaction.NavigateTableHorizontal(new DocumentTableCaretPosition(1, 0, 0, 0, 8), -2)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(1, 0, 0, 0, 1));
    }

    [Theory]
    [InlineData(DocumentBodyDeleteDirection.Backward, 6, "Ae\u0301Z")]
    [InlineData(DocumentBodyDeleteDirection.Forward, 1, "Ae\u0301Z")]
    [InlineData(DocumentBodyDeleteDirection.Backward, 8, "A\U0001F469\u200D\U0001F4BBZ")]
    public void BodyDeletion_RemovesWholeTextElements(DocumentBodyDeleteDirection direction, int offset, string expected)
    {
        var paragraph = new Paragraph("A\U0001F469\u200D\U0001F4BBe\u0301Z");
        var session = SessionWith(paragraph);
        var caret = new DocumentTextPosition(0, offset);
        session.Body.TryApplyDeletion(new DocumentTextRange(caret, caret), direction, false, out _).Should().BeTrue();
        ((Paragraph)session.Document.Blocks[0]).PlainText.Should().Be(expected);
        session.Commands.Undo().Should().BeTrue();
        ((Paragraph)session.Document.Blocks[0]).PlainText.Should().Be("A\U0001F469\u200D\U0001F4BBe\u0301Z");
    }

    [Fact]
    public void BodyHorizontalNavigationSkipsNonEditableBlocksAndClampsDocumentEdges()
    {
        var session = SessionWith(
            new Paragraph("before"),
            new Table(),
            new Paragraph { Runs = { Run.FootnoteReference(1) } },
            new Paragraph("after"));

        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(0, 6), 1)
            .BodyCaret.Should().Be(new DocumentTextPosition(3, 0));
        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(3, 0), -1)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 6));
        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(0, 0), -1)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 0));
        session.Interaction.NavigateBodyHorizontal(new DocumentTextPosition(3, 5), 1)
            .BodyCaret.Should().Be(new DocumentTextPosition(3, 5));
    }

    [Fact]
    public void TableHorizontalNavigationCrossesParagraphsCellsAndBodyBlocks()
    {
        var table = NavigationTable();
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("two"));
        var session = SessionWith(new Paragraph("before"), table, new Paragraph("after"));

        session.Interaction.NavigateTableHorizontal(
                new DocumentTableCaretPosition(1, 0, 0, 0, 3), 1)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(1, 0, 0, 1, 0));
        session.Interaction.NavigateTableHorizontal(
                new DocumentTableCaretPosition(1, 0, 0, 1, 3), 1)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(1, 0, 2, 0, 0));
        session.Interaction.NavigateTableHorizontal(
                new DocumentTableCaretPosition(1, 1, 1, 0, 4), 1)
            .BodyCaret.Should().Be(new DocumentTextPosition(2, 0));
        session.Interaction.NavigateTableHorizontal(
                new DocumentTableCaretPosition(1, 0, 0, 0, 0), -1)
            .BodyCaret.Should().Be(new DocumentTextPosition(0, 6));
    }

    [Fact]
    public void TableTabNavigationSkipsVerticalMergeContinuationsAndPlansAppend()
    {
        var session = SessionWith(NavigationTable());

        session.Interaction.NavigateTableTab(
                new DocumentTableCaretPosition(0, 0, 0, 0, 0), forward: true)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(0, 0, 2, 0, 0));
        session.Interaction.NavigateTableTab(
                new DocumentTableCaretPosition(0, 0, 2, 0, 0), forward: true)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(0, 1, 1, 0, 0));
        session.Interaction.NavigateTableTab(
                new DocumentTableCaretPosition(0, 1, 1, 0, 4), forward: true)
            .AppendTableRow.Should().BeTrue();
        session.Interaction.NavigateTableTab(
                new DocumentTableCaretPosition(0, 0, 0, 0, 2), forward: false)
            .TableCaret.Should().Be(new DocumentTableCaretPosition(0, 0, 0, 0, 2));
    }

    private static DocumentEditingSession SessionWith(params Block[] blocks)
    {
        var document = new TextDocument();
        document.Blocks.AddRange(blocks);
        var session = new DocumentEditingSession();
        session.LoadDocument(document);
        return session;
    }

    private static Paragraph ParagraphWith(
        string text,
        RunFormatting run,
        ParagraphFormatting paragraph)
    {
        var result = new Paragraph { Formatting = paragraph };
        result.Runs.Add(new Run(text, run));
        return result;
    }

    private static Table NavigationTable()
    {
        var table = new Table();
        var first = new TableRow();
        first.Cells.Add(new TableCell("one") { GridSpan = 2 });
        first.Cells.Add(new TableCell("next"));
        table.Rows.Add(first);

        var second = new TableRow();
        second.Cells.Add(new TableCell("merged") { VerticalMerge = VerticalMergeState.Continue });
        second.Cells.Add(new TableCell("last"));
        table.Rows.Add(second);
        return table;
    }
}
