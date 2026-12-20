using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewportRulerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Rulers_stay_in_the_viewport_and_follow_scrolled_pages() =>
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            for (var i = 0; i < 100; i++)
            {
                var paragraph = new Paragraph();
                paragraph.Runs.Add(new Run($"Paragraph {i}: " + new string('x', 80)));
                doc.Blocks.Add(paragraph);
            }
            var editor = new DocumentView { ShowRuler = true };
            editor.LoadDocument(doc);
            var scroller = new ScrollViewer
            {
                Content = new LayoutTransformControl
                {
                    LayoutTransform = new global::Avalonia.Media.ScaleTransform(1.25, 1.25),
                    Child = editor
                }
            };
            var workspace = new DocumentRulerWorkspace(editor, scroller);
            var window = new Window { Width = 900, Height = 600, Content = workspace };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);
                var horizontal = workspace.Children.OfType<DocumentViewportRuler>()
                    .Single(ruler => ruler.Height == 16);
                var vertical = workspace.Children.OfType<DocumentViewportRuler>()
                    .Single(ruler => ruler.Width == 16);
                var rulerTop = horizontal.TranslatePoint(new Point(0, 0), window);
                var initialPage = vertical.VisiblePageRects().First();
                var metrics = horizontal.HorizontalMetrics(horizontal.VisiblePageRects().First())!;
                metrics.Zoom.Should().BeApproximately(1.25, 0.02);
                scroller.Offset = new Vector(0, 1700);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Render);

                horizontal.TranslatePoint(new Point(0, 0), window).Should().Be(rulerTop);
                var scrolledPage = vertical.VisiblePageRects().First();
                scrolledPage.Top.Should().BeLessThan(initialPage.Top);
                scroller.Offset.Y.Should().BeGreaterThan(0);

                editor.ShowRuler = false;
                horizontal.IsVisible.Should().BeFalse();
                vertical.IsVisible.Should().BeFalse();
                editor.ShowRuler = true;
                editor.ViewMode = DocumentViewMode.Draft;
                horizontal.IsVisible.Should().BeFalse();
                editor.ViewMode = DocumentViewMode.PrintLayout;
                horizontal.IsVisible.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
