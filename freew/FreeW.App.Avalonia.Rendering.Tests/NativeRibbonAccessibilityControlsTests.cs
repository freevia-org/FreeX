using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Options;
using FreeW.Core.Model;
using Xunit.Abstractions;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>
/// Normal shipping controls for two native observations. Headless Invoke/input results do not
/// establish macOS AX activation or Sky's choice of a clickable point.
/// </summary>
public sealed class NativeRibbonAccessibilityControlsTests(ITestOutputHelper output)
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("invoke")]
    [InlineData("pointer")]
    [InlineData("enter")]
    [InlineData("show-at")]
    public Task CollapsedTrackingRealActivationKeepsItsMenuUntilDismissed(string route) => InWindow(1040, window =>
    {
        SelectReview(window);
        var anchor = window.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Tag, "collapsed:tracking") && button.IsVisible);
        var host = anchor.GetVisualAncestors().OfType<global::Avalonia.Controls.ContentControl>().First(control => ReferenceEquals(control.Content, anchor));
        var flyout = anchor.Flyout.Should().BeOfType<MenuFlyout>().Which;
        var opened = 0; var closed = 0; var activated = 0; var deactivated = 0;
        flyout.Opened += (_, _) => opened++;
        flyout.Closed += (_, _) => closed++;
        window.Activated += (_, _) => activated++;
        window.Deactivated += (_, _) => deactivated++;
        anchor.IsEnabled.Should().BeTrue(); anchor.Focus().Should().BeTrue();
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(anchor);
        try
        {
            if (route == "show-at") flyout.ShowAt(anchor);
            else Activate(window, anchor, route);
            for (var turn = 0; turn < 3; turn++)
            {
                Layout(window);
                output.WriteLine($"{route} turn={turn} open={flyout.IsOpen} opened={opened} closed={closed} active={window.IsActive} activated={activated} deactivated={deactivated} focus={window.FocusManager.GetFocusedElement()?.GetType().Name}");
                flyout.IsOpen.Should().BeTrue("the same collapsed control must retain its live menu across layout/focus work");
                host.Content.Should().BeSameAs(anchor, "opening a menu must not replace the adaptive group presentation");
                TopLevel.GetTopLevel(anchor).Should().BeSameAs(window);
            }
            opened.Should().Be(1); closed.Should().Be(0);
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            var track = items.Single(item => Equals(item.Tag, "freew.track-changes"));
            track.IsEnabled.Should().BeTrue(); TopLevel.GetTopLevel(track).Should().NotBeNull();
            items.Should().Contain(item => ReferenceEquals(window.FocusManager.GetFocusedElement(), item));
            // Ordinary menus are not owned by key-tip cleanup (also called on window deactivation).
            AvaloniaRibbonRenderer.SetTopLevelKeyTipsVisible(ReviewTabs(window), false);
            Layout(window); flyout.IsOpen.Should().BeTrue(); closed.Should().Be(0);
            window.Editor.TrackChangesEnabled.Should().BeFalse();
            // Pinned Avalonia MenuItemAutomationPeer does not expose IInvokeProvider. Exercise
            // the actual focused menu keyboard path rather than inventing an unavailable pattern.
            track.Focus().Should().BeTrue();
            var popup = TopLevel.GetTopLevel(track)!;
            popup.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            popup.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Layout(window); window.Editor.TrackChangesEnabled.Should().BeTrue();
            window.Editor.Document.TrackRevisions.Should().BeTrue();
        }
        finally { flyout.Hide(); Layout(window); }
        closed.Should().Be(1);
    });

    [Theory]
    [InlineData("toggle")]
    [InlineData("pointer")]
    [InlineData("enter")]
    public Task ExpandedTrackingAt1920UsesTheSameRealActivationRoutes(string route) => InWindow(1920, window =>
    {
        SelectReview(window);
        window.GetVisualDescendants().OfType<Button>().Should().NotContain(button =>
            Equals(button.Tag, "collapsed:tracking") && button.IsVisible);
        var track = window.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Tag, "freew.track-changes") && button.IsVisible);
        track.Focus().Should().BeTrue();
        window.Editor.TrackChangesEnabled.Should().BeFalse();
        Activate(window, track, route); Layout(window);
        window.Editor.TrackChangesEnabled.Should().BeTrue(); window.Editor.Document.TrackRevisions.Should().BeTrue();
        Activate(window, track, route); Layout(window);
        window.Editor.TrackChangesEnabled.Should().BeFalse(); window.Editor.Document.TrackRevisions.Should().BeFalse();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NoteRootMayHaveAnOffViewportCenterWhileVisibleParagraphAndAutomationFocusRemainUsable(bool footnote) => InWindow(1040, window =>
    {
        var (editor, viewport) = OpenNote(window, footnote);
        var root = ControlAutomationPeer.CreatePeerForElement(editor);
        var first = ParagraphPeer(root, "Seed note");
        root.SetFocus(); Layout(window);
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        first.SetFocus(); Layout(window);
        var rootBounds = root.GetBoundingRectangle(); var paragraphBounds = first.GetBoundingRectangle();
        var visible = ViewportBounds(window, viewport);
        output.WriteLine($"note footnote={footnote} root={rootBounds} paragraph={paragraphBounds} viewport={visible} offset={viewport.Offset} extent={viewport.Extent} rootOffscreen={root.IsOffscreen()} paragraphOffscreen={first.IsOffscreen()}");
        rootBounds.Height.Should().BeGreaterThan(visible.Height);
        rootBounds.Intersects(visible).Should().BeTrue(); visible.Contains(rootBounds.Center).Should().BeFalse();
        paragraphBounds.Intersects(visible).Should().BeTrue("the first note paragraph is on-screen even when the document center is not");
        first.IsOffscreen().Should().BeFalse();
        window.FocusManager.GetFocusedElement().Should().BeSameAs(editor);
        editor.Document.Blocks.OfType<Paragraph>().First().PlainText.Should().Contain("Seed note");
        var last = ParagraphPeer(root, "Tail note");
        last.SetFocus(); Layout(window);
        last.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeTrue(
            "semantic SetFocus must reveal the addressed note paragraph");
        window.FocusManager.GetFocusedElement().Should().BeSameAs(editor);
        window.Editor.CanUndo.Should().BeFalse("automation focus and scrolling must not author an edit");
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NoteSemanticParagraphOffscreenStateFollowsTheActualScrollViewport(bool footnote) => InWindow(1040, window =>
    {
        var (editor, viewport) = OpenNote(window, footnote);
        var root = ControlAutomationPeer.CreatePeerForElement(editor);
        var first = ParagraphPeer(root, "Seed note"); var last = ParagraphPeer(root, "Tail note");
        first.SetFocus(); Layout(window);
        first.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeTrue();
        last.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeFalse();
        output.WriteLine($"first-visible footnote={footnote} first={first.GetBoundingRectangle()} last={last.GetBoundingRectangle()} viewport={ViewportBounds(window, viewport)} lastOffscreen={last.IsOffscreen()}");
        last.IsOffscreen().Should().BeTrue("a nonempty semantic rectangle outside its scroll clip is off-screen");
        last.SetFocus(); Layout(window);
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        last.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeTrue();
        last.IsOffscreen().Should().BeFalse();
        first.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeFalse();
        first.IsOffscreen().Should().BeTrue();
        window.Editor.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task OrdinaryBodySemanticFocusScrollsTheRequestedParagraphAndUpdatesOffscreenState() => InWindow(1040, window =>
    {
        var (editor, viewport, root) = OpenBody(window);
        var first = ParagraphPeer(root, "Seed body"); var last = ParagraphPeer(root, "Tail body");
        first.SetFocus(); Layout(window);
        first.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeTrue();
        first.IsOffscreen().Should().BeFalse(); last.IsOffscreen().Should().BeTrue();
        last.SetFocus(); Layout(window);
        window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
        last.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeTrue();
        first.GetBoundingRectangle().Intersects(ViewportBounds(window, viewport)).Should().BeFalse();
        last.IsOffscreen().Should().BeFalse(); first.IsOffscreen().Should().BeTrue();
        editor.CanUndo.Should().BeFalse();
    });

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.75)]
    public Task PartiallyClippedBodyParagraphStaysOnscreenWithoutShrinkingItsGeometry(double scale) => InWindow(1040, window =>
    {
        var (editor, viewport, root) = OpenBody(window);
        editor.GetVisualAncestors().OfType<LayoutTransformControl>().First().LayoutTransform = new ScaleTransform(scale, scale);
        Layout(window);
        var first = ParagraphPeer(root, "Seed body"); first.SetFocus(); Layout(window);
        var before = first.GetBoundingRectangle(); var documentSize = root.GetBoundingRectangle().Size;
        var clip = ViewportBounds(window, viewport);
        viewport.Offset += new Vector(0, before.Bottom - clip.Top - 1); Layout(window);
        var after = first.GetBoundingRectangle(); var intersection = after.Intersect(ViewportBounds(window, viewport));
        output.WriteLine($"partial scale={scale} before={before} after={after} clip={ViewportBounds(window, viewport)} intersection={intersection}");
        intersection.Height.Should().BeGreaterThan(0).And.BeLessThan(after.Height);
        first.IsOffscreen().Should().BeFalse("even a small visible part of the paragraph remains on-screen");
        after.Size.Should().Be(before.Size); root.GetBoundingRectangle().Size.Should().Be(documentSize);
        viewport.Offset += new Vector(0, 2); Layout(window);
        first.GetBoundingRectangle().Intersect(ViewportBounds(window, viewport)).Height.Should().Be(0);
        first.IsOffscreen().Should().BeTrue(); first.GetBoundingRectangle().Size.Should().Be(before.Size);
        root.GetBoundingRectangle().Size.Should().Be(documentSize); editor.CanUndo.Should().BeFalse();
    });

    [Fact]
    public Task EmptyHiddenAndDetachedBodySemanticNodesAreOffscreen() => InWindow(1040, window =>
    {
        var (editor, viewport, root) = OpenBody(window, includeEmpty: true);
        var first = ParagraphPeer(root, "Seed body"); var empty = ParagraphPeer(root, string.Empty);
        first.SetFocus(); Layout(window); first.IsOffscreen().Should().BeFalse();
        var emptyBounds = empty.GetBoundingRectangle();
        (emptyBounds.Width <= 0 || emptyBounds.Height <= 0).Should().BeTrue(); empty.IsOffscreen().Should().BeTrue();
        var fullBounds = first.GetBoundingRectangle();
        viewport.IsVisible = false; Layout(window);
        first.IsOffscreen().Should().BeTrue("the editor's hidden scroll ancestor hides every semantic child");
        first.GetBoundingRectangle().Should().Be(fullBounds);
        viewport.IsVisible = true; Layout(window); first.SetFocus(); Layout(window); first.IsOffscreen().Should().BeFalse();
        var parent = editor.GetVisualAncestors().OfType<LayoutTransformControl>().First();
        parent.Child = null; Layout(window);
        try
        {
            TopLevel.GetTopLevel(editor).Should().BeNull();
            first.IsOffscreen().Should().BeTrue("a cached peer must not report a detached document on-screen");
        }
        finally { parent.Child = editor; Layout(window); }
        first.SetFocus(); Layout(window); first.IsOffscreen().Should().BeFalse(); editor.CanUndo.Should().BeFalse();
    });

    private static (DocumentView Editor, ScrollViewer Viewport, AutomationPeer Root) OpenBody(MainWindow window, bool includeEmpty = false)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        foreach (var index in Enumerable.Range(0, 60))
            document.Blocks.Add(new Paragraph(index == 0 ? "Seed body" : index == 59 ? "Tail body" : $"Body paragraph {index}"));
        if (includeEmpty) document.Blocks.Insert(1, new Paragraph());
        var editor = window.Editor; editor.LoadDocument(document); Layout(window);
        var viewport = editor.GetVisualAncestors().OfType<ScrollViewer>().First();
        return (editor, viewport, ControlAutomationPeer.CreatePeerForElement(editor));
    }

    private static void Activate(Window window, Button button, string route)
    {
        button.IsEnabled.Should().BeTrue(); button.IsVisible.Should().BeTrue();
        if (route == "invoke")
        {
            var invoke = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>();
            invoke.Should().NotBeNull(); invoke!.Invoke();
        }
        else if (route == "toggle")
        {
            var toggle = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IToggleProvider>();
            toggle.Should().NotBeNull(); toggle!.Toggle();
        }
        else if (route == "pointer")
        {
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
            point.Should().NotBeNull();
            window.MouseMove(point!.Value); window.MouseDown(point.Value, MouseButton.Left); window.MouseUp(point.Value, MouseButton.Left);
        }
        else
        {
            route.Should().Be("enter"); button.Focus().Should().BeTrue();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        }
    }

    private static (DocumentView Editor, ScrollViewer Viewport) OpenNote(MainWindow window, bool footnote)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("Body reference "); body.Runs.Add(footnote ? Run.FootnoteReference(47) : Run.EndnoteReference(47)); document.Blocks.Add(body);
        var paragraphs = Enumerable.Range(0, 60).Select(index => new Paragraph(index == 0 ? "Seed note" : index == 59 ? "Tail note" : $"Note paragraph {index}")).ToArray();
        if (footnote) document.Footnotes[47] = new Footnote(47);
        else document.Endnotes[47] = new Endnote(47);
        if (footnote) document.Footnotes[47].Content.AddRange(paragraphs);
        else document.Endnotes[47].Content.AddRange(paragraphs);
        window.Editor.LoadDocument(document); Layout(window);
        var pane = window.GetVisualDescendants().OfType<NotesPane>().Single(); pane.ShowAndSelect(footnote, 47); Layout(window);
        var editor = pane.GetVisualDescendants().OfType<DocumentView>().Single();
        var viewport = pane.GetVisualDescendants().OfType<ScrollViewer>().Single(control => ReferenceEquals(control.Content, editor));
        pane.IsVisible.Should().BeTrue(); editor.IsVisible.Should().BeTrue(); TopLevel.GetTopLevel(editor).Should().BeSameAs(window);
        return (editor, viewport);
    }

    private static AutomationPeer ParagraphPeer(AutomationPeer root, string text) => root.GetChildren()
        .Single(peer => peer.GetProvider<IValueProvider>()?.Value == text);

    private static Rect ViewportBounds(Window window, ScrollViewer viewport)
    {
        var presenter = viewport.GetVisualDescendants().OfType<ScrollContentPresenter>().Single();
        var origin = presenter.TranslatePoint(default, window); origin.Should().NotBeNull();
        return new Rect(origin!.Value, presenter.Bounds.Size);
    }

    private static TabControl ReviewTabs(MainWindow window) => window.GetVisualDescendants().OfType<TabControl>()
        .Single(control => control.Items.OfType<TabItem>().Any(item => Equals(item.Tag, "review")));

    private static void SelectReview(MainWindow window)
    {
        var tabs = ReviewTabs(window); tabs.ApplyTemplate();
        tabs.GetVisualDescendants().OfType<ItemsPresenter>().Single(item => item.Name == "PART_ItemsPresenter").ApplyTemplate();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Tag, "review")); Layout(window);
        ((TabItem)tabs.SelectedItem!).Content.Should().BeAssignableTo<Control>().Which.IsVisible.Should().BeTrue();
    }

    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }

    private static Task InWindow(double width, Action<MainWindow> action) => Session.Dispatch(() =>
    {
        var app = global::Avalonia.Application.Current!; var theme = new FluentTheme(); app.Styles.Add(theme);
        MainWindow? window = null; Exception? primary = null; var cleanup = new List<Exception>();
        try
        {
            window = new MainWindow([], new FreeWOptions(), new InMemoryApplicationOptionsStore<FreeWOptions>(),
                promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave), suppressStartupRecoveryOffer: true)
                { Width = width, Height = 1000 };
            window.Show(); Layout(window); window.IsVisible.Should().BeTrue(); action(window);
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (window is not null)
            {
                foreach (var child in window.OwnedWindows.ToArray()) try { child.Close(); } catch (Exception error) { cleanup.Add(error); }
                try { window.Close(); Layout(window); } catch (Exception error) { cleanup.Add(error); }
            }
            try { app.Styles.Remove(theme).Should().BeTrue(); } catch (Exception error) { cleanup.Add(error); }
        }
        if (primary is not null && cleanup.Count > 0) throw new AggregateException(new[] { primary }.Concat(cleanup));
        if (primary is not null) ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup.Count > 0) throw new AggregateException(cleanup);
    }, CancellationToken.None);
}
