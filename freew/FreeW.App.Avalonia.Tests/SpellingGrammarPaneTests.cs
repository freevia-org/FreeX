using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Free.Shared.Ribbon;
using FreeW.App.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Proofing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class SpellingGrammarPaneTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public Task Table_context_corrections_target_the_selected_cell_and_are_undoable()
        => Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = new Table();
            var row = new TableRow();
            var cell = new TableCell("teh");
            var nested = new Table();
            var nestedRow = new TableRow();
            var nestedCell = new TableCell("teh");
            nestedRow.Cells.Add(nestedCell);
            nested.Rows.Add(nestedRow);
            cell.NestedTables.Add(nested);
            row.Cells.Add(cell);
            table.Rows.Add(row);
            document.Blocks.Add(table);

            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            var host = editor.CreateProofingReviewHost();
            var issues = host.CollectIssues().Where(issue => issue.Text == "teh").ToArray();
            issues.Should().HaveCount(2);
            editor.Measure(new Size(816, 2000));
            var nestedPoint = editor.NestedCaretStopsForTest.Single(stop => stop.Text == "teh" && stop.Offset == 1).Point;
            editor.PositionCaretForContextMenuForTest(nestedPoint);
            editor.CurrentProofingDiagnostic!.TableParagraph.Should().Be(issues[0].TableParagraph);
            editor.ReplaceCurrentProofingWord("the").Should().BeTrue();
            nestedCell.Paragraphs[0].PlainText.Should().Be("the");
            cell.Paragraphs[0].PlainText.Should().Be("teh");

            host.SelectIssue(issues[1]);
            editor.CurrentProofingDiagnostic!.TableParagraph.Should().Be(issues[1].TableParagraph);
            editor.ReplaceCurrentProofingWord("the").Should().BeTrue();
            cell.Paragraphs[0].PlainText.Should().Be("the");
            editor.Undo();
            cell.Paragraphs[0].PlainText.Should().Be("teh");
            nestedCell.Paragraphs[0].PlainText.Should().Be("the");
        }, CancellationToken.None);

    [Fact]
    public Task Change_all_updates_body_and_nested_table_cells_as_one_undo()
        => Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("teh"));
            var table = new Table();
            var row = new TableRow();
            var cell = new TableCell("teh");
            var nested = new Table();
            var nestedRow = new TableRow();
            var nestedCell = new TableCell("teh");
            nestedRow.Cells.Add(nestedCell);
            nested.Rows.Add(nestedRow);
            cell.NestedTables.Add(nested);
            row.Cells.Add(cell);
            table.Rows.Add(row);
            document.Blocks.Add(table);

            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            editor.MoveCaretToBlockForTest(0, 0);
            var session = new ProofingReviewSession(editor.CreateProofingReviewHost());
            session.Start();
            session.Current!.Text.Should().Be("teh");
            session.ChangeAll(0).Should().BeTrue();
            ((Paragraph)document.Blocks[0]).PlainText.Should().Be("the");
            cell.Paragraphs[0].PlainText.Should().Be("the");
            nestedCell.Paragraphs[0].PlainText.Should().Be("the");
            editor.Undo();
            ((Paragraph)document.Blocks[0]).PlainText.Should().Be("teh");
            cell.Paragraphs[0].PlainText.Should().Be("teh");
            nestedCell.Paragraphs[0].PlainText.Should().Be("teh");
        }, CancellationToken.None);

    [Fact]
    public Task Ribbon_spelling_command_opens_the_same_review_pane_as_F7()
        => Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Editor.LoadDocument(DocumentWithText("She ate a apple."));
                var registry = window.RibbonRegistryForTests!;
                registry.TryGet(new RibbonCommandId("freew.spelling-grammar"), out var command).Should().BeTrue();
                command.Should().BeOfType<ActionRibbonCommand>();
                command!.Execute(RibbonCommandContext.Empty);
                var pane = window.GetLogicalDescendants().OfType<SpellingGrammarPane>().Single();
                pane.IsReviewing.Should().BeTrue();
                pane.IssueText.Should().Be("a");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public Task F7_pane_presents_and_applies_a_spelling_suggestion()
        => Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("teh"));
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            editor.MoveCaretToBlockForTest(0, 1);
            var completionMessages = new List<string>();
            var pane = new SpellingGrammarPane(editor, (message, _) => completionMessages.Add(message));
            var window = new Window { Content = new StackPanel { Children = { editor, pane } } };

            try
            {
                window.Show();
                window.Measure(new Size(800, 600));
                window.Arrange(new Rect(0, 0, 800, 600));

                pane.Start();

                pane.IsPaneVisible.Should().BeTrue();
                pane.IsReviewing.Should().BeTrue();
                pane.IssueText.Should().Be("teh");
                pane.Suggestions.Should().Contain("the");
                pane.ChangeEnabled.Should().BeTrue();

                pane.ChangeButtonForTests.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                ((Paragraph)document.Blocks[0]).PlainText.Should().Be("the");
                pane.IsPaneVisible.Should().BeFalse();
                pane.IsReviewing.Should().BeFalse();
                completionMessages.Should().ContainSingle();
                editor.CanUndo.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public Task Configured_grammar_rules_apply_to_indicators_and_review_without_losing_session_ignores()
        => Session.Dispatch(() =>
        {
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(DocumentWithText("She ate a apple and the the pear."));
            var host = editor.CreateProofingReviewHost();
            editor.GrammarOptions = new GrammarCheckOptions([GrammarRuleIds.IndefiniteArticle]);
            editor.BuildVisibleProofingDiagnostics().Should().NotContain(issue => issue.RuleId == GrammarRuleIds.IndefiniteArticle);
            host.CollectIssues().Should().NotContain(issue => issue.RuleId == GrammarRuleIds.IndefiniteArticle);
            host.IgnoreGrammarRule(GrammarRuleIds.RepeatedWord);
            editor.GrammarOptions = GrammarCheckOptions.Default;
            host.CollectIssues().Should().Contain(issue => issue.RuleId == GrammarRuleIds.IndefiniteArticle);
            host.CollectIssues().Should().NotContain(issue => issue.RuleId == GrammarRuleIds.RepeatedWord);
        }, CancellationToken.None);

    [Fact]
    public Task Ignored_grammar_occurrences_and_rules_disappear_from_indicators_and_context()
        => Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("The the word."));
            document.Blocks.Add(new Paragraph("The the sentence."));
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            var host = editor.CreateProofingReviewHost();
            var repeated = host.CollectIssues().Where(issue => issue.RuleId == GrammarRuleIds.RepeatedWord).ToArray();
            repeated.Should().HaveCount(2);

            host.IgnoreOnce(repeated[0]);
            editor.BuildVisibleProofingDiagnostics().Where(issue => issue.RuleId == GrammarRuleIds.RepeatedWord)
                .Should().ContainSingle().Which.BlockIndex.Should().Be(1);
            editor.MoveCaretToBlockForTest(0, repeated[0].Offset + 1);
            editor.CurrentProofingDiagnostic?.RuleId.Should().NotBe(GrammarRuleIds.RepeatedWord);

            host.IgnoreGrammarRule(GrammarRuleIds.RepeatedWord);
            editor.BuildVisibleProofingDiagnostics().Should().NotContain(issue => issue.RuleId == GrammarRuleIds.RepeatedWord);
            host.CollectIssues().Should().NotContain(issue => issue.RuleId == GrammarRuleIds.RepeatedWord);
            editor.MoveCaretToBlockForTest(1, repeated[1].Offset + 1);
            editor.CurrentProofingDiagnostic?.RuleId.Should().NotBe(GrammarRuleIds.RepeatedWord);
        }, CancellationToken.None);

    [Fact]
    public Task Proofing_navigation_requests_scrolling_to_each_selected_issue()
        => Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("teh"));
            document.Blocks.Add(new Paragraph("teh"));
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            editor.MoveCaretToBlockForTest(0, 0);
            var scrollRequests = 0;
            editor.ScrollToCaretRequested += () => scrollRequests++;
            var session = new ProofingReviewSession(editor.CreateProofingReviewHost());

            session.Start();
            session.Current!.BlockIndex.Should().Be(0);
            scrollRequests.Should().Be(1);
            session.IgnoreOnce().Should().BeTrue();
            session.Current!.BlockIndex.Should().Be(1);
            scrollRequests.Should().Be(2);
        }, CancellationToken.None);

    [Fact]
    public Task Change_all_rolls_back_earlier_replacements_when_a_locked_paragraph_declines_the_edit()
        => Session.Dispatch(() =>
        {
            var locked = new Paragraph("teh")
            {
                BlockContentControl = new BlockContentControl(
                    BlockContentControlKind.RichText,
                    LockMode: ContentControlLockMode.ContentLocked),
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(locked);
            document.Blocks.Add(new Paragraph("teh"));
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(document);
            editor.MoveCaretToBlockForTest(0, 1);
            var session = new ProofingReviewSession(editor.CreateProofingReviewHost());

            session.Start();
            session.Current.Should().NotBeNull();
            session.Current!.BlockIndex.Should().Be(0);

            session.ChangeAll(0).Should().BeFalse();

            editor.Document.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText)
                .Should().Equal("teh", "teh");
            session.ChangeCount.Should().Be(0);
            editor.CanUndo.Should().BeFalse();
        }, CancellationToken.None);

    [Fact]
    public Task Ignore_once_for_spelling_skips_only_the_current_occurrence()
        => Session.Dispatch(() =>
        {
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(DocumentWithText("teh teh"));
            editor.MoveCaretToBlockForTest(0, 1);
            var session = new ProofingReviewSession(editor.CreateProofingReviewHost());

            session.Start();
            session.Current!.Offset.Should().Be(0);

            session.IgnoreOnce().Should().BeTrue();
            session.Current.Should().NotBeNull();
            session.Current!.Offset.Should().Be(4);

            editor.MoveCaretToBlockForTest(0, 1);
            session.Start();
            session.Current.Should().NotBeNull("a new walk should not inherit an editor-wide Ignore All");
            session.Current!.Offset.Should().Be(0);
        }, CancellationToken.None);

    [Fact]
    public Task Loading_a_document_recreates_the_pane_session_and_clears_its_ignored_words()
        => Session.Dispatch(() =>
        {
            var editor = new DocumentView(new CustomDictionaryStore(null));
            editor.LoadDocument(DocumentWithText("teh"));
            editor.MoveCaretToBlockForTest(0, 1);
            var pane = new SpellingGrammarPane(editor, (_, _) => { });

            pane.Start();
            pane.IsReviewing.Should().BeTrue();
            pane.IgnoreAllButtonForTests.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            pane.IsReviewing.Should().BeFalse();

            editor.LoadDocument(DocumentWithText("teh"));
            editor.MoveCaretToBlockForTest(0, 1);
            pane.Start();

            pane.IsPaneVisible.Should().BeTrue();
            pane.IsReviewing.Should().BeTrue();
            pane.IssueText.Should().Be("teh");
        }, CancellationToken.None);

    private static TextDocument DocumentWithText(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        return document;
    }
}
