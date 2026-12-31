using System.Linq;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Host.Tests;

/// <summary>
/// The docked Header/Footer pane edits the section containing the caret, walks sections with
/// Previous/Next, and toggles Link to Previous (Word's Header &amp; Footer > Navigation group).
/// </summary>
public sealed class HeaderFooterSectionPaneTests
{
    [StaFact]
    public void LinkToggle_UsesBodyHistoryAndRestoresTheIndependentDefinition()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: null));
            body.MoveCaretToBlockForTest(1, 0);
            window.OpenHeaderFooterPaneForTests("header");
            window.ToggleHeaderFooterLinkToPreviousForTests();
            var own = body.Model.Sections[1].HeadersFooters.Header;
            own!.PlainText.Should().Be("one");
            window.ToggleHeaderFooterLinkToPreviousForTests();
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull();
            body.Commands.Undo().Should().BeTrue();
            body.Model.Sections[1].HeadersFooters.Header.Should().BeSameAs(own);
            body.Commands.Redo().Should().BeTrue();
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull();
            body.Model.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("one");
        });
    }

    [StaFact]
    public void UnsupportedPaneLayout_BlocksNavigationCloseAndSaveWithoutDiscardingEdits()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: "three"));
            body.MoveCaretToBlockForTest(0, 0);
            window.OpenHeaderFooterPaneForTests("header");
            var pane = window.HeaderFooterSubEditorForTests;
            TypeInPane(window, " edited");
            var tables = Enumerable.Range(0, 2).Select(_ =>
            {
                var table = new System.Windows.Documents.Table();
                var group = new System.Windows.Documents.TableRowGroup();
                var row = new System.Windows.Documents.TableRow();
                var cell = new System.Windows.Documents.TableCell(new System.Windows.Documents.Paragraph(
                    new System.Windows.Documents.Run("cell")));
                row.Cells.Add(cell);
                group.Rows.Add(row);
                table.RowGroups.Add(group);
                pane.Document.Blocks.Add(table);
                return table;
            }).ToArray();
            try
            {
                var commit = typeof(MainWindow).GetMethod("CommitPendingPaneEdits",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                ((bool)commit.Invoke(window, new object[] { false })!).Should().BeFalse("autosave cannot snapshot this layout");
                window.MoveHeaderFooterSectionForTests(1);
                window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(0);
                window.OpenHeaderFooterPaneForTests("footer");
                window.HeaderFooterSectionSlotForTests!.Slot.Should().Be(HeaderFooterSlotKind.Header);
                window.CloseHeaderFooterPaneForTests();
                window.IsHeaderFooterPaneOpenForTests.Should().BeTrue();
                var file = typeof(MainWindow).GetField("_file", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
                ((bool)file.GetType().GetMethod("Save")!.Invoke(file, null)!).Should().BeFalse();
                pane.Document.Blocks.OfType<System.Windows.Documents.Table>().Should().HaveCount(2);
                body.Model.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("one");
            }
            finally
            {
                foreach (var table in tables)
                    pane.Document.Blocks.Remove(table);
            }
        });
    }

    [StaFact]
    public void LinkedPaneEdit_PreservesLayoutTableWatermarkAndUndo()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            var document = ThreeSections(firstHeader: null, finalHeader: null);
            var paragraph = new Paragraph("cell");
            var cell = new TableCell { WidthPt = 120, ShadingColorHex = "#123456" };
            cell.Paragraphs.Add(paragraph);
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table { PreferredWidthPt = 120, Formatting = new TableFormatting { Borders = false } };
            table.ColumnWidthsPt.Add(120);
            table.Rows.Add(row);
            var original = new HeaderFooter { Table = table, WatermarkOptions = new WatermarkOptions("draft") };
            original.Paragraphs.Add(paragraph);
            original.Paragraphs.Add(new Paragraph("after"));
            document.Sections[0].HeadersFooters.Header = original;
            body.LoadModel(document);
            body.MoveCaretToBlockForTest(1, 0);
            window.OpenHeaderFooterPaneForTests("header");
            window.HeaderFooterSubEditorForTests.Model.Blocks.OfType<Table>().Should().ContainSingle();
            var pane = window.HeaderFooterSubEditorForTests;
            var flowTable = pane.Document.Blocks.OfType<System.Windows.Documents.Table>().Single();
            var flowCell = flowTable.RowGroups[0].Rows[0].Cells[0];
            flowCell.Blocks.OfType<System.Windows.Documents.Paragraph>().Single().ContentEnd.InsertTextInRun("!");
            window.CloseHeaderFooterPaneForTests();

            var edited = body.Model.Sections[0].HeadersFooters.Header!;
            edited.Table.Should().NotBeNull();
            edited.Table!.ColumnWidthsPt.Should().Equal(120);
            edited.Table.Rows[0].Cells[0].ShadingColorHex.Should().Be("#123456");
            edited.Table.Rows[0].Cells[0].PlainText.Should().Be("cell!");
            edited.Table.Rows[0].Cells[0].Paragraphs[0].Should().BeSameAs(edited.Paragraphs[0]);
            edited.WatermarkOptions!.Text.Should().Be("draft");
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull();
            body.Commands.Undo().Should().BeTrue();
            body.Model.Sections[0].HeadersFooters.Header.Should().BeSameAs(original);
            body.Commands.Redo().Should().BeTrue();
            body.Model.Sections[0].HeadersFooters.Header.Should().BeSameAs(edited);
        });
    }

    [StaFact]
    public void Pane_TargetsTheSectionContainingTheCaret_NotTheFinalSection()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: "three"));
            body.MoveCaretToBlockForTest(0, 0);

            window.OpenHeaderFooterPaneForTests("header");

            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(0);
            PaneText(window).Should().Be("one");
            window.HeaderFooterPaneLabelForTests.Should().Contain("-Section 1-").And.NotContain("Same as Previous");

            TypeInPane(window, " edited");
            window.CloseHeaderFooterPaneForTests();

            body.Model.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("one edited");
            body.Model.Sections[2].HeadersFooters.Header!.PlainText.Should().Be("three");
        });
    }

    [StaFact]
    public void LinkedSection_ShowsSameAsPrevious_AndEditingItEditsTheSharedHeader()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: "three"));
            body.MoveCaretToBlockForTest(1, 0);

            window.OpenHeaderFooterPaneForTests("header");

            var view = window.HeaderFooterSectionSlotForTests!;
            view.SectionIndex.Should().Be(1);
            view.IsLinkedToPrevious.Should().BeTrue();
            PaneText(window).Should().Be("one", "a linked section shows the header it inherits");
            window.HeaderFooterPaneLabelForTests.Should().Contain("-Section 2-").And.Contain("Same as Previous");

            TypeInPane(window, "!");
            window.CloseHeaderFooterPaneForTests();

            body.Model.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("one!");
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull("editing must not break the link");
        });
    }

    [StaFact]
    public void OpeningAndClosingWithoutTyping_LeavesEverySectionUntouched()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: "three"));
            var first = body.Model.Sections[0].HeadersFooters.Header;
            body.MoveCaretToBlockForTest(1, 0);

            window.OpenHeaderFooterPaneForTests("footer");
            window.MoveHeaderFooterSectionForTests(+1);
            window.MoveHeaderFooterSectionForTests(-1);
            window.CloseHeaderFooterPaneForTests();

            body.Model.Sections[0].HeadersFooters.Header.Should().BeSameAs(first);
            body.Model.Sections.Should().OnlyContain(section => section.HeadersFooters.Footer == null);
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull();
        });
    }

    [StaFact]
    public void UnlinkingCopiesTheInheritedHeader_SoTheSectionCanDiverge_AndRelinkingFollowsAgain()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: null));
            body.MoveCaretToBlockForTest(1, 0);
            window.OpenHeaderFooterPaneForTests("header");

            window.ToggleHeaderFooterLinkToPreviousForTests();

            window.HeaderFooterSectionSlotForTests!.IsLinkedToPrevious.Should().BeFalse();
            window.HeaderFooterPaneLabelForTests.Should().NotContain("Same as Previous");
            PaneText(window).Should().Be("one", "unlinking starts from a copy of the inherited header");

            TypeInPane(window, " two");
            window.CloseHeaderFooterPaneForTests();
            body.Model.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("one");
            body.Model.Sections[1].HeadersFooters.Header!.PlainText.Should().Be("one two");
            body.Model.Sections[2].HeadersFooters.Header.Should().BeNull("section 3 follows section 2");

            body.MoveCaretToBlockForTest(1, 0);
            window.OpenHeaderFooterPaneForTests("header");
            window.ToggleHeaderFooterLinkToPreviousForTests();

            window.HeaderFooterSectionSlotForTests!.IsLinkedToPrevious.Should().BeTrue();
            PaneText(window).Should().Be("one");
            body.Model.Sections[1].HeadersFooters.Header.Should().BeNull();
        });
    }

    [StaFact]
    public void PreviousAndNext_WalkTheSections_AndStopAtTheDocumentEnds()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: "three"));
            body.MoveCaretToBlockForTest(0, 0);
            window.OpenHeaderFooterPaneForTests("header");

            window.MoveHeaderFooterSectionForTests(-1);
            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(0, "already at the first section");

            window.MoveHeaderFooterSectionForTests(+1);
            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(1);
            body.CurrentSectionIndex().Should().Be(1, "section-scoped options follow the section being edited");

            window.MoveHeaderFooterSectionForTests(+1);
            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(2);
            PaneText(window).Should().Be("three");
            window.HeaderFooterSectionSlotForTests!.HasNextSection.Should().BeFalse();

            window.MoveHeaderFooterSectionForTests(+1);
            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(2);
        });
    }

    [StaFact]
    public void RibbonCommands_AreBacked_AndLinkToPreviousReportsCheckedState()
    {
        Run(window =>
        {
            var body = window.BodyEditorForTests;
            body.LoadModel(ThreeSections(firstHeader: "one", finalHeader: null));
            body.MoveCaretToBlockForTest(1, 0);
            window.OpenHeaderFooterPaneForTests("header");
            var commands = HeaderFooterRibbonWorkflow.CreateSectionNavigationCommands(
                new HeaderFooterSectionNavigationPorts(
                    GetActiveSlot: () => window.HeaderFooterSectionSlotForTests,
                    MoveToAdjacentSection: window.MoveHeaderFooterSectionForTests,
                    ToggleLinkToPrevious: window.ToggleHeaderFooterLinkToPreviousForTests));

            commands.LinkToPrevious.GetState().Should().BeEquivalentTo(
                new Free.Shared.Ribbon.RibbonCommandState(IsEnabled: true, IsChecked: true));
            commands.PreviousSection.GetState().IsEnabled.Should().BeTrue();
            commands.NextSection.GetState().IsEnabled.Should().BeTrue();

            commands.LinkToPrevious.Execute(Free.Shared.Ribbon.RibbonCommandContext.Empty);
            commands.LinkToPrevious.GetState().IsChecked.Should().BeFalse();
            body.Model.Sections[1].HeadersFooters.Header!.PlainText.Should().Be("one");

            commands.PreviousSection.Execute(Free.Shared.Ribbon.RibbonCommandContext.Empty);
            window.HeaderFooterSectionSlotForTests!.SectionIndex.Should().Be(0);
            commands.PreviousSection.GetState().IsEnabled.Should().BeFalse();
            commands.LinkToPrevious.GetState().IsEnabled.Should().BeFalse("section 1 cannot link");
        });
    }

    [StaFact]
    public void HeadlessRegistry_BacksTheNewNavigationCommands_OnTheCaretSection()
    {
        var view = new FreeW.App.Host.Editing.DocumentView();
        view.LoadModel(ThreeSections(firstHeader: "one", finalHeader: null));
        view.MoveCaretToBlockForTest(1, 0);
        var registry = FreeWRibbonCommands.Build(view, new Free.Shared.Ribbon.RibbonStateStore());

        foreach (var id in new[] { "freew.hf-previous-section", "freew.hf-next-section", "freew.hf-link-to-previous" })
            registry.TryGet(id, out _).Should().BeTrue($"{id} must be backed");

        registry.TryGet("freew.hf-link-to-previous", out var link).Should().BeTrue();
        ((Free.Shared.Ribbon.IRibbonStatefulCommand)link!).GetState().Should().BeEquivalentTo(
            new Free.Shared.Ribbon.RibbonCommandState(IsEnabled: true, IsChecked: true));
        registry.TryGet("freew.hf-next-section", out var next).Should().BeTrue();
        ((Free.Shared.Ribbon.IRibbonStatefulCommand)next!).GetState().IsEnabled
            .Should().BeFalse("without a shell there is no editing surface to move");

        link.Execute(Free.Shared.Ribbon.RibbonCommandContext.Empty);
        view.Model.Sections[1].HeadersFooters.Header!.PlainText.Should().Be("one");
        ((Free.Shared.Ribbon.IRibbonStatefulCommand)link).GetState().IsChecked.Should().BeFalse();
    }

    // The docked pane and its section navigation belong to the continuous editor: Draft (W12: Print
    // Layout is edited on pages, whose in-page header/footer regions own their section).
    private static void Run(Action<MainWindow> test) =>
        ReusableFreeWMainWindowSession.Run(window =>
        {
            try
            {
                window.SetViewModeForTests(FreeW.App.Presentation.DocumentView.DocumentViewMode.Draft);
                test(window);
            }
            finally
            {
                if (window.IsHeaderFooterPaneOpenForTests)
                    window.CloseHeaderFooterPaneForTests();
            }
        });

    private static string PaneText(MainWindow window)
    {
        var sub = window.HeaderFooterSubEditorForTests;
        sub.CommitToModel();
        return string.Join("\n", sub.Model.Blocks.OfType<Paragraph>().Select(paragraph => paragraph.PlainText));
    }

    private static void TypeInPane(MainWindow window, string text)
    {
        var sub = window.HeaderFooterSubEditorForTests;
        sub.CaretPosition = sub.Document.ContentEnd;
        sub.CaretPosition.InsertTextInRun(text);
    }

    private static TextDocument ThreeSections(string? firstHeader, string? finalHeader)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("section one") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("section two") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("section three"));
        if (firstHeader is not null)
            document.Sections[0].HeadersFooters.Header = new HeaderFooter(firstHeader);
        if (finalHeader is not null)
            document.FinalSectionHeadersFooters.Header = new HeaderFooter(finalHeader);
        return document;
    }
}
