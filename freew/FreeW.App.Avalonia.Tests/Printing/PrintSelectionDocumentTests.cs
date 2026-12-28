using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests.Printing;

public sealed class PrintSelectionDocumentTests
{
    [Fact]
    public void Selection_print_snapshot_preserves_formatting_and_page_setup_without_mutating_source()
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("before "));
        paragraph.Runs.Add(new Run("selected", RunFormatting.Default with { Bold = true }));
        paragraph.Runs.Add(new Run(" after"));
        source.Blocks.Add(paragraph);
        source.Page.MarginLeftPt = 91;
        source.Page.Landscape = true;
        var view = new DocumentView();
        view.LoadDocument(source);
        view.CreateSelectionPrintDocument().Should().BeNull();
        view.SetSelectionRangePublic(0, 7, 0, 15);

        var selected = view.CreateSelectionPrintDocument();
        selected.Should().NotBeNull();
        var printed = selected!.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Subject;
        printed.PlainText.Should().Be("selected");
        printed.Runs.Single().Formatting.Bold.Should().BeTrue();
        selected.Page.MarginLeftPt.Should().Be(91);
        selected.Page.Landscape.Should().BeTrue();
        paragraph.PlainText.Should().Be("before selected after");
        selected.Header.Should().BeNull();
    }
}
