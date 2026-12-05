using System.Runtime.ExceptionServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using FreeW.App.Presentation;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Actual normal-app row/ribbon routes must produce one source-owned reversible review edit.</summary>
public sealed class ReviewPaneCommandHistoryTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("pane", true)]
    [InlineData("pane", false)]
    [InlineData("ribbon", true)]
    [InlineData("ribbon", false)]
    public Task ActualSelectedReviewRouteOwnsTheParagraphMergeAndOneUndoRedo(string route, bool acceptDeletion) => InWindow(window =>
    {
        var document = new TextDocument();
        var first = new Paragraph("LEFT ")
        {
            StyleId = "SameStyle", MarkRevision = acceptDeletion ? RevisionKind.Deleted : RevisionKind.Inserted,
            MarkRevisionAuthor = "Fixture", MarkRevisionDateXml = "2026-01-01T00:00:00Z"
        };
        first.BookmarkNames.Add("First"); first.BookmarkBoundaries.Add(new("range", BookmarkBoundaryKind.Start, 0, "Range"));
        var last = new Paragraph("RIGHT") { StyleId = "SameStyle" };
        last.BookmarkNames.Add("Last"); last.BookmarkBoundaries.Add(new("range", BookmarkBoundaryKind.End, 1));
        document.Blocks.AddRange([first, last]);
        var editor = window.Editor; editor.LoadDocument(document); Pump(); window.UpdateLayout(); Pump();
        editor.Document.Should().BeSameAs(document); editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
        var entry = RevisionList.Enumerate(document).Should().ContainSingle().Which;
        entry.Paragraph.Should().BeSameAs(first); entry.Run.Should().BeNull();
        entry.Kind.Should().Be(acceptDeletion ? RevisionEntryKind.Deletion : RevisionEntryKind.Insertion);
        var before = Snapshot(document);
        SelectReviewTab(window); ClickRibbon(window, "freew.reviewing-pane");
        var pane = window.GetVisualDescendants().OfType<ReviewingPane>().Single();
        pane.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(pane).Should().BeSameAs(window);
        var list = pane.GetVisualDescendants().OfType<ListBox>().Single();
        list.Items.Should().HaveCount(1); list.SelectedIndex = 0; Pump(); window.UpdateLayout(); Pump();
        list.SelectedIndex.Should().Be(0); list.SelectedItem.Should().NotBeNull();
        if (route == "pane")
        {
            var button = pane.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, acceptDeletion ? "Accept" : "Reject"));
            Click(window, button);
        }
        else ClickRibbon(window, acceptDeletion ? "freew.accept-this" : "freew.reject-this");
        Pump(); window.UpdateLayout(); Pump();
        document.Blocks.Should().Equal(last); AssertMerged(last);
        RevisionList.Enumerate(document).Should().BeEmpty(); var resolved = Snapshot(document);
        editor.CanUndo.Should().BeTrue("the actual pane and ribbon must use the owner command bus, not an external mutation");
        editor.Undo(); Pump(); Snapshot(document).Should().Be(before); document.Blocks.Should().Equal(first, last);
        editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();
        editor.Redo(); Pump(); Snapshot(document).Should().Be(resolved); AssertMerged(last);
        editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
    });

    private static void AssertMerged(Paragraph paragraph)
    {
        paragraph.PlainText.Should().Be("LEFT RIGHT"); paragraph.BookmarkNames.Should().Equal("First", "Last");
        paragraph.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("range", BookmarkBoundaryKind.Start, 0, "Range"),
            new BookmarkBoundary("range", BookmarkBoundaryKind.End, 2));
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document.Blocks.Cast<object>().ToArray());
    private static void SelectReviewTab(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));
        tabs.ApplyTemplate(); var presenter = tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter");
        presenter.ApplyTemplate(); Pump(); window.UpdateLayout(); Pump();
        var review = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review"));
        tabs.SelectedItem = review; Pump(); window.UpdateLayout(); Pump();
        tabs.SelectedItem.Should().BeSameAs(review);
        review.Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
    }
    private static void ClickRibbon(MainWindow window, string command) => Click(window,
        window.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Tag, command) && item.IsVisible));
    private static void Click(MainWindow window, Button button)
    {
        button.IsVisible.Should().BeTrue(); button.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(button).Should().BeSameAs(window);
        button.Focus().Should().BeTrue(); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); window.UpdateLayout(); Pump();
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Task InWindow(Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme); MainWindow? window = null;
        Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true) { Width = 1600, Height = 1100 };
            window.Show(); Pump(); window.UpdateLayout(); Pump(); action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); Pump(); } catch (Exception error) { cleanup.Add(error); }
            }
            try { app.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }, CancellationToken.None);
}
