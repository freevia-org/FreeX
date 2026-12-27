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

            Bookmarks.RemoveBookmarkAt(editor.Model, target.Bookmark!.Value);
            go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            editor.BodyTextRangeForTest().Should().Be(expected);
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
