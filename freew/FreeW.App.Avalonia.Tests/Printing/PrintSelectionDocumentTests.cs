using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests.Printing;

public sealed class PrintSelectionDocumentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Selection_spanning_sections_preserves_their_page_geometry(bool reverse)
    {
        var source = TextDocument.CreateEmpty();
        source.Blocks.Clear();
        source.Page.WidthPt = 800;
        source.Blocks.Add(new Paragraph("first section")
        {
            SectionBreak = new Section(new PageSettings { WidthPt = 500 }, SectionBreakKind.NextPage)
        });
        source.Blocks.Add(new Paragraph("second section"));
        var view = new DocumentView();
        view.LoadDocument(source);
        if (reverse) view.SetSelectionRangePublic(1, 4, 0, 2);
        else view.SetSelectionRangePublic(0, 2, 1, 4);

        var selected = view.CreateSelectionPrintDocument()!;
        var paragraphs = selected.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Should().HaveCount(2);
        paragraphs[0].SectionBreak!.Page.WidthPt.Should().Be(500);
        paragraphs[0].SectionBreak.Should().NotBeSameAs(((Paragraph)source.Blocks[0]).SectionBreak);
        selected.Page.WidthPt.Should().Be(800);
        paragraphs[0].SectionBreak!.HeadersFooters.Header.Should().BeNull();
    }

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
