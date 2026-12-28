using System.Windows;
using Free.Shared.Ribbon;
using FreeW.App.Host.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class PageVerticalAlignmentHostTests
{
    [StaFact]
    public void ScreenJustification_PlacesGapsOutsideAtomicTables()
    {
        var first = new System.Windows.Documents.Paragraph();
        var table = new System.Windows.Documents.Table();
        var last = new System.Windows.Documents.Paragraph();
        var gaps = WpfPageBodyAlignment.ResolveBoundaryPadding([first, table, last],
            [new(1, 0, 40), new(2, 0, 80)], 12);

        gaps[first].Should().Be(new Thickness(0, 0, 0, 12));
        gaps[last].Should().Be(new Thickness(0, 12, 0, 0));
        table.ReadLocalValue(System.Windows.Documents.Block.PaddingProperty).Should().Be(DependencyProperty.UnsetValue);
    }

    [StaFact]
    public void ScreenJustification_CombinesGapsAroundParagraphButRejectsAdjacentTables()
    {
        var middle = new System.Windows.Documents.Paragraph();
        var gaps = WpfPageBodyAlignment.ResolveBoundaryPadding(
            [new System.Windows.Documents.Table(), middle, new System.Windows.Documents.Table()],
            [new(1, 0, 40), new(2, 0, 80)], 12);
        gaps[middle].Should().Be(new Thickness(0, 12, 0, 12));

        WpfPageBodyAlignment.ResolveBoundaryPadding(
            [new System.Windows.Documents.Table(), new System.Windows.Documents.Table()],
            [new(1, 0, 40)], 12).Should().BeEmpty();
    }

    [StaFact]
    public void ScreenJustification_StyleDoesNotSetLocalPaddingOrConsumeUndo()
    {
        var paragraph = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("before"));
        var body = new System.Windows.Controls.RichTextBox(new System.Windows.Documents.FlowDocument(paragraph));
        var window = new Window { Content = body, Width = 400, Height = 300, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            body.Focus();
            System.Windows.Input.Keyboard.Focus(body);
            body.CaretPosition = paragraph.ContentEnd;
            System.Windows.Documents.EditingCommands.EnterParagraphBreak.Execute(null, body);
            body.CanUndo.Should().BeTrue();

            WpfPageBodyAlignment.ApplyJustificationStyle(paragraph, 20);
            paragraph.Padding.Top.Should().Be(20);
            paragraph.ReadLocalValue(System.Windows.Documents.Block.PaddingProperty).Should().Be(DependencyProperty.UnsetValue);
            paragraph.ClearValue(FrameworkContentElement.StyleProperty);
            paragraph.Padding.Top.Should().Be(0);

            body.Undo().Should().BeTrue();
            new System.Windows.Documents.TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Should().Be("before");
            body.Redo().Should().BeTrue();
            body.Document.Blocks.Count.Should().Be(2);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ScreenJustification_RequiresContinuationOfSameSection()
    {
        var settings = TextDocument.CreateEmpty().Page;
        var page = new PageBox(1, settings, []) { ModelBlocks = [new Paragraph("First")] };
        var next = new PageBox(2, settings, []);

        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeFalse();
        page.NextBox = next;
        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeTrue();
        page.NextBox = new PageBox(2, settings, [], sectionOrdinal: 2);
        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeFalse();
    }

    [StaFact]
    public void ScreenJustification_DoesNotCrossSectionBreakOrSplitBlock()
    {
        var settings = TextDocument.CreateEmpty().Page;
        var page = new PageBox(1, settings, [])
        {
            ModelBlocks = [new Paragraph { SectionBreak = new Section(settings, SectionBreakKind.NextPage) }],
            NextBox = new PageBox(2, settings, [])
        };
        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeFalse();
        page.ModelBlocks = [new Paragraph("Body")];
        page.ContinuesPrevious = true;
        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeFalse();
        page.ContinuesPrevious = false;
        page.NextBox = new PageBox(2, settings, [], isParitySyntheticPage: true);
        WpfPageBodyAlignment.IsJustifiablePage(page).Should().BeFalse();
    }

    [StaFact]
    public void RibbonCommand_CyclesThroughBottomBeforeJustified()
    {
        var document = TextDocument.CreateEmpty();
        document.Page.VerticalAlignment = PageVerticalAlignment.Center;
        var editor = new DocumentView();
        editor.LoadModel(document);
        var registry = FreeWRibbonCommands.Build(editor, new RibbonStateStore());
        registry.TryGet("freew.page-valign", out var command).Should().BeTrue();

        command!.Execute(RibbonCommandContext.Empty);
        editor.Model.Page.VerticalAlignment.Should().Be(PageVerticalAlignment.Bottom);

        command.Execute(RibbonCommandContext.Empty);
        editor.Model.Page.VerticalAlignment.Should().Be(PageVerticalAlignment.Justified);
    }

    [StaTheory]
    [InlineData(PageVerticalAlignment.Top, VerticalAlignment.Top)]
    [InlineData(PageVerticalAlignment.Center, VerticalAlignment.Center)]
    [InlineData(PageVerticalAlignment.Bottom, VerticalAlignment.Bottom)]
    [InlineData(PageVerticalAlignment.Justified, VerticalAlignment.Top)]
    public void PageBox_UsesSectionBodyVerticalAlignment(
        PageVerticalAlignment alignment,
        VerticalAlignment expected)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        document.Page.VerticalAlignment = alignment;

        var editor = new DocumentView();
        editor.LoadModel(document);

        var page = PaginatedEditorPanel.Build(editor).PageBoxes.Single();

        page.Body.VerticalContentAlignment.Should().Be(expected);
    }
}
