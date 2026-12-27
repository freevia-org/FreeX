using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class FindReplaceBookmarkNavigationTests
{
    [StaFact]
    public void GoTo_UsesSelectedBookmarkBoundaryAndRejectsRemovedTarget()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First") { BookmarkName = "same" });
        var second = new Paragraph("Prefix");
        second.Runs.Add(new Run("Target"));
        second.BookmarkNames.Add("same");
        second.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "same"));
        document.Blocks.Add(second);
        var editor = new DocumentView();
        editor.LoadModel(document);
        var dialog = new FindReplaceDialog(null!, editor);
        try
        {
            var controls = Descendants(dialog).ToArray();
            var combo = controls.OfType<ComboBox>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "FindReplaceGoToTargetComboBox");
            var go = controls.OfType<Button>().Single(control =>
                AutomationProperties.GetAutomationId(control) == "FindReplaceGoToButton");
            var target = combo.ItemsSource!.Cast<FindReplaceGoToTarget>()
                .Single(item => item.Bookmark is { BlockIndex: 1 });
            combo.SelectedItem = target;
            go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var expected = new DocumentTextRange(new DocumentTextPosition(1, 6), new DocumentTextPosition(1, 6));
            editor.BodyTextRangeForTest().Should().Be(expected);

            // The native FlowDocument changes before the model is committed.
            var first = editor.Document.Blocks.FirstBlock!;
            editor.Document.Blocks.InsertBefore(first, new System.Windows.Documents.Paragraph(
                new System.Windows.Documents.Run("Inserted")));
            var caretBefore = editor.CaretPosition;
            go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.CaretPosition.CompareTo(caretBefore).Should().Be(0);
            editor.Model.Blocks.Count.Should().Be(3);

            // A newly opened dialog should list the current native document.
            var refreshed = new FindReplaceDialog(null!, editor);
            try
            {
                var refreshedCombo = Descendants(refreshed).OfType<ComboBox>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == "FindReplaceGoToTargetComboBox");
                refreshedCombo.ItemsSource!.Cast<FindReplaceGoToTarget>()
                    .Should().Contain(item => item.Bookmark.HasValue && item.Bookmark.Value.BlockIndex == 2);
            }
            finally
            {
                refreshed.Close();
            }
        }
        finally
        {
            dialog.Close();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
