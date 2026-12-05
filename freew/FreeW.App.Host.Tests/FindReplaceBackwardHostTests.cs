using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;
using ModelParagraph = FreeW.Core.Model.Paragraph;

namespace FreeW.App.Host.Tests;

public sealed class FindReplaceBackwardHostTests
{
    [StaFact]
    public void PreviousButtonSelectsThePriorNativeBodyOccurrenceAndWraps()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.Blocks.AddRange([new ModelParagraph("FIRST TOKEN"), new ModelParagraph("LAST TOKEN END")]);
        WithDialog(document, (view, dialog) =>
        {
            FindBox(dialog).Text = "END"; Click(dialog, FindReplaceDialogActionKind.FindNext);
            FindBox(dialog).Text = "TOKEN";
            foreach (var expected in new[] { 1, 0, 1 })
            {
                Click(dialog, FindReplaceDialogActionKind.FindPrevious); view.Selection.Text.Should().Be("TOKEN");
                view.TryLocateBodyFindMatch(view.Selection.Start, view.Selection.End)!.Value.Block.Should().Be(expected);
            }
        });
    }

    [StaFact]
    public void PreviousHonorsTheNativeSelectionStartWhenAnOverlappingMatchEndsThere()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new ModelParagraph("ababa"));
        WithDialog(document, (view, dialog) =>
        {
            FindBox(dialog).Text = "b"; Click(dialog, FindReplaceDialogActionKind.FindNext); Click(dialog, FindReplaceDialogActionKind.FindNext);
            view.TryLocateBodyFindMatch(view.Selection.Start, view.Selection.End)!.Value.Start.Should().Be(3);
            FindBox(dialog).Text = "aba"; Click(dialog, FindReplaceDialogActionKind.FindPrevious);
            view.Selection.Text.Should().Be("aba"); view.TryLocateBodyFindMatch(view.Selection.Start, view.Selection.End)!.Value.Start.Should().Be(0);
        });
    }

    [StaFact]
    public void PreviousVisitsParentAfterNestedChildThenParentBeforeInAuthoredOrder()
    {
        var root = Table.Create(1, 1); var cell = root.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange([new ModelParagraph("PARENTBEFORE TOKEN"), new ModelParagraph("PARENTAFTER TOKEN END")]);
        var child = Table.Create(1, 1); child.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("CHILD TOKEN"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(root);
        WithDialog(document, (view, dialog) =>
        {
            FindBox(dialog).Text = "END"; Click(dialog, FindReplaceDialogActionKind.FindNext); FindBox(dialog).Text = "TOKEN";
            Click(dialog, FindReplaceDialogActionKind.FindPrevious); view.Selection.Text.Should().Be("TOKEN");
            view.TryLocateTableCellFindMatch(view.Selection.Start, view.Selection.End)!.Value.TableParagraphIndex.Should().Be(1);
            Click(dialog, FindReplaceDialogActionKind.FindPrevious); view.NestedFindCueText.Should().Be("TOKEN");
            Click(dialog, FindReplaceDialogActionKind.FindPrevious); view.Selection.Text.Should().Be("TOKEN");
            view.TryLocateTableCellFindMatch(view.Selection.Start, view.Selection.End)!.Value.TableParagraphIndex.Should().Be(0);
            Click(dialog, FindReplaceDialogActionKind.FindNext); view.NestedFindCueText.Should().Be("TOKEN");
            Click(dialog, FindReplaceDialogActionKind.FindNext); view.Selection.Text.Should().Be("TOKEN");
            view.TryLocateTableCellFindMatch(view.Selection.Start, view.Selection.End)!.Value.TableParagraphIndex.Should().Be(1);
        });
    }

    [StaFact]
    public void AdjacentTextlessMarksMoveBackwardOnActualNativePointers()
    {
        var paragraph = new ModelParagraph(); paragraph.Runs.AddRange([Run.CommentReference(1), Run.CommentReference(2)]);
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(paragraph);
        document.Comments[1] = new Comment(1, "First"); document.Comments[2] = new Comment(2, "Second");
        WithDialog(document, (view, dialog) =>
        {
            FindBox(dialog).Text = "^a"; Click(dialog, FindReplaceDialogActionKind.FindPrevious);
            var first = view.CaretPosition; Click(dialog, FindReplaceDialogActionKind.FindPrevious);
            first.CompareTo(view.CaretPosition).Should().BeGreaterThan(0);
            view.Model.Comments.Keys.Should().BeEquivalentTo([1, 2]);
        });
    }

    private static void WithDialog(TextDocument document, Action<DocumentView, FindReplaceDialog> test)
    {
        var view = new DocumentView(); view.LoadModel(document);
        var window = new Window { Width = 900, Height = 750, Content = view, WindowState = WindowState.Normal, ShowActivated = false };
        var dialog = new FindReplaceDialog(null!, view);
        try { window.Show(); dialog.Show(); test(view, dialog); }
        finally { dialog.Close(); window.Close(); }
    }
    private static TextBox FindBox(FindReplaceDialog dialog) => Descendants(dialog).OfType<TextBox>()
        .Single(control => AutomationProperties.GetAutomationId(control) == "FindReplaceFindTextBox");
    private static void Click(FindReplaceDialog dialog, FindReplaceDialogActionKind kind)
    {
        var id = FindReplaceDialogPlanner.Surface.Actions.Single(action => action.Kind == kind).AutomationId;
        var button = Descendants(dialog).OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == id);
        button.IsVisible.Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
