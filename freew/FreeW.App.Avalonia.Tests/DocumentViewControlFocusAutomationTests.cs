using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewControlFocusAutomationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Adjacent_controls_have_distinct_focus_and_bounds(int story)
    {
        await Session.Dispatch(() =>
        {
            var first = Run.PlainTextControl("First", alias: "First field");
            var second = Run.PlainTextControl("Second", alias: "Second field");
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Prefix "));
            paragraph.Runs.Add(first);
            paragraph.Runs.Add(new Run(" part") { Control = first.Control });
            paragraph.Runs.Add(second);
            paragraph.Runs.Add(new Run(" suffix"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            if (story is 1 or 3)
            {
                var table = Table.Create(1, 1);
                var target = table;
                if (story == 3)
                {
                    target = Table.Create(1, 1);
                    table.Rows[0].Cells[0].NestedTables.Add(target);
                    table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(1);
                }
                target.Rows[0].Cells[0].Paragraphs.Clear();
                target.Rows[0].Cells[0].Paragraphs.Add(paragraph);
                document.Blocks.Add(table);
            }
            else if (story == 2)
            {
                var header = new HeaderFooter();
                header.Paragraphs.Add(paragraph);
                document.Header = header;
                document.Blocks.Add(new Paragraph("Body"));
            }
            else document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            var window = new Window { Width = 900, Height = 1200, Content = view };
            try
            {
                window.Show();
                view.Measure(new Size(900, 1200));
                var root = ControlAutomationPeer.CreatePeerForElement(view);
                var fields = Descendants(root).Where(p =>
                    p.GetClassName() == "Document" + DocumentAccessibilityNodeKind.ContentControl).ToArray();
                Assert.Equal(2, fields.Length);
                Assert.All(fields, peer => Assert.True(peer.IsKeyboardFocusable()));
                fields[1].SetFocus();
                Assert.True(fields[1].HasKeyboardFocus());
                Assert.False(fields[0].HasKeyboardFocus());
                var firstBounds = fields[0].GetBoundingRectangle();
                var secondBounds = fields[1].GetBoundingRectangle();
                Assert.True(firstBounds.Width > 0 && secondBounds.Width > 0);
                Assert.True(firstBounds.Right <= secondBounds.Left + 1);
                fields[0].SetFocus();
                Assert.True(fields[0].HasKeyboardFocus());
                Assert.False(fields[1].HasKeyboardFocus());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static IEnumerable<AutomationPeer> Descendants(AutomationPeer peer)
    {
        foreach (var child in peer.GetChildren())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
