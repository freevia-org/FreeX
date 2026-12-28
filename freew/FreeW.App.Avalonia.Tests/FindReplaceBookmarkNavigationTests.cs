using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FindReplaceBookmarkNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task GoTo_UsesSelectedNestedBookmarkAndRejectsRemovedTarget()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Start"));
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("Prefix"));
            paragraph.Runs.Add(new Run("Target"));
            paragraph.BookmarkNames.Add("same");
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "same"));
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            outer.Rows[0].Cells[0].Paragraphs[0].BookmarkNames.Add("same");
            document.Blocks.Add(outer);

            var view = new DocumentView();
            view.LoadDocument(document);
            var dialog = new FindReplaceDialog(view);
            try
            {
                var controls = dialog.GetLogicalDescendants().OfType<Control>().ToArray();
                var combo = controls.OfType<ComboBox>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == "FindReplaceGoToTargetComboBox");
                var go = controls.OfType<Button>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == "FindReplaceGoToButton");
                var target = combo.ItemsSource!.Cast<FindReplaceGoToTarget>()
                    .Single(item => item.Bookmark?.NestedAddress is not null);
                combo.SelectedItem = target;
                go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view.NestedCaretOffsetForTest.Should().Be(6);
                view.NestedCaretTextForTest.Should().Be("PrefixTarget");

                Bookmarks.RemoveBookmarkAt(document, target.Bookmark!.Value);
                go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view.NestedCaretOffsetForTest.Should().Be(6);
                view.NestedCaretTextForTest.Should().Be("PrefixTarget");
                dialog.StatusForTest.Should().Be("Bookmark is no longer available.");
            }
            finally
            {
                dialog.Close();
            }
        }, CancellationToken.None);
    }
}
