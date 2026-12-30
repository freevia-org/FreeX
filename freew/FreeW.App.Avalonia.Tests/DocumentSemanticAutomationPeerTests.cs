using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentSemanticAutomationPeerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    private static Task Dispatch(Action action) => Session.Dispatch(action, CancellationToken.None);

    [Fact]
    public async Task Header_table_selection_stays_within_its_cell()
    {
        await Dispatch(() =>
        {
            var cell = new TableCell("first");
            cell.Paragraphs.Add(new Paragraph("second"));
            var other = new TableCell("other");
            var row = new TableRow();
            row.Cells.Add(cell);
            row.Cells.Add(other);
            var table = new Table();
            table.Rows.Add(row);
            var header = new HeaderFooter { Table = table };
            foreach (var paragraph in cell.Paragraphs.Concat(other.Paragraphs)) header.Paragraphs.Add(paragraph);
            var document = TextDocument.CreateEmpty();
            document.Header = header;
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var story = root.GetChildren().Single(peer => peer.GetAutomationId()?.Contains(":story:", StringComparison.Ordinal) == true);
            var cells = story.GetChildren()[0].GetChildren()[0].GetChildren();
            var first = cells[0].GetChildren()[0].GetProvider<ISelectionItemProvider>()!;
            var second = cells[0].GetChildren()[1].GetProvider<ISelectionItemProvider>()!;
            var third = cells[1].GetChildren()[0].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
            Action addOther = third.AddToSelection;
            addOther.Should().Throw<InvalidOperationException>();
            root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle();
        });
    }

    [Fact]
    public async Task Shape_text_children_select_real_shape_text_without_selecting_the_object()
    {
        await Dispatch(() =>
        {
            var shape = new Shape(ShapeKind.Rectangle, 160, 90);
            shape.TextParagraphs.Add(new Paragraph("first"));
            shape.TextParagraphs.Add(new Paragraph("second"));
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(string.Empty) { Shape = shape });
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var shapePeer = root.GetChildren()[0].GetChildren().Single(peer => peer.GetChildren().Count == 2);
            var paragraphs = shapePeer.GetChildren();
            var first = paragraphs[0].GetProvider<ISelectionItemProvider>()!;
            var second = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            second.IsSelected.Should().BeTrue();
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
            var selected = root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle().Which;
            selected.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
        });
    }

    [Fact]
    public async Task Header_selection_extends_within_story_and_rejects_footer()
    {
        await Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Header = new HeaderFooter("first");
            document.Header.Paragraphs.Add(new Paragraph("second"));
            document.Footer = new HeaderFooter("footer");
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var stories = root.GetChildren().Where(peer => peer.GetAutomationId()?.Contains(":story:", StringComparison.Ordinal) == true).ToArray();
            var paragraphs = stories[0].GetChildren();
            var first = paragraphs[0].GetProvider<ISelectionItemProvider>()!;
            var second = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            var footer = stories[1].GetChildren()[0].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            second.IsSelected.Should().BeTrue();
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
            Action addFooter = footer.AddToSelection;
            addFooter.Should().Throw<InvalidOperationException>();
            var selection = root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle().Which;
            selection.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
        });
    }

    [Fact]
    public async Task Nested_cell_text_selection_extends_without_crossing_cells()
    {
        await Dispatch(() =>
        {
            var innerCell = new TableCell("first");
            innerCell.Paragraphs.Add(new Paragraph("second"));
            var innerRow = new TableRow();
            innerRow.Cells.Add(innerCell);
            innerRow.Cells.Add(new TableCell("other"));
            var inner = new Table();
            inner.Rows.Add(innerRow);
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outerRow = new TableRow();
            outerRow.Cells.Add(outerCell);
            var outer = new Table();
            outer.Rows.Add(outerRow);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var nested = root.GetChildren()[0].GetChildren()[0].GetChildren()[0].GetChildren()[0];
            var cells = nested.GetChildren()[0].GetChildren();
            var paragraphs = cells[0].GetChildren();
            var first = paragraphs[0].GetProvider<ISelectionItemProvider>()!;
            var second = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            var other = cells[1].GetChildren()[0].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            second.IsSelected.Should().BeTrue();
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
            Action addOther = other.AddToSelection;
            addOther.Should().Throw<InvalidOperationException>();
            var selection = root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle().Which;
            selection.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
        });
    }

    [Fact]
    public async Task Cell_selection_extends_across_adjacent_paragraphs()
    {
        await Dispatch(() =>
        {
            var cell = new TableCell("first");
            cell.Paragraphs.Add(new Paragraph("second"));
            cell.Paragraphs.Add(new Paragraph("third"));
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var paragraphs = root.GetChildren()[0].GetChildren()[0].GetChildren()[0].GetChildren();
            var first = paragraphs[0].GetProvider<ISelectionItemProvider>()!;
            var second = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            var third = paragraphs[2].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            // The first paragraph is not a gap when extending backwards.
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
            third.AddToSelection();
            snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond\nthird");
            var selected = root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle().Which;
            selected.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
            first.Select();
            Action skip = third.AddToSelection;
            skip.Should().Throw<InvalidOperationException>();
        });
    }

    [Fact]
    public async Task Cell_text_selection_uses_the_editor_and_rejects_other_cells()
    {
        await Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Alpha "));
            paragraph.Runs.Add(new Run("beta", new RunFormatting { Bold = true }));
            var cell = new TableCell();
            cell.Paragraphs.Add(paragraph);
            var row = new TableRow();
            row.Cells.Add(cell);
            row.Cells.Add(new TableCell("Other"));
            var table = new Table();
            table.Rows.Add(row);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var cells = root.GetChildren()[0].GetChildren()[0].GetChildren();
            var runs = cells[0].GetChildren()[0].GetChildren();
            var first = runs[0].GetProvider<ISelectionItemProvider>()!;
            var second = runs[1].GetProvider<ISelectionItemProvider>()!;
            var other = cells[1].GetChildren()[0].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            second.IsSelected.Should().BeTrue();
            view.AutomationSnapshot().GetText(view.AutomationSnapshot().Selection!).Should().Be("beta");
            first.AddToSelection();
            view.AutomationSnapshot().GetText(view.AutomationSnapshot().Selection!).Should().Be("Alpha beta");
            Action addOther = other.AddToSelection;
            addOther.Should().Throw<InvalidOperationException>();
            var selected = root.GetProvider<ISelectionProvider>()!.GetSelection().Should().ContainSingle().Which;
            selected.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
        });
    }

    [Fact]
    public async Task Body_selection_can_extend_across_adjacent_paragraphs()
    {
        await Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("first"));
            document.Blocks.Add(new Paragraph("second"));
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var paragraphs = root.GetChildren();
            var first = paragraphs[0].GetProvider<ISelectionItemProvider>()!;
            var second = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            second.Select();
            first.AddToSelection();
            var snapshot = view.AutomationSnapshot();
            snapshot.GetText(snapshot.Selection!).Should().Be("first\nsecond");
        });
    }

    [Fact]
    public async Task Body_text_selection_pattern_selects_real_text_and_rejects_disjoint_ranges()
    {
        await Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Alpha "));
            paragraph.Runs.Add(new Run("beta", new RunFormatting { Bold = true }));
            paragraph.Runs.Add(new Run(" gap"));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            document.Blocks.Add(new Paragraph("Other"));
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var paragraphs = root.GetChildren();
            var runs = paragraphs[0].GetChildren();
            var first = runs[0].GetProvider<ISelectionItemProvider>()!;
            var second = runs[1].GetProvider<ISelectionItemProvider>()!;
            var other = paragraphs[1].GetProvider<ISelectionItemProvider>()!;
            var selection = root.GetProvider<ISelectionProvider>()!;

            second.Select();
            second.IsSelected.Should().BeTrue();
            view.AutomationSnapshot().GetText(view.AutomationSnapshot().Selection!).Should().Be("beta");
            selection.GetSelection().Should().ContainSingle().Which.Should().BeSameAs(runs[1]);
            first.AddToSelection();
            view.AutomationSnapshot().GetText(view.AutomationSnapshot().Selection!).Should().Be("Alpha beta");
            var extended = selection.GetSelection().Should().ContainSingle().Which;
            extended.GetProvider<IValueProvider>()!.Value.Should().Be("Alpha beta");
            extended.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
            Action addOther = other.AddToSelection;
            first.Select();
            addOther.Should().Throw<InvalidOperationException>();
            first.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
            selection.GetSelection().Should().BeEmpty();
            view.SetSelectionRangePublic(0, 6, 1, 3);
            var across = selection.GetSelection().Should().ContainSingle().Which;
            across.GetProvider<IValueProvider>()!.Value.Should().Be("beta gap\nOth");
            across.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
            view.AutomationSnapshot().Selection.Should().BeNull();
        });
    }

    [Fact]
    public async Task Root_exposes_stable_ordered_paragraph_and_table_peers()
    {
        await Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Introduction"));
            var table = new Table();
            var row = new TableRow();
            row.Cells.Add(new TableCell("Merged") { GridSpan = 2 });
            row.Cells.Add(new TableCell("Final"));
            table.Rows.Add(row);
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 1200));

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var firstRead = root.GetChildren();
            var secondRead = root.GetChildren();

            firstRead.Select(peer => peer.GetAutomationControlType()).Should().Equal(
                AutomationControlType.Text,
                AutomationControlType.DataGrid);
            secondRead.Should().Equal(firstRead);
            secondRead[0].Should().BeSameAs(firstRead[0]);

            var rowPeer = firstRead[1].GetChildren().Should().ContainSingle().Subject;
            rowPeer.GetAutomationControlType().Should().Be(AutomationControlType.Group);
            var cells = rowPeer.GetChildren();
            cells.Should().HaveCount(2);
            cells.Select(peer => peer.GetAutomationId()).Should().Equal(
                "block:1:table:row:0:column:0",
                "block:1:table:row:0:column:2");
            cells.Should().OnlyContain(peer => peer.GetAutomationControlType() == AutomationControlType.DataItem);
            cells[0].GetParent().Should().BeSameAs(rowPeer);
            cells[0].GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            cells[0].GetProvider<IValueProvider>()!.Value.Should().Be("Merged");
            cells[0].GetChildren().Should().ContainSingle()
                .Which.GetAutomationControlType().Should().Be(AutomationControlType.Text);

            var scrollRequests = 0;
            view.ScrollToCaretRequested += () => scrollRequests++;
            cells[0].BringIntoView();
            view.CellCaretInfo.Should().Be((1, 0, 0, 0, 0));
            scrollRequests.Should().Be(1);
        });
    }

    [Fact]
    public async Task Paragraph_exposes_coalesced_invokable_link_and_alt_named_image()
    {
        await Dispatch(() =>
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("Open ") { HyperlinkUrl = "https://example.test" });
            paragraph.Runs.Add(new Run("site", new RunFormatting { Bold = true }) { HyperlinkUrl = "https://example.test" });
            paragraph.Runs.Add(Run.FromImage(new InlineImage([], 120, 80) { AltText = "Architecture diagram" }));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 1200));
            string? invokedUrl = null;
            view.HyperlinkActivated += url => invokedUrl = url;

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var paragraphPeer = root.GetChildren().Should().ContainSingle().Subject;
            paragraphPeer.GetProvider<IValueProvider>()!.Value.Should().Be("Open site");
            paragraphPeer.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            paragraphPeer.GetProvider<ISelectionProvider>().Should().BeNull();

            var children = paragraphPeer.GetChildren();
            children.Should().HaveCount(2);
            var link = children.Single(peer => peer.GetAutomationControlType() == AutomationControlType.Hyperlink);
            link.GetName().Should().Be("Open site");
            link.GetProvider<IValueProvider>()!.Value.Should().Be("Open site");
            link.GetProvider<IInvokeProvider>()!.Invoke();
            invokedUrl.Should().Be("https://example.test");
            var image = children.Single(peer => peer.GetAutomationControlType() == AutomationControlType.Image);
            image.GetName().Should().Be("Architecture diagram");
            image.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public async Task Drawing_objects_expose_names_values_bounds_and_floating_selection_status()
    {
        await Dispatch(() =>
        {
            var floatingImage = new InlineImage([], 90, 50)
            {
                AltText = "Floating architecture diagram",
                Wrapping = ImageWrapping.Square,
                HorizontalOffsetPt = 12,
                VerticalOffsetPt = 8
            };
            var floatingShape = Shape.TextBoxWith("Release approved", 110, 45);
            floatingShape.AltText = "Approval callout";
            floatingShape.Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.Square,
                HorizontalOffsetPt = 130,
                VerticalOffsetPt = 8
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(floatingImage));
            paragraph.Runs.Add(Run.FromShape(floatingShape));
            paragraph.Runs.Add(Run.FromChart(new Chart { Title = "Revenue trend", Kind = ChartKind.Line }));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 1200));

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var objectPeers = root.GetChildren().Single().GetChildren();
            var selection = root.GetProvider<ISelectionProvider>();

            objectPeers.Should().HaveCount(3);
            selection.Should().NotBeNull();
            selection!.CanSelectMultiple.Should().BeTrue();
            selection.GetSelection().Should().BeEmpty();
            objectPeers.Should().OnlyContain(peer => peer.GetAutomationControlType() == AutomationControlType.Image);
            var imagePeer = objectPeers.Single(peer => peer.GetName() == "Floating architecture diagram");
            imagePeer.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            var imageSelection = imagePeer.GetProvider<ISelectionItemProvider>();
            imageSelection.Should().NotBeNull();
            var shapePeer = objectPeers.Single(peer => peer.GetName() == "Approval callout");
            shapePeer.GetProvider<IValueProvider>()!.Value.Should().Be("Release approved");
            shapePeer.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            var shapeSelection = shapePeer.GetProvider<ISelectionItemProvider>();
            shapeSelection.Should().NotBeNull();
            var chartPeer = objectPeers.Single(peer => peer.GetName() == "Revenue trend");
            chartPeer.GetBoundingRectangle().Width.Should().BeGreaterThan(0);

            var imageSelectionEvents = 0;
            imagePeer.PropertyChanged += (_, args) =>
            {
                if (args.Property == SelectionItemPatternIdentifiers.IsSelectedProperty)
                    imageSelectionEvents++;
            };
            imageSelection!.Select();

            view.SelectedFloatingInfo.Should().NotBeNull();
            view.SelectedFloatingInfo!.Value.Kind.Should().Be("Image");
            imageSelection.IsSelected.Should().BeTrue();
            imageSelectionEvents.Should().Be(1);
            selection.GetSelection().Should().ContainSingle().Which.Should().BeSameAs(imagePeer);
            root.GetItemStatus().Should().Be("Selected Image: Floating architecture diagram");

            shapeSelection!.AddToSelection();
            selection.GetSelection().Should().HaveCount(2);
            shapeSelection.IsSelected.Should().BeTrue();
            imageSelection.RemoveFromSelection();
            selection.GetSelection().Should().ContainSingle().Which.Should().BeSameAs(shapePeer);
            imageSelection.IsSelected.Should().BeFalse();
        });
    }

    [Fact]
    public async Task Drawing_group_exposes_nested_children_and_focuses_the_selected_child()
    {
        await Dispatch(() =>
        {
            var group = new DrawingGroup { WidthPt = 150, HeightPt = 60 };
            group.Children.Add(new InlineImage([], 40, 30) { AltText = "Grouped logo" });
            group.Children.Add(Shape.TextBoxWith("Grouped note", 80, 30));
            group.ChildOffsets.Add((0, 0));
            group.ChildOffsets.Add((50, 0));
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromDrawingGroup(group));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 1200));

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var groupPeer = root.GetChildren().Single().GetChildren().Should().ContainSingle().Subject;
            groupPeer.GetAutomationControlType().Should().Be(AutomationControlType.Group);
            groupPeer.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            var children = groupPeer.GetChildren();
            children.Select(peer => peer.GetName()).Should().Equal("Grouped logo", "Grouped note");
            children.Should().OnlyContain(peer => peer.GetBoundingRectangle().Width > 0);

            var childSelection = children[1].GetProvider<ISelectionItemProvider>();
            childSelection.Should().NotBeNull();
            childSelection!.Select();

            view.SelectedFloatingInfo!.Value.Kind.Should().Be("Group");
            view.SelectedFloatingGroupChildPath.Should().Equal(1);
            childSelection.IsSelected.Should().BeTrue();
            root.GetProvider<ISelectionProvider>()!.GetSelection()
                .Should().ContainSingle().Which.Should().BeSameAs(children[1]);
            root.GetItemStatus().Should().Be("Selected Shape: Grouped note");
        });
    }

    [Fact]
    public async Task Text_change_preserves_peer_identity_and_structure_change_refreshes_children()
    {
        await Dispatch(() =>
        {
            var paragraph = new Paragraph("Before");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var paragraphPeer = root.GetChildren().Should().ContainSingle().Subject;
            var valueChanges = 0;
            paragraphPeer.PropertyChanged += (_, args) =>
            {
                if (args.Property == ValuePatternIdentifiers.ValueProperty)
                    valueChanges++;
            };
            var childrenChanges = 0;
            root.ChildrenChanged += (_, _) => childrenChanges++;

            paragraph.Runs[0].Text = "After";
            view.InvalidateAfterExternalMutation();

            root.GetChildren().Should().ContainSingle().Which.Should().BeSameAs(paragraphPeer);
            paragraphPeer.GetProvider<IValueProvider>()!.Value.Should().Be("After");
            valueChanges.Should().Be(1);
            childrenChanges.Should().Be(0);

            document.Blocks.Add(new Paragraph("Second"));
            view.InvalidateAfterExternalMutation();

            childrenChanges.Should().Be(1);
            root.GetChildren().Should().HaveCount(2);
        });
    }

    [Fact]
    public async Task Alt_text_change_preserves_image_peer_and_raises_name_and_help_notifications()
    {
        await Dispatch(() =>
        {
            var imageModel = new InlineImage([], 80, 60) { AltText = "Before diagram" };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromImage(imageModel));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var imagePeer = root.GetChildren().Single().GetChildren().Single();
            var nameChanges = 0;
            var helpChanges = 0;
            imagePeer.PropertyChanged += (_, args) =>
            {
                if (args.Property == AutomationElementIdentifiers.NameProperty)
                    nameChanges++;
                if (args.Property == AutomationElementIdentifiers.HelpTextProperty)
                    helpChanges++;
            };

            imageModel.AltText = "After diagram";
            view.InvalidateAfterExternalMutation();

            var currentImagePeer = root.GetChildren().Single().GetChildren().Single();
            currentImagePeer.Should().BeSameAs(imagePeer);
            currentImagePeer.GetName().Should().Be("After diagram");
            nameChanges.Should().Be(1);
            helpChanges.Should().Be(1);
        });
    }

    [Fact]
    public async Task Header_footer_stories_are_named_bounded_and_focus_the_real_story_caret()
    {
        await Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Header = new HeaderFooter("Confidential draft");
            document.FirstFooter = new HeaderFooter("First page only");
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 1200));

            var root = ControlAutomationPeer.CreatePeerForElement(view);
            var stories = root.GetChildren()
                .Where(peer => peer.GetAutomationId()?.Contains(":story:", StringComparison.Ordinal) == true)
                .ToArray();

            stories.Select(peer => peer.GetAutomationId()).Should().Equal(
                "section:0:story:default-header",
                "section:0:story:first-footer");
            stories.Should().OnlyContain(peer => peer.GetAutomationControlType() == AutomationControlType.Group);
            stories[0].GetName().Should().Be("Section 1 Default header");
            stories[0].GetProvider<IValueProvider>()!.Value.Should().Be("Confidential draft");

            var headerParagraph = stories[0].GetChildren().Should().ContainSingle().Subject;
            headerParagraph.GetProvider<IValueProvider>()!.Value.Should().Be("Confidential draft");
            headerParagraph.GetBoundingRectangle().Width.Should().BeGreaterThan(0);
            headerParagraph.BringIntoView();

            view.HeaderFooterCaretInfo.Should().Be((0, false, HeaderFooterSlotKind.Header, 0, 0));
            root.GetItemStatus().Should().StartWith("Section 1 default header; Caret 0 of 18;");
        });
    }
}
