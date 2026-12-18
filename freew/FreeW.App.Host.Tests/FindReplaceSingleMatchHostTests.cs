using Free.Shared.AppServices;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

/// <summary>
/// WPF reference behaviour for interactive Find Next and single Replace: Replace with formatting formats
/// the written text in a table cell and a header/footer exactly as Replace All does, and Find Next finds
/// and selects a match that runs across paragraph marks. The Avalonia host is held to the same cases in
/// FreeW.App.Avalonia.Tests.FindReplaceSingleMatchTests.
/// </summary>
public sealed class FindReplaceSingleMatchHostTests
{
    private static readonly FindFormat BoldRed = new() { Bold = true, ColorHex = "FF0000" };

    private static Table TableOf(params string[] cellParagraphs)
    {
        var cell = new TableCell();
        foreach (var text in cellParagraphs)
            cell.Paragraphs.Add(new Paragraph(text));
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        return table;
    }

    private static DocumentView Load(Action<TextDocument> configure, params Block[] blocks)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        foreach (var block in blocks)
            document.Blocks.Add(block);
        configure(document);

        var view = new DocumentView();
        view.LoadModel(document);
        return view;
    }

    private static void WithDialog(DocumentView view, string find, string replace, Action<FindReplaceDialog> act)
    {
        var dialog = new FindReplaceDialog(null!, view, FindReplaceOpenMode.Replace);
        try
        {
            dialog.Show();
            dialog.SetFindTextForTest(find);
            dialog.SetReplaceTextForTest(replace);
            act(dialog);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static void AssertFormatted(Paragraph paragraph, string text)
    {
        var run = paragraph.Runs.Single(candidate => candidate.Text == text);
        run.Formatting.Bold.Should().BeTrue("the Replace with formatting applies to the written text");
        FindFormat.SameColor(run.Formatting.ColorHex, "#FF0000").Should().BeTrue();
        paragraph.Runs.Where(candidate => candidate.Text != text)
            .Should().OnlyContain(candidate => !candidate.Formatting.Bold, "text around the match stays as it was");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_FormatsTheWrittenTextInATableCell()
    {
        var view = Load(_ => { }, new Paragraph("intro"), TableOf("see cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraph = view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs[0];
        paragraph.PlainText.Should().Be("see tiger here");
        AssertFormatted(paragraph, "tiger");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_InACellParagraphWithTabs_FormatsTheWrittenText()
    {
        // The tab is one character in the model and a tab-stop element on the surface; the rendered
        // selection must still land on the same model offsets.
        var view = Load(_ => { }, new Paragraph("intro"), TableOf("a\tb\tsee cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraph = view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs[0];
        paragraph.PlainText.Should().Be("a\tb\tsee tiger here");
        AssertFormatted(paragraph, "tiger");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_AfterATabInASecondCellParagraph_FormatsTheWrittenText()
    {
        var view = Load(_ => { }, TableOf("first", "x\ty cat z"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var cell = view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        cell.Paragraphs[0].PlainText.Should().Be("first");
        cell.Paragraphs[1].PlainText.Should().Be("x\ty tiger z");
        AssertFormatted(cell.Paragraphs[1], "tiger");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_InAListParagraphOfACell_FormatsTheWrittenText()
    {
        var item = new Paragraph("item cat") { Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Bullet } };
        var table = TableOf("lead");
        table.Rows[0].Cells[0].Paragraphs.Add(item);
        table.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("tail"));
        var view = Load(_ => { }, table);

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var cell = view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("lead", "item tiger", "tail");
        AssertFormatted(cell.Paragraphs[1], "tiger");
    }

    [StaTheory]
    [InlineData(ListKind.None, "item cat here")]
    [InlineData(ListKind.Bullet, "item cat here")]
    [InlineData(ListKind.Number, "item cat here")]
    [InlineData(ListKind.MultiLevel, "item cat here")]
    [InlineData(ListKind.Bullet, "a\tb\titem cat here")]
    [InlineData(ListKind.Number, "a\tb\titem cat here")]
    public void FindNext_InABodyListParagraph_SelectsTheMatchAtItsModelOffsets_AndReplaceFormatsIt(ListKind kind, string text)
    {
        var item = new Paragraph(text) { Formatting = ParagraphFormatting.Default with { ListKind = kind } };
        var view = Load(_ => { }, new Paragraph("intro"), item, new Paragraph("tail"));
        var expectedStart = text.IndexOf("cat", StringComparison.Ordinal);

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();

            var range = view.FindReplaceSelectionRange();
            range.Should().NotBeNull();
            range!.Value.Start.BlockIndex.Should().Be(1);
            range.Value.Start.Offset.Should().Be(expectedStart, "the list marker and tab chrome are not model characters");
            range.Value.End.Offset.Should().Be(expectedStart + 3);

            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraphs = view.Model.Blocks.OfType<Paragraph>().ToList();
        paragraphs.Select(paragraph => paragraph.PlainText)
            .Should().Equal("intro", text.Replace("cat", "tiger", StringComparison.Ordinal), "tail");
        AssertFormatted(paragraphs[1], "tiger");
    }

    private static Table OuterWithNested(string outerText, params string[] nestedParagraphs)
    {
        var outer = TableOf(outerText);
        outer.Rows[0].Cells[0].NestedTables.Add(TableOf(nestedParagraphs));
        return outer;
    }

    private static string NestedText(DocumentView view, int paragraph = 0) =>
        view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0]
            .Paragraphs[paragraph].PlainText;

    [StaFact]
    public void FindNext_ReachesTextInANestedTable_ThroughTheModel_AndSaysWhereItIs()
    {
        var view = Load(_ => { }, OuterWithNested("outer text", "nested cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            dialog.StatusForTest.Should().Contain("nested").And.Contain("cat");
        });
    }

    [StaFact]
    public void Replace_InANestedTable_MakesReplaceAllsEdit_AndStepsOnToTheNextMatch()
    {
        var view = Load(_ => { }, OuterWithNested("outer text", "cat and cat", "last cat"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
            view.CommitToModel();
            NestedText(view).Should().Be("tiger and cat", "a single Replace changes only the match it is on");

            dialog.ReplaceForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        NestedText(view).Should().Be("tiger and tiger");
        NestedText(view, 1).Should().Be("last tiger");
    }

    [StaFact]
    public void Replace_InANestedTable_FormatsTheWrittenText_AndUndoesAsOneStep()
    {
        var view = Load(_ => { }, OuterWithNested("outer text", "see cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraph = view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].Paragraphs[0];
        paragraph.PlainText.Should().Be("see tiger here");
        AssertFormatted(paragraph, "tiger");

        view.Undo();
        view.CommitToModel();
        NestedText(view).Should().Be("see cat here");
    }

    [StaFact]
    public void FindNext_WalksTheBodyThenTheNestedTable_ThenWrapsToTheBody()
    {
        var view = Load(_ => { }, new Paragraph("body cat"), OuterWithNested("outer text", "nested cat"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            view.Selection.IsEmpty.Should().BeFalse("the body match is selected on the surface");
            dialog.StatusForTest.Should().NotContain("nested");

            dialog.FindNextForTest();
            dialog.StatusForTest.Should().Contain("nested");

            dialog.FindNextForTest();
            view.Selection.IsEmpty.Should().BeFalse("the walk wrapped to the body match");
            dialog.StatusForTest.Should().NotContain("nested");
        });
    }

    [StaFact]
    public void FindNext_InANestedTable_SelectsTheMatchInTheReadOnlyHostingEditor()
    {
        var view = Load(_ => { }, new Paragraph("intro"), OuterWithNested("outer text", "nested cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            dialog.StatusForTest.Should().Contain("nested");
            view.NestedFindCueText.Should().Be("cat", "the hosted editor takes the match as its selection");
        });
    }

    [StaFact]
    public void FindNext_InANestedTable_RevealsTheExactMatch_InTheSecondParagraphAndAfterEarlierText()
    {
        var view = Load(_ => { }, OuterWithNested("outer text", "no match", "xx dog and cat yy"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            view.NestedFindCueText.Should().Be("cat");

            var host = FindNestedHost(view);
            host.Selection.Start.Paragraph!.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text)
                .Should().Contain("xx dog and cat yy", "the selection sits in the paragraph the match is in");
        });
    }

    [StaFact]
    public void FindNext_InATableNestedTwoDeep_RevealsTheMatchInTheInnermostHostingEditor()
    {
        var inner = TableOf("deep cat");
        var middle = TableOf("middle text");
        middle.Rows[0].Cells[0].NestedTables.Add(inner);
        var outer = TableOf("outer text");
        outer.Rows[0].Cells[0].NestedTables.Add(middle);
        var view = Load(_ => { }, outer);

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            dialog.StatusForTest.Should().Contain("nested");
            view.NestedFindCueText.Should().Be("cat");
        });
    }

    [StaFact]
    public void FindNext_InANestedTableOnALaterTableSegment_RevealsTheMatch()
    {
        var outer = TableOf("first row");
        for (var index = 1; index < 80; index++)
        {
            var row = new TableRow();
            var cell = new TableCell();
            cell.Paragraphs.Add(new Paragraph($"row {index}"));
            row.Cells.Add(cell);
            outer.Rows.Add(row);
        }

        outer.Rows[^1].Cells[0].NestedTables.Add(TableOf("later nested cat"));
        var view = Load(_ => { }, outer);
        var segments = view.Document.Blocks.OfType<System.Windows.Documents.Section>()
            .SelectMany(section => section.Blocks.OfType<System.Windows.Documents.Table>())
            .ToList();
        segments.Count.Should().BeGreaterThan(1, "the table must span multiple rendered segments");

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            dialog.StatusForTest.Should().Contain("nested");
            view.NestedFindCueText.Should().Be("cat", "the nested host is on the later segment");
        });
    }

    [StaFact]
    public void FindNext_InANestedTable_CueEndsWhenTheWalkMovesOnOrTheCaretMoves()
    {
        var view = Load(_ => { }, new Paragraph("body cat"), OuterWithNested("outer text", "nested cat"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            view.NestedFindCueText.Should().BeNull("a body match is selected on the surface, not in a nested table");

            dialog.FindNextForTest();
            view.NestedFindCueText.Should().Be("cat");

            // Moving the caret in the body ends the cue.
            view.Selection.Select(view.Document.ContentStart, view.Document.ContentStart);
            view.NestedFindCueText.Should().BeNull();

            dialog.FindNextForTest();
            view.NestedFindCueText.Should().BeNull("the walk went on to the body match");

            dialog.FindNextForTest();
            view.NestedFindCueText.Should().Be("cat");

            dialog.FindNextForTest();
            view.NestedFindCueText.Should().BeNull("the walk wrapped to the body match");
        });
    }

    [StaFact]
    public void Replace_InANestedTable_LeavesNoStaleCueOnTheReplacedText()
    {
        var view = Load(_ => { }, OuterWithNested("outer text", "see cat here"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.FindNextForTest();
            view.NestedFindCueText.Should().Be("cat");

            dialog.ReplaceForTest();
            view.NestedFindCueText.Should().NotBe("cat", "the cue never selects text that was just replaced");
        });
    }

    private static System.Windows.Controls.RichTextBox FindNestedHost(DocumentView view)
    {
        var table = view.Document.Blocks.OfType<System.Windows.Documents.Table>().First();
        var cell = table.RowGroups[0].Rows[0].Cells[0];
        return cell.Blocks.OfType<System.Windows.Documents.BlockUIContainer>()
            .Select(container => container.Child).OfType<System.Windows.Controls.RichTextBox>().First();
    }

    [StaFact]
    public void FindNext_DoesNotSeeTextInANestedTable_BecauseTheSurfaceHostsItReadOnly()
    {
        // A nested table is rendered inside a read-only hosted editor (the outer editor never places a
        // caret there), so the surface projection cannot see its text: Find Next / single Replace reach
        // it through the model instead (see the tests above), as Replace All does.
        var outer = TableOf("outer text");
        outer.Rows[0].Cells[0].NestedTables.Add(TableOf("nested cat"));
        var view = Load(_ => { }, outer);

        view.BuildFindReplaceProjection(includeFormatting: false).Text.Should().NotContain("nested");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_FormatsTheWrittenTextInTheHeader()
    {
        var view = Load(document => document.Header = new HeaderFooter("see cat here"), new Paragraph("nothing relevant"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        var header = view.Model.Header!.Paragraphs[0];
        header.PlainText.Should().Be("see tiger here");
        AssertFormatted(header, "tiger");
    }

    [StaFact]
    public void Replace_WithReplaceFormatting_FormatsTheWrittenTextInTheFooter()
    {
        var view = Load(document => document.Footer = new HeaderFooter("see cat here"), new Paragraph("nothing relevant"));

        WithDialog(view, "cat", "tiger", dialog =>
        {
            dialog.SetFormatForTest(FindReplaceDialogFieldKind.Replace, BoldRed);
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        var footer = view.Model.Footer!.Paragraphs[0];
        footer.PlainText.Should().Be("see tiger here");
        AssertFormatted(footer, "tiger");
    }

    [StaFact]
    public void FindNext_MatchesAcrossAParagraphMark_AndReplaceJoinsTheParagraphs()
    {
        var view = Load(_ => { }, new Paragraph("alpha"), new Paragraph("beta"), new Paragraph("gamma"));

        WithDialog(view, "a^pb", "-", dialog =>
        {
            dialog.FindNextForTest();
            view.Selection.IsEmpty.Should().BeFalse("the match across the paragraph mark is selected");
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        view.Model.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText)
            .Should().Equal("alph-eta", "gamma");
    }

    private static Paragraph CommentedParagraph(int id, string before, string after)
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(before));
        paragraph.Runs.Add(Run.CommentReference(id));
        paragraph.Runs.Add(new Run(after));
        return paragraph;
    }

    private static void AddComments(TextDocument document, params int[] ids)
    {
        foreach (var id in ids)
            document.Comments[id] = new Comment(id, "Please revise", "Ann Reviewer", "AR");
    }

    [StaFact]
    public void Replace_ConsumesACommentMark_LikeReplaceAll_AndMovesOnToTheNext()
    {
        var view = Load(
            document => AddComments(document, 1, 2),
            CommentedParagraph(1, "one ", " two"),
            CommentedParagraph(2, "three ", " four"));

        WithDialog(view, "^a", "|", dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
            view.CommitToModel();
            var afterFirst = view.Model.Blocks.OfType<Paragraph>().ToList();
            afterFirst[0].PlainText.Should().Be("one | two", "a single Replace consumes the comment mark it is on");
            afterFirst[0].Runs.Should().NotContain(run => run.IsCommentReference);
            afterFirst[1].Runs.Should().ContainSingle(run => run.IsCommentReference, "only the match was replaced");

            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraphs = view.Model.Blocks.OfType<Paragraph>().ToList();
        paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("one | two", "three | four");
        paragraphs.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run => run.IsCommentReference);
    }

    private static Paragraph AdjacentCommentsParagraph()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("one "));
        paragraph.Runs.Add(Run.CommentReference(1));
        paragraph.Runs.Add(Run.CommentReference(2));
        paragraph.Runs.Add(new Run(" two"));
        return paragraph;
    }

    private static string[] Labels(Paragraph paragraph) =>
        paragraph.Runs.Select(run => run.IsCommentReference ? "c" + run.CommentId : run.Text).ToArray();

    [StaFact]
    public void Replace_OnTheSecondOfTwoAdjacentCommentMarks_ConsumesThatMarkNotTheFirst()
    {
        var view = Load(document => AddComments(document, 1, 2), AdjacentCommentsParagraph());

        WithDialog(view, "^a", string.Empty, dialog =>
        {
            dialog.FindNextForTest();
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        Labels(view.Model.Blocks.OfType<Paragraph>().Single()).Should().Equal("one ", "c1", " two");
    }

    [StaFact]
    public void Replace_OnTheFirstOfTwoAdjacentCommentMarks_ConsumesThatMarkAndMovesToTheSecond()
    {
        var view = Load(document => AddComments(document, 1, 2), AdjacentCommentsParagraph());

        WithDialog(view, "^a", string.Empty, dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
            view.CommitToModel();
            Labels(view.Model.Blocks.OfType<Paragraph>().Single()).Should().Equal("one ", "c2", " two");

            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        Labels(view.Model.Blocks.OfType<Paragraph>().Single()).Should().Equal("one ", " two");
    }

    [StaFact]
    public void Replace_OnTheSecondOfTwoAdjacentCommentMarks_WritesTheTextWhereThatMarkWas()
    {
        var view = Load(document => AddComments(document, 1, 2), AdjacentCommentsParagraph());

        WithDialog(view, "^a", "|", dialog =>
        {
            dialog.FindNextForTest();
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        Labels(view.Model.Blocks.OfType<Paragraph>().Single()).Should().Equal("one ", "c1", "|", " two");
    }

    [StaFact]
    public void Replace_OnACommentMarkInATableCell_ConsumesTheMarkTheSecondOfTwoIncluded()
    {
        var cell = new TableCell();
        cell.Paragraphs.Add(AdjacentCommentsParagraph());
        var row = new TableRow();
        row.Cells.Add(cell);
        var table = new Table();
        table.Rows.Add(row);
        var view = Load(document => AddComments(document, 1, 2), new Paragraph("intro"), table);

        WithDialog(view, "^a", string.Empty, dialog =>
        {
            dialog.FindNextForTest();
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        Labels(view.Model.Blocks.OfType<Table>().Single().Rows[0].Cells[0].Paragraphs[0])
            .Should().Equal("one ", "c1", " two");
    }

    [StaFact]
    public void Replace_WithAPageBreakCode_WritesABreakRunNotTheControlCharacter()
    {
        var view = Load(_ => { }, new Paragraph("one; two"));

        WithDialog(view, "; ", "^m", dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraphs = view.Model.Blocks.OfType<Paragraph>().ToList();
        string.Concat(paragraphs.Select(paragraph => paragraph.PlainText)).Should().Be("onetwo");
        paragraphs.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.IsPageBreak);
        paragraphs.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run => run.Text.Contains('\f'));
    }

    [StaFact]
    public void Replace_WithNumericCodes_WritesThoseCharacters_AndFindWhatReadsThem()
    {
        var view = Load(_ => { }, new Paragraph("Terms (c) apply — always"));

        WithDialog(view, "(c)", "^0169", dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });
        WithDialog(view, "^u8212", "^0150", dialog =>
        {
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        view.Model.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("Terms © apply – always");
    }

    [StaFact]
    public void FindNext_OnACommentMark_AdvancesToTheNextOneInsteadOfRepeatingIt()
    {
        var view = Load(
            document => AddComments(document, 1, 2),
            CommentedParagraph(1, "one ", " two"),
            CommentedParagraph(2, "three ", " four"));

        // Replacing after two Find Nexts must act on the SECOND mark, not the first again.
        WithDialog(view, "^a", string.Empty, dialog =>
        {
            dialog.FindNextForTest();
            dialog.FindNextForTest();
            dialog.ReplaceForTest();
        });

        view.CommitToModel();
        var paragraphs = view.Model.Blocks.OfType<Paragraph>().ToList();
        paragraphs[0].Runs.Should().ContainSingle(run => run.IsCommentReference, "the first mark was stepped past");
        paragraphs[1].Runs.Should().NotContain(run => run.IsCommentReference);
        paragraphs[1].PlainText.Should().Be("three  four");
    }
}
