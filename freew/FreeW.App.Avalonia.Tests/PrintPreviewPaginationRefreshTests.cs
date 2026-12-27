using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PrintPreviewPaginationRefreshTests
{
    [Fact]
    public Task Preview_refreshes_count_and_navigation_when_layout_changes() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly).Dispatch(() =>
        {
            var dialog = new PrintPreviewDialog(TextDocument.CreateEmpty(), "Test.docx");
            dialog.Show();
            try
            {
                dialog.UpdateLayout();
                var preview = dialog.GetLogicalDescendants().OfType<DocumentView>()
                    .Single(v => AutomationProperties.GetAutomationId(v) == "PrintPreviewDocumentView");
                var label = dialog.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(v => AutomationProperties.GetAutomationId(v) == "PrintPreviewPageCount");
                var document = TextDocument.CreateEmpty();
                document.Blocks.Add(new Paragraph("Second page")
                {
                    Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
                });
                preview.LoadDocument(document);
                dialog.UpdateLayout();
                Assert.Equal(2, preview.PageCount);
                Assert.Contains("2", label.Text);
                dialog.GoToPage(1);
                Assert.Equal(1, dialog.CurrentPageIndex);

                preview.LoadDocument(TextDocument.CreateEmpty());
                dialog.UpdateLayout();
                Assert.Equal(1, preview.PageCount);
                Assert.Equal(0, dialog.CurrentPageIndex);
                Assert.Contains("1", label.Text);
            }
            finally { dialog.Close(); }
        }, CancellationToken.None);
}
