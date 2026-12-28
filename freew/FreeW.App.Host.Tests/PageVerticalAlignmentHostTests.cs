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
    public void ScreenJustification_CombinesGapsAroundParagraphAndPadsAdjacentTables()
    {
        var middle = new System.Windows.Documents.Paragraph();
        var gaps = WpfPageBodyAlignment.ResolveBoundaryPadding(
            [new System.Windows.Documents.Table(), middle, new System.Windows.Documents.Table()],
            [new(1, 0, 40), new(2, 0, 80)], 12);
        gaps[middle].Should().Be(new Thickness(0, 12, 0, 12));

        var firstTable = new System.Windows.Documents.Table();
        var secondTable = new System.Windows.Documents.Table();
        var tableGaps = WpfPageBodyAlignment.ResolveBoundaryPadding(
            [firstTable, secondTable], [new(1, 0, 40)], 12);
        tableGaps[secondTable].Should().Be(new Thickness(0, 12, 0, 0));
        tableGaps.Should().NotContainKey(firstTable);
    }

    [StaFact]
    public void ScreenJustification_AdjacentTablesMoveApartWithoutChangingCellsOrUndo()
    {
        static (System.Windows.Documents.Table Table, System.Windows.Documents.Paragraph Paragraph,
            System.Windows.Documents.TableCell Cell) MakeTable(string text)
        {
            var paragraph = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run(text));
            var cell = new System.Windows.Documents.TableCell(paragraph);
            var row = new System.Windows.Documents.TableRow();
            row.Cells.Add(cell);
            var group = new System.Windows.Documents.TableRowGroup();
            group.Rows.Add(row);
            var table = new System.Windows.Documents.Table();
            table.RowGroups.Add(group);
            return (table, paragraph, cell);
        }

        var first = MakeTable("first");
        var second = MakeTable("second");
        var tail = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("tail"));
        var flow = new System.Windows.Documents.FlowDocument();
        flow.Blocks.Add(first.Table);
        flow.Blocks.Add(second.Table);
        flow.Blocks.Add(tail);
        var body = new System.Windows.Controls.RichTextBox(flow);
        var window = new Window { Content = body, Width = 400, Height = 300, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            body.Focus();
            System.Windows.Input.Keyboard.Focus(body);
            var beforeEditCount = flow.Blocks.Count;
            body.CaretPosition = tail.ContentEnd;
            System.Windows.Documents.EditingCommands.EnterParagraphBreak.Execute(null, body);
            body.CanUndo.Should().BeTrue();
            var afterEditCount = flow.Blocks.Count;
            body.UpdateLayout();

            double CellTop(System.Windows.Documents.Paragraph paragraph) =>
                paragraph.ContentStart.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward).Top;

            var before = CellTop(second.Paragraph) - CellTop(first.Paragraph);
            var firstPadding = first.Cell.Padding;
            var secondPadding = second.Cell.Padding;
            byte[] ClipboardMarkup()
            {
                using var stream = new System.IO.MemoryStream();
                new System.Windows.Documents.TextRange(first.Table.ContentStart, second.Table.ContentEnd)
                    .Save(stream, DataFormats.Xaml);
                return stream.ToArray();
            }
            var originalMarkup = ClipboardMarkup();
            using var styles = WpfPageBodyAlignment.InstallJustificationStyles(flow);
            styles.Should().NotBeNull();
            WpfPageBodyAlignment.ApplyJustificationStyle(second.Table, new Thickness(0, 24, 0, 0));
            body.UpdateLayout();
            var after = CellTop(second.Paragraph) - CellTop(first.Paragraph);
            after.Should().BeApproximately(before + 24, 1);
            first.Cell.Padding.Should().Be(firstPadding);
            second.Cell.Padding.Should().Be(secondPadding);
            new System.Windows.Documents.TextRange(first.Paragraph.ContentStart, first.Paragraph.ContentEnd).Text.Should().Be("first");
            new System.Windows.Documents.TextRange(second.Paragraph.ContentStart, second.Paragraph.ContentEnd).Text.Should().Be("second");
            second.Table.ReadLocalValue(System.Windows.Documents.Block.PaddingProperty).Should().Be(DependencyProperty.UnsetValue);

            second.Table.ReadLocalValue(FrameworkContentElement.StyleProperty).Should().Be(DependencyProperty.UnsetValue);
            WpfPageBodyAlignment.ClearJustificationStyle(second.Table);
            styles!.Dispose();
            body.UpdateLayout();
            (CellTop(second.Paragraph) - CellTop(first.Paragraph)).Should().BeApproximately(before, 1);
            ClipboardMarkup().Should().Equal(originalMarkup);
            body.Undo().Should().BeTrue();
            flow.Blocks.Count.Should().Be(beforeEditCount);
            body.Redo().Should().BeTrue();
            flow.Blocks.Count.Should().Be(afterEditCount);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ScreenJustification_StyleDoesNotSetLocalPaddingOrConsumeUndo()
    {
        var paragraph = new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("before"));
        var flow = new System.Windows.Documents.FlowDocument(paragraph);
        var body = new System.Windows.Controls.RichTextBox(flow);
        var window = new Window { Content = body, Width = 400, Height = 300, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            body.Focus();
            System.Windows.Input.Keyboard.Focus(body);
            body.CaretPosition = paragraph.ContentEnd;
            System.Windows.Documents.EditingCommands.EnterParagraphBreak.Execute(null, body);
            body.CanUndo.Should().BeTrue();

            using var styles = WpfPageBodyAlignment.InstallJustificationStyles(flow);
            styles.Should().NotBeNull();
            WpfPageBodyAlignment.ApplyJustificationStyle(paragraph, 20);
            paragraph.Padding.Top.Should().Be(20);
            paragraph.ReadLocalValue(System.Windows.Documents.Block.PaddingProperty).Should().Be(DependencyProperty.UnsetValue);
            paragraph.ReadLocalValue(FrameworkContentElement.StyleProperty).Should().Be(DependencyProperty.UnsetValue);
            WpfPageBodyAlignment.ClearJustificationStyle(paragraph);
            styles!.Dispose();
            paragraph.Padding.Top.Should().Be(0);

            body.Undo().Should().BeTrue();
            new System.Windows.Documents.TextRange(flow.ContentStart, flow.ContentEnd).Text.TrimEnd('\r', '\n').Should().Be("before");
            body.Redo().Should().BeTrue();
            body.Document.Blocks.Count.Should().Be(2);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void ScreenJustification_DoesNotReplaceUserStyleResources()
    {
        var flow = new System.Windows.Documents.FlowDocument(new System.Windows.Documents.Paragraph());
        var userStyle = new Style(typeof(System.Windows.Documents.Paragraph));
        flow.Resources.Add(typeof(System.Windows.Documents.Paragraph), userStyle);

        WpfPageBodyAlignment.InstallJustificationStyles(flow).Should().BeNull();
        flow.Resources[typeof(System.Windows.Documents.Paragraph)].Should().BeSameAs(userStyle);
        flow.Resources.Contains(typeof(System.Windows.Documents.Table)).Should().BeFalse();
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
